using System.Threading;

namespace FfAdmin.Calculator.Core;

public partial class EventStream
{
    private class ContextImpl : ICalculatingContext
    {
        private readonly EventStream _parent;
        private readonly Lazy<ValueTask<IContext>> _previous;
        private readonly Event _event;
        private readonly int _index;
        private TypedDictionary _values;
        private TypedBucketDictionary _bucketValues;
        private MetaModels _metaModels => _parent._metaModels;
        private IServiceProvider _serviceProvider => _parent._serviceProvider;
        public ContextImpl(EventStream parent, Func<ValueTask<IContext>> previous, Event @event, int index)
        {
            _parent = parent;
            _previous = new Lazy<ValueTask<IContext>>(previous);
            _event = @event;
            _index = index;
            _values = TypedDictionary.Empty;
            _bucketValues = TypedBucketDictionary.Empty;
        }
        private async ValueTask<object> Calculate(Type type)
        {
            ICalculatingContext? current = this;
            if(_metaModels.Get(type) is not {} metaModel)
                throw new ArgumentException($"Cannot find processor for model type {type}.");

            var proc = metaModel.GetProcessor(_serviceProvider);
            var todo = new Stack<ICalculatingContext>();
            while (!current.IsEvaluated(type))
            {
                if (current != this)
                    todo.Push(current);
                var curPrevious = await current.Previous;
                // A stored position either has the model (the walk ends there) or is calculated by its inner
                // context. Stepping into the inner context here, instead of calling GetContext on the cached one,
                // keeps the walk a loop: it used to recurse once per stored position.
                if (curPrevious is CachedContext cached)
                {
                    if (await cached.TryGetCached(type) is not null)
                        break;
                    curPrevious = cached.Inner;
                }
                if (curPrevious is not ICalculatingContext cc)
                {
                    var prev = await curPrevious.GetContext(type);
                    if (prev is null)
                        throw new MissingDataException(_index, type);
                    break;
                }

                current = cc;
            }

            while (todo.TryPop(out current))
                await current.GetContext(type);
            var previous = await Previous;
            return await proc.Process(
                await previous.GetContext(type) ?? throw new MissingDataException(_index, type),
                previous, this, Event);
        }
        
        private async ValueTask<object> Calculate(object header, object key)
        {
            var type = header.GetType();
            if(_metaModels.Get(type) is not {} metaModel)
                throw new ArgumentException($"Cannot find processor for model type {type}.");

            var proc = metaModel.GetDetailProcessor(_serviceProvider);
            var bucket = metaModel.GetBucket(header, key);
            var touches = _parent.TouchIndexFor(metaModel);

            // The value of this bucket one position back is the value at the closest position before this one where
            // it was last changed (or that the cache has). Positions in between are not looked at: they would only
            // hand the value on, and remembering that at every position and bucket was quadratic in the history.
            // The positions that do have to be calculated are collected here, oldest on top, and calculated in order.
            var todo = new Stack<(ContextImpl ctx, object header)>();
            var current = this;
            var currentHeader = header;
            // Where the value one position before this one comes from (the first source found, the others are further down the chain)
            IContext? source = null;
            object? sourceHeader = null;
            var firstPosition = 0;
            while (true)
            {
                if (current != this)
                    todo.Push((current, currentHeader));
                var before = await current.Previous;
                var beforeHeader = (await before.GetContext(type))!;
                var position = await FindSource(metaModel, touches, key, beforeHeader, current._index - 1);
                if (position <= 0)
                    break;

                var candidate = await _parent.GetContextAtPosition(position);
                var candidateHeader = await candidate.GetContext(type);
                if (current == this)
                {
                    firstPosition = position;
                    source = candidate;
                    sourceHeader = candidateHeader;
                }

                var inner = candidate;
                if (candidate is CachedContext cached)
                {
                    if (await cached.TryGetCached(candidateHeader!, key) is not null)
                        break;
                    inner = cached.Inner;
                }

                if (inner is not ContextImpl next)
                    throw new InvalidOperationException($"Unexpected context {inner.GetType()} at position {position}.");
                if (next.IsEvaluated(candidateHeader!, key))
                    break;
                current = next;
                currentHeader = candidateHeader!;
            }

            while (todo.TryPop(out var item))
                await item.ctx.GetContext(item.header, key);

            var previous = await Previous;
            var prevDetail = source is null
                ? metaModel.EmptyDetail
                : await source.GetContext(sourceHeader!, key);
            if (prevDetail is not null && sourceHeader is not null && metaModel.GetBucket(sourceHeader, key) != bucket)
                // The value was found in a bucket of another mask. It holds keys that do not belong to the bucket
                // we are calculating, whose copies would go stale as their own bucket is updated without us.
                prevDetail = metaModel.CleanDetail(prevDetail, bucket!.Value);
            if (bucket is null)
                return prevDetail!;
            await QueueForCrossedPositions(metaModel, key, bucket.Value, prevDetail, firstPosition);
            var eventKey = metaModel.GetKeysForEvent(Event);
            var eventBuckets = eventKey.Select(ek => metaModel.GetBucket(header, ek)).Distinct();
            return metaModel.IsMegaEvent(Event) || eventBuckets.Contains(bucket)
                ? await proc.Process(
                    prevDetail?? throw new MissingDataException(_index, type),
                    previous, this, Event)
                : prevDetail!;
        }

