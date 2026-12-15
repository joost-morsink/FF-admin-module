using System.Collections.Immutable;
using FfAdmin.Calculator.Test.Infrastructure;
using FfAdmin.ModelCache.Abstractions;

namespace FfAdmin.Calculator.Test;

/// <summary>
/// Tests that go through the production cache layers (CachedModelCache over ModelCache over an in-memory blob
/// service) with a repository whose StoredCount equals its Count. Before these existed no test touched the cache path.
/// The [Ignore]d tests assert the CORRECT behaviour for known defects of the current engine; they are the acceptance
/// tests for the plan items named in the message (see docs/Calculator event processing - definitive plan.md).
/// </summary>
[TestClass]
[DoNotParallelize]
public class CachePathTests
{
    private static readonly int[] Growth = [200, 700, 1500, 2400, 3000];

    private static async Task Fill(CacheHarness harness, Event[] events, bool restartBetween)
    {
        var repo = new ArrayRepository(events);
        foreach (var count in Growth.Append(events.Length))
        {
            if (restartBetween)
                harness.RestartProcess();
            var stream = await harness.Open(repo.WithCount(count));
            foreach (var type in TestEnvironment.ModelTypes)
                await stream.GetModel(type, count);
            await stream.Flush();
        }
    }

    private static async Task<List<string>> Differences(EventStream actual, EventStream expected, int[] positions,
        Event[] events)
    {
        var diffs = new List<string>();
        // Per-key detail entries and calculators (not whole buckets, see TestEnvironment.DetailEntry), halfway and at the top.
        var sorted = positions.OrderBy(p => p).ToArray();
        foreach (var (p, calculators) in new[] {(sorted[sorted.Length / 2], false), (sorted[^1], true)})
        {
            var a = await TestEnvironment.KeyedViews(actual, events, p, calculators);
            var e = await TestEnvironment.KeyedViews(expected, events, p, calculators);
            diffs.AddRange(a.Keys.Union(e.Keys).Where(k => !a.TryGetValue(k, out var x) || !e.TryGetValue(k, out var y) || x != y));
        }

        foreach (var p in positions)
        foreach (var type in TestEnvironment.ModelTypes)
        {
            var a = TestEnvironment.Canonical(await actual.GetModel(type, p));
            var e = TestEnvironment.Canonical(await expected.GetModel(type, p));
            if (a != e)
                diffs.Add($"{type.Name}@{p}");
        }

        return diffs;
    }

