using System.Collections.Immutable;
using System.Text;

using FfAdmin.Calculator.Test.Infrastructure;

namespace FfAdmin.Calculator.Test;

/// <summary>
/// Records, per model and position, a hash of the canonical JSON that the current engine produces, and fails when
/// anything changes. A deliberate change is accepted by regenerating the files (UPDATE_GOLDEN=1) and explaining the
/// difference in golden/KnownDivergences.md. On a mismatch the received JSON is written to golden/received/.
/// </summary>
[TestClass]
[DoNotParallelize]
public class GoldenMasterTests
{
    [TestMethod]
    public Task RealEvents()
        => Verify("base", TestEnvironment.LoadEvents());

    /// <summary>Synthetic history plus charity updates and zero-amount donations (no cancellations).</summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public Task RealEventsWithUpdatesAndZeroAmounts(int seed)
        => Verify($"mutated{seed}-nocancel", TestEnvironment.Mutate(TestEnvironment.LoadEvents(), seed, cancels: false));

    /// <summary>
    /// Synthetic history plus cancellations as well. Some entries record an exception: see KnownDivergences.md (K2, K3).
    /// </summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public Task RealEventsWithCancels(int seed)
        => Verify($"mutated{seed}", TestEnvironment.Mutate(TestEnvironment.LoadEvents(), seed));

    private static async Task Verify(string name, Event[] events)
    {
        var received = await Compute(events);
        var file = Path.Combine(TestEnvironment.GoldenDirectory, $"{TestEnvironment.GoldenPrefix}master.{name}.txt");

        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            File.WriteAllLines(file, received.OrderBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => $"{k.Key}\t{TestEnvironment.Hash(k.Value)}"));
            return;
        }

        File.Exists(file).Should().BeTrue($"{file} is missing; generate it with UPDATE_GOLDEN=1");
        var expected = File.ReadAllLines(file).Select(l => l.Split('\t')).ToDictionary(p => p[0], p => p[1]);
        var differences = new List<string>();
        foreach (var key in expected.Keys.Union(received.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!received.TryGetValue(key, out var json))
                differences.Add($"{key}: no longer produced");
            else if (!expected.TryGetValue(key, out var hash))
                differences.Add($"{key}: new, not in golden master");
            else if (TestEnvironment.Hash(json) != hash)
            {
                differences.Add($"{key}: {hash} -> {TestEnvironment.Hash(json)}");
                var dir = Path.Combine(TestEnvironment.GoldenDirectory, "received", name);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, key.Replace('/', '_').Replace('@', '.') + ".json"), json);
            }
        }

        differences.Should().BeEmpty("the engine output changed (received JSON is in golden/received/{0})", name);
    }

    /// <summary>key -> canonical JSON.</summary>
    private static async Task<Dictionary<string, string>> Compute(Event[] events)
    {
        var result = new Dictionary<string, string>();
        var stream = TestEnvironment.ColdStream(events);
        var positions = TestEnvironment.InterestingPositions(events);

        foreach (var type in TestEnvironment.ModelTypes)
        foreach (var p in positions)
            result[$"{type.Name}@{p}"] = await Calc(async () => await stream.GetModel(type, p));

        // Per-key entries of the partitioned models (halfway and at the head) and the calculators (at the head).
        foreach (var p in new[] {events.Length / 2, events.Length}.Distinct())
            foreach (var (k, v) in await TestEnvironment.KeyedViews(stream, events, p, calculators: p == events.Length))
                result[k] = v;
        return result;
    }

    private static Task<string> Calc<T>(Func<ValueTask<T>> calculate) where T : notnull
        => TestEnvironment.Try(calculate);
}
