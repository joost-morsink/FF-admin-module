using System.Collections.Concurrent;
using System.Threading;

namespace FfAdmin.Calculator.Core;

public partial class EventStream
{
    private readonly ConcurrentDictionary<Type, TouchIndex> _touchIndexes = new();

    private TouchIndex TouchIndexFor(IMetaModel metaModel)
        => _touchIndexes.GetOrAdd(metaModel.HeaderType, _ => new TouchIndex(this, metaModel));

    /// <summary>
    /// Answers "at which position was this bucket last changed?" without looking at every position in between.
    /// <para>
    /// A bucket at position <c>q</c> is the same as at <c>q - 1</c> unless the event at <c>q</c> has a key in the
    /// bucket or is a mega event (which touches every bucket). Walking back one position at a time to find the last
    /// change costs the distance to it for every bucket that is asked for, and remembering the answer at every
    /// position on the way costs a memo entry per position and bucket: quadratic in the history. This index scans
    /// the events once (lazily, from the position that is asked for downwards, so a warm cache never scans the
    /// whole history) and keeps, per mask level and bucket index, the sorted positions of the events that touch it.
    /// </para>
    /// <para>
    /// The index only knows about keys, not about masks over time. That is enough: a bucket of a finer mask only
    /// holds the keys that match its index, so only events with such a key can have changed it, whatever the mask
    /// was at the time. When the mask has grown since, the caller cleans the coarser bucket it finds (as it always
    /// did).
    /// </para>
    /// </summary>
    private sealed class TouchIndex(EventStream parent, IMetaModel metaModel)
    {
        private const int Chunk = 512;
        private readonly SemaphoreSlim _lock = new(1);
        // Positions [_from, _to] have been scanned. A position q is the state after the event with index q - 1.
        private int _from = int.MaxValue, _to = int.MinValue;
        private readonly Dictionary<int, int[]> _hashes = new();
        private readonly List<int> _mega = [];
        private readonly Dictionary<int, Level> _levels = new();

        private sealed class Level(int maskBits)
        {
            public int Mask { get; } = (1 << maskBits) - 1;
            public Dictionary<int, List<int>> Positions { get; } = new();

            public void Add(int position, int[] hashes)
            {
                foreach (var hash in hashes)
                {
                    if (!Positions.TryGetValue(hash & Mask, out var list))
                        Positions[hash & Mask] = list = [];
                    InsertSorted(list, position);
                }
            }
        }

        private static void InsertSorted(List<int> list, int position)
        {
            var i = list.BinarySearch(position);
            if (i < 0)
                list.Insert(~i, position);
        }

        /// <summary>The last position at or before <paramref name="q"/> where the bucket may have changed, or 0 if never.</summary>
        public async ValueTask<int> LastTouch(Bucket bucket, int q)
        {
            if (q <= 0)
                return 0;
            await _lock.WaitAsync();
            try
            {
                await ScanUpTo(q);
                var level = GetLevel(bucket.MaskBits);
                while (true)
                {
                    var found = Math.Max(Floor(level.Positions.GetValueOrDefault(bucket.Index), q), Floor(_mega, q));
                    // Everything from _from up to q has been scanned, so a hit there is the last one.
                    if (found >= _from || _from <= 1)
                        return found;
                    await ScanDownTo(Math.Max(1, _from - Chunk));
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        private static int Floor(List<int>? sorted, int q)
        {
            if (sorted is null || sorted.Count == 0)
                return 0;
            var i = sorted.BinarySearch(q);
            if (i >= 0)
                return sorted[i];
            i = ~i - 1;
            return i >= 0 ? sorted[i] : 0;
        }

        private Level GetLevel(int maskBits)
        {
            if (_levels.TryGetValue(maskBits, out var level))
                return level;
            level = new Level(maskBits);
            foreach (var (position, hashes) in _hashes)
                level.Add(position, hashes);
            return _levels[maskBits] = level;
        }

        private async Task ScanUpTo(int q)
        {
            if (_to == int.MinValue)
            {
                // Nothing scanned yet: start at q, the walk goes down from here.
                _from = q + 1;
                _to = q;
                await Scan(q);
                _from = q;
                return;
            }

            while (_to < q)
                await Scan(++_to);
        }

        private async Task ScanDownTo(int lowest)
        {
            while (_from > lowest)
                await Scan(--_from);
        }

        private async Task Scan(int position)
        {
            var e = await parent.Events.GetEvent(position - 1);
            if (e is null)
                return;
            if (metaModel.IsMegaEvent(e))
            {
                InsertSorted(_mega, position);
                return;
            }

            var hashes = metaModel.GetKeysForEvent(e).Select(metaModel.KeyHash).ToArray();
            if (hashes.Length == 0)
                return;
            _hashes[position] = hashes;
            foreach (var level in _levels.Values)
                level.Add(position, hashes);
        }
    }
}
