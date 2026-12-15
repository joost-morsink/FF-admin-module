using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FfAdmin.Calculator.Test.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator.Test;

[TestClass]
public class ModelShapeTests
{
    /// <summary>
    /// Headers stored before <c>Created</c> existed have no such field. They must keep addressing the same buckets
    /// (so no RemoveModel is needed) and continue correctly from the next event.
    /// </summary>
    [TestMethod]
    [DataRow(240, 4)]
    [DataRow(496, 4)]
    [DataRow(497, 5)]
    [DataRow(1009, 6)]
    public void Donations2_StoredWithoutCreated_KeepsItsMask_AndContinues(int stored, int maskBits)
    {
        var old = JsonSerializer.Deserialize<Donations2>($"{{\"NumberOfDonations\":{stored}}}")!;
        old.Created.Should().Be(0);
        Meta<Donations2>().GetBucket(old, "1")!.Value.MaskBits.Should().Be(maskBits);

        var next = old.Increment();
        next.NumberOfDonations.Should().Be(stored + 1);
        next.Created.Should().Be(stored + 1);
        old.Decrement().Created.Should().Be(stored, "the peak survives a cancel");
    }

    [TestMethod]
    public void OptionWorths2_StoredWithoutCreated_KeepsItsMask()
    {
        var current = new OptionWorths2(500, 0, System.Collections.Immutable.ImmutableDictionary<string, OptionWorths2.Header>.Empty, 500);
        var json = JsonSerializer.SerializeToNode(current)!.AsObject();
        json.Remove("Created").Should().BeTrue("the field is part of the stored shape now");
        var old = JsonSerializer.Deserialize<OptionWorths2>(json.ToJsonString())!;
        old.Created.Should().Be(0);
        Meta<OptionWorths2>().GetBucket(old, "1")!.Value.MaskBits
            .Should().Be(Meta<OptionWorths2>().GetBucket(current, "1")!.Value.MaskBits);
    }

    private static IMetaModel Meta<T>() where T : class
        => TestEnvironment.Services.GetRequiredService<MetaModels>().Get(typeof(T))!;

    /// <summary>
    /// Calculating a model must be remembered: asking again, or calculating another model that needs it, must not
    /// calculate (and queue for writing) the same model at the same position twice. An update applied to a copy of
    /// the memo taken before the calculation used to forget what that calculation had memoised in the meantime.
    /// </summary>
    [TestMethod]
    public async Task NothingIsCalculatedTwiceAtTheSamePosition()
    {
        var events = TestEnvironment.LoadEvents().Take(1500).ToArray();
        var stream = TestEnvironment.ColdStream(events);
        foreach (var position in new[] {1500, 1499, 800})
        {
            foreach (var type in TestEnvironment.ModelTypes)
                await stream.GetModel(type, position);
            foreach (var type in TestEnvironment.ModelTypes.Reverse())
                await stream.GetModel(type, position);
        }

        var queue = typeof(EventStream).GetField("_pendingWrites", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stream)!;
        var items = ((System.Collections.IEnumerable) queue).Cast<object>()
            .Select(i => (index: (int) i.GetType().GetField("Item1")!.GetValue(i)!,
                meta: ((IMetaModel) i.GetType().GetField("Item2")!.GetValue(i)!).HeaderType.Name,
                bucket: i.GetType().GetField("Item3")!.GetValue(i)?.ToString() ?? ""))
            .ToArray();
        items.Length.Should().BeGreaterThan(100);
        items.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => $"{g.Key} x{g.Count()}").Should().BeEmpty();
    }

    /// <summary>
    /// Both views of a key's bucket must agree, because the engine indexes which events touch which bucket by
    /// <see cref="IMetaModel.KeyHash"/> alone.
    /// </summary>
    [TestMethod]
    public void KeyHash_AgreesWithGetBucket_ForEveryPartitionedModel()
    {
        var events = TestEnvironment.LoadEvents();
        var keys = events.OfType<NewDonation>().SelectMany(d => new[] {d.Donation, d.Donor}).Distinct().Take(500).ToArray();
        var models = new (IMetaModel meta, object header)[]
        {
            (Donations2.GetMetaModel(), new Donations2(100, 700)),
            (Donors2.GetMetaModel(), new Donors2(5000, 5000)),
            (OptionWorths2.GetMetaModel(), new OptionWorths2(1, 0, System.Collections.Immutable.ImmutableDictionary<string, OptionWorths2.Header>.Empty, 3000))
        };
        foreach (var (meta, header) in models)
        foreach (var key in keys)
            meta.GetBucket(header, key).Should().Be(new Bucket(meta.KeyHash(key), meta.MaskBits(header)), $"{meta.HeaderType.Name} {key}");
    }

    /// <summary>
    /// A cold fold used to calculate and queue the value of every bucket at every position it walked over (quadratic
    /// in the history). It now only does so for the positions that change a bucket (plus the cache positions).
    /// </summary>
    [TestMethod]
    public async Task ColdFold_QueuesAboutAsManyResultsAsEventsTimesModels_NotEventsTimesBuckets()
    {
        var events = TestEnvironment.LoadEvents();
        var stream = TestEnvironment.ColdStream(events);
        foreach (var type in TestEnvironment.ModelTypes)
            await stream.GetModel(type, events.Length);
        var queue = (System.Collections.ICollection) typeof(EventStream).GetField("_pendingWrites", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(stream)!;
        queue.Count.Should().BeLessThan(events.Length * 40, "it was about 400 per event before the touch index");
    }
}