        /// <summary>
        /// The bucket did not change in the positions between its source and this one. The ones the cache will store
        /// would have had it, had every position been calculated, and a later read of such a position relies on that
        /// (otherwise it has to calculate its way up from further down).
        /// </summary>
        private async ValueTask QueueForCrossedPositions(IMetaModel metaModel, object key, Bucket bucket, object? value, int sourcePosition)
        {
            if (value is null)
                return;
            foreach (var position in await _parent.WritePositions())
            {
                if (position <= sourcePosition || position >= _index)
                    continue;
                var header = await (await _parent.GetContextAtPosition(position)).GetContext(metaModel.HeaderType);
                // Another mask is another bucket: its content is not this value
                if (header is not null && metaModel.GetBucket(header, key) == bucket)
                    _parent.OnCalculated(position, metaModel, bucket, value);
            }
        }

        /// <summary>
        /// The highest position at or before <paramref name="position"/> that holds the value of the bucket of
        /// <paramref name="key"/> as it is at <paramref name="position"/>: the last position where an event may have
        /// changed it, or a later one that the cache has the bucket for. Zero when the bucket never existed.
        /// </summary>
        private async ValueTask<int> FindSource(IMetaModel metaModel, TouchIndex touches, object key, object headerAtPosition, int position)
        {
            if (position <= 0)
                return 0;
            var bucket = metaModel.GetBucket(headerAtPosition, key)!.Value;
            var touched = await touches.LastTouch(bucket, position);
            var stored = await _parent._calculationPositions.Positions;
            for (var i = stored.Length - 1; i >= 0; i--)
            {
                var candidate = stored[i];
                if (candidate > position)
                    continue;
                if (candidate <= touched)
                    break;
                if (await _parent.GetContextAtPosition(candidate) is not CachedContext cached)
                    continue;
                var cachedHeader = await cached.GetContext(metaModel.HeaderType);
                if (cachedHeader is not null && await cached.TryGetCached(cachedHeader, key) is not null)
                    return candidate;
            }

            return touched;
        }

        // The memo is only ever updated from the *current* value, under a lock that is not held across awaits.
        // Updating a copy taken before the calculation (which itself memoises other models of this context) lost
        // those entries and made them calculate again.
        private readonly object _gate = new();

        public async ValueTask<object?> GetContext(Type type)
        {
            lock (_gate)
                if (_values.Values.TryGetValue(type, out var known))
                    return known;
            var res = await Calculate(type);
            lock (_gate)
            {
                if (_values.Values.TryGetValue(type, out var known))
                    return known;
                _values = _values.Set(type, res);
            }
            _parent.OnCalculated(_index, _metaModels.Get(type)!, null, res);
            return res;
        }

        public async ValueTask<object?> GetContext(object header, object key)
        {
            var type = header.GetType();
            if(_metaModels.Get(type) is not {} metaModel)
                throw new ArgumentException($"Cannot find processor for model type {type}.");
            var bucket = metaModel.GetBucket(header, key);
            if (bucket is null)
                return await GetContext(type);
            lock (_gate)
                if (_bucketValues.Contains(type, bucket.Value))
                    return _bucketValues.Get(type, bucket.Value);
            var res = await Calculate(header, key);
            lock (_gate)
            {
                if (_bucketValues.Contains(type, bucket.Value))
                    return _bucketValues.Get(type, bucket.Value);
                _bucketValues = _bucketValues.Set(type, bucket.Value, res);
            }
            _parent.OnCalculated(_index, metaModel, bucket.Value, res);
            return res;
        }

        public IEnumerable<Type> AvailableContexts => _metaModels.AvailableTypes;

        public ICalculatingContext AddEvent(Event @event)
            => new ContextImpl(_parent, () => new(this), @event, _index + 1);

        public bool IsEvaluated<T>()
            => _values.Contains(typeof(T));

        public bool IsEvaluated(Type type)
            => _values.Contains(type);

        bool ICalculatingContext.IsEvaluated(object header, object key)
            => IsEvaluated(header, key);
        
        private bool IsEvaluated(object header, object key)
        {
            var type = header.GetType();
            if(_metaModels.Get(type) is not { } metaModel)
                throw new ArgumentException($"Cannot find processor for model type {type}.");
            
            var bucket = metaModel.GetBucket(header, key);
            return bucket is null 
                ? _values.Contains(type)
                : _bucketValues.Contains(type, bucket.Value);
        }

        public ValueTask<IContext> Previous => _previous.Value;
        public Event Event => _event;

        public void SetContext(Type type, object model)
        {
            if (!type.IsInstanceOfType(model))
                throw new InvalidOperationException("Invalid type");
            _values = _values.Set(type, model);
        }
    }
}