    private static int[] Spread(int count, int n)
        => Enumerable.Range(1, n).Select(i => i * count / n).Append(count - 1).Append(count - 2).Distinct().ToArray();

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WarmEqualsCold_OnGrowingHistory(bool restartBetween)
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween);

        harness.Service.DataCount.Should().BeGreaterThan(0, "the cache path must actually be exercised");
        harness.RestartProcess();
        var warm = await harness.Open(new ArrayRepository(events));
        var cold = TestEnvironment.ColdStream(events);

        (await Differences(warm, cold, Spread(events.Length, 20), events)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task WarmEqualsCold_WithCancelsUpdatesAndZeroAmounts()
    {
        var events = TestEnvironment.Mutate(TestEnvironment.LoadEvents(), 1);
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        harness.RestartProcess();
        var warm = await harness.Open(new ArrayRepository(events));

        (await Differences(warm, TestEnvironment.ColdStream(events), Spread(events.Length, 12), events)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task WarmCacheIsActuallyUsed()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        harness.RestartProcess();
        harness.Service.ResetCounters();
        var stream = await harness.Open(new ArrayRepository(events));
        await stream.GetModel(typeof(AmountsToTransfer), events.Length);

        harness.Service.Reads.Should().BeGreaterThan(0);
        harness.Service.Writes.Should().Be(0, "the head is already stored; nothing may be recomputed and written");
    }

    [TestMethod]
    [DataRow(1700, DisplayName = "prefix at an arbitrary position")]
    [DataRow(-1, DisplayName = "prefix at head - 1")]
    public async Task PrefixOfWarmStream_EqualsColdPrefix(int prefix)
    {
        var events = TestEnvironment.LoadEvents();
        if (prefix < 0)
            prefix = events.Length + prefix;
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        harness.RestartProcess();
        var asOf = await harness.Open(new ArrayRepository(events), baseSequence: prefix);
        var cold = TestEnvironment.ColdStream(events.Take(prefix).ToArray());

        (await Differences(asOf, cold, [prefix, prefix - 1, prefix / 2], events.Take(prefix).ToArray())).Should().BeEmpty();
    }

    [TestMethod]
    public async Task Theory_ResultEqualsColdStreamOfTheConcatenation()
    {
        var events = TestEnvironment.LoadEvents();
        var theory = events.OfType<NewDonation>().Last();
        var extra = new NewDonation
        {
            Timestamp = events[^1].Timestamp.AddMinutes(1), Execute_timestamp = events[^1].Timestamp.AddMinutes(1),
            Donation = "theory-1", Donor = theory.Donor, Charity = theory.Charity, Option = theory.Option,
            Currency = theory.Currency, Amount = 12.34m, Exchanged_amount = 12.34m, Transaction_reference = "theory-ref"
        };
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        harness.RestartProcess();
        var stream = await harness.Open(new ArrayRepository(events), theory: [extra]);
        var cold = TestEnvironment.ColdStream(events.Append(extra).ToArray());

        (await Differences(stream, cold, [events.Length + 1, events.Length], events.Append(extra).ToArray())).Should().BeEmpty();
    }

    [TestMethod]
    public async Task Rebase_AfterBranchCleanup_EqualsColdStreamOfTheNewHistory()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        var rebased = TestEnvironment.LoadEvents();
        var k = Array.FindIndex(rebased, 1500, e => e is NewDonation);
        ((NewDonation) rebased[k]).Amount += 1m;

        // What the CleanBranch message does after a rebase, then a fresh process.
        await harness.Service.RemoveBranch(harness.Branch);
        harness.RestartProcess();
        var stream = await harness.Open(new ArrayRepository(rebased));

        (await Differences(stream, TestEnvironment.ColdStream(rebased), Spread(rebased.Length, 8), rebased)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task Theory_OnAPrefix_DoesNotPoisonTheRealStreamInTheSameProcess()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: false);

        // As-of N-1 plus a hypothetical donation: it lands on position N, which the real history has stored.
        var template = events.OfType<NewDonation>().First();
        var hypothetical = new NewDonation
        {
            Timestamp = events[^2].Timestamp, Execute_timestamp = events[^2].Timestamp, Donation = "theory-2",
            Donor = template.Donor, Charity = template.Charity, Option = template.Option,
            Currency = template.Currency, Amount = 777m, Exchanged_amount = 777m, Transaction_reference = "theory-ref"
        };
        var theory = await harness.Open(new ArrayRepository(events), baseSequence: events.Length - 1, theory: [hypothetical]);
        foreach (var type in TestEnvironment.ModelTypes)
            await theory.GetModel(type, events.Length);
        await theory.Flush();

        // No restart: the in-memory cache layer is the one the theory just used.
        var real = await harness.Open(new ArrayRepository(events));
        (await Differences(real, TestEnvironment.ColdStream(events), [events.Length, events.Length - 1], events)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task ConcurrentStreamsOnDifferentBranches_WriteOnlyToTheirOwnCache()
    {
        var eventsA = TestEnvironment.LoadEvents();
        var eventsB = TestEnvironment.LoadEvents();
        var k = Array.FindIndex(eventsB, 1500, e => e is NewDonation);
        ((NewDonation) eventsB[k]).Amount += 5m; // a different history from position k on
        var a = new CacheHarness("branch-a");
        var b = new CacheHarness("branch-b");

        async Task Compute(CacheHarness harness, Event[] events)
        {
            var stream = await harness.Open(new ArrayRepository(events));
            foreach (var type in TestEnvironment.ModelTypes)
                await stream.GetModel(type, events.Length);
            await stream.Flush();
        }

        // The old process-wide queue wrote whatever was queued to the cache of whichever stream drained it.
        await Task.WhenAll(Compute(a, eventsA), Compute(b, eventsB));

        a.RestartProcess();
        b.RestartProcess();
        var warmA = await a.Open(new ArrayRepository(eventsA));
        var warmB = await b.Open(new ArrayRepository(eventsB));
        (await Differences(warmA, TestEnvironment.ColdStream(eventsA), Spread(eventsA.Length, 8), eventsA)).Should().BeEmpty();
        (await Differences(warmB, TestEnvironment.ColdStream(eventsB), Spread(eventsB.Length, 8), eventsB)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task Flush_IsIdempotentAndSafeToCallConcurrently()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        var stream = await harness.Open(new ArrayRepository(events));
        foreach (var type in TestEnvironment.ModelTypes)
            await stream.GetModel(type, events.Length);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => stream.Flush()));
        var writes = harness.Service.Writes;
        await stream.Flush();
        harness.Service.Writes.Should().Be(writes, "a second flush has nothing left to write");
    }

    /// <summary>
    /// A hash index with a stored position for every event but no stored data (what remains after RemoveModel, or when
    /// data writes failed) makes every stored position a cached context that misses. Resolving them used to recurse
    /// once per position and killed the process with a stack overflow beyond a few thousand positions.
    /// </summary>
    [TestMethod]
    public async Task ManyStoredPositionsWithoutData_DoNotOverflowTheStack()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        var hashes = new Dictionary<int, byte[]>();
        object hash = HistoryHash.GetMetaModel().Empty;
        var processor = HistoryHash.GetMetaModel().GetProcessor(TestEnvironment.Services);
        for (var i = 0; i < events.Length; i++)
        {
            hash = await processor.Process(hash, null!, null!, events[i]);
            hashes[i + 1] = ((HistoryHash) hash).Hash;
        }

        await harness.Service.PutHashesForBranch(harness.Branch, new HashesForBranch(hashes.ToImmutableDictionary()));
        harness.RestartProcess();

        // A small stack stands in for a much longer history: the depth needed grows with the number of positions.
        Exception? failure = null;
        EventStream? stream = null;
        var thread = new Thread(() =>
        {
            try
            {
                stream = harness.Open(new ArrayRepository(events)).GetAwaiter().GetResult();
                stream.GetModel(typeof(AmountsToTransfer), events.Length).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }, maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();
        failure.Should().BeNull();

        (await Differences(stream!, TestEnvironment.ColdStream(events), Spread(events.Length, 6), events)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task StoredPositions_StayOnTheRetentionLadder_WhileTheHistoryGrows()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        var repo = new ArrayRepository(events);
        // many small steps: each one used to add the head and its predecessor to the stored positions for good
        foreach (var count in Enumerable.Range(0, (events.Length - 300) / 25 + 1).Select(i => 300 + 25 * i).Append(events.Length))
        {
            var stream = await harness.Open(repo.WithCount(count));
            await stream.GetModel(typeof(AmountsToTransfer), count);
            await stream.Flush();
        }

        var stored = (await harness.Service.GetHashesForBranch(harness.Branch)).Hashes.Keys.OrderBy(x => x).ToArray();
        stored.Should().Contain(events.Length);
        stored.Length.Should().BeLessThan(40, "the ladder keeps a few dozen positions, not one pair per step");

        harness.RestartProcess();
        var warm = await harness.Open(repo);
        (await Differences(warm, TestEnvironment.ColdStream(events), Spread(events.Length, 10), events)).Should().BeEmpty();
    }

    // ---- known defects of the current engine (acceptance tests for the plan) ------------------------------------------

    [TestMethod]
    public async Task Theory_DoesNotChangeTheStoredHashIndex()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);
        var before = (await harness.Service.GetHashesForBranch(harness.Branch)).Hashes
            .ToDictionary(kvp => kvp.Key, kvp => Convert.ToHexString(kvp.Value));

        harness.RestartProcess();
        var template = events.OfType<NewDonation>().Last();
        var hypothetical = new NewDonation
        {
            Timestamp = events[^1].Timestamp, Execute_timestamp = events[^1].Timestamp, Donation = "theory-1",
            Donor = template.Donor, Charity = template.Charity, Option = template.Option,
            Currency = template.Currency, Amount = 1m, Exchanged_amount = 1m, Transaction_reference = "theory-ref"
        };
        // base = N-1: the hypothetical event lands on position N, which is a stored position.
        await harness.Open(new ArrayRepository(events), baseSequence: events.Length - 1, theory: [hypothetical]);

        var after = (await harness.Service.GetHashesForBranch(harness.Branch)).Hashes
            .ToDictionary(kvp => kvp.Key, kvp => Convert.ToHexString(kvp.Value));
        after.Should().BeEquivalentTo(before);
    }

    [TestMethod]
    [Ignore("Known defect 9.3.1c: the hash index is trusted without re-verification; only the asynchronous CleanBranch repairs it after a rebase.")]
    public async Task Rebase_WithoutBranchCleanup_EqualsColdStreamOfTheNewHistory()
    {
        var events = TestEnvironment.LoadEvents();
        var harness = new CacheHarness();
        await Fill(harness, events, restartBetween: true);

        var rebased = TestEnvironment.LoadEvents();
        var k = Array.FindIndex(rebased, 1500, e => e is NewDonation);
        ((NewDonation) rebased[k]).Amount += 1m;

        harness.RestartProcess();
        var stream = await harness.Open(new ArrayRepository(rebased));

        (await Differences(stream, TestEnvironment.ColdStream(rebased), Spread(rebased.Length, 8), rebased)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task HistoryHash_IsCorrectUnderConcurrency()
    {
        var events = TestEnvironment.LoadEvents().Take(600).ToArray();
        var processor = HistoryHash.GetMetaModel().GetProcessor(TestEnvironment.Services);

        async Task<byte[]?> Chain()
        {
            try
            {
                object model = HistoryHash.GetMetaModel().Empty;
                foreach (var e in events)
                    model = await processor.Process(model, null!, null!, e);
                return ((HistoryHash) model).Hash;
            }
            catch (Exception)
            {
                return null;
            }
        }

        var expected = await Chain();
        var failures = 0;
        for (var round = 0; round < 20; round++)
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(Chain)));
            failures += results.Count(r => r is null || !r.AsSpan().SequenceEqual(expected));
        }

        failures.Should().Be(0);
    }
}
