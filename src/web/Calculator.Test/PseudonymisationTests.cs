using System.Text.Json;
using System.Text.Json.Nodes;
using FfAdmin.Calculator.Test.Infrastructure;

namespace FfAdmin.Calculator.Test;

/// <summary>
/// Proves that scripts/pseudonymise-events.py did not change what the calculator computes: for every model at the
/// head, the multiset of all numbers (amounts, counts, fractions) and the number of strings must be equal for the
/// original export and the pseudonymised file. Runs only when FF_ORIGINAL_EVENTS points at the unmodified export
/// (which must never be committed): FF_ORIGINAL_EVENTS=docs/events.json dotnet test --filter Pseudonymisation
/// </summary>
[TestClass]
[DoNotParallelize]
public class PseudonymisationTests
{
    [TestMethod]
    public async Task PseudonymisedHistoryComputesTheSameNumbers()
    {
        var original = Environment.GetEnvironmentVariable("FF_ORIGINAL_EVENTS");
        if (string.IsNullOrEmpty(original))
            Assert.Inconclusive("Set FF_ORIGINAL_EVENTS to the unmodified export to run this check.");

        var a = TestEnvironment.LoadEvents(original);
        var b = TestEnvironment.LoadEvents(Path.Combine(TestEnvironment.GoldenDirectory, "events.pseudonymised.jsonl"));
        a.Length.Should().Be(b.Length);

        var streamA = TestEnvironment.ColdStream(a);
        var streamB = TestEnvironment.ColdStream(b);
        var differences = new List<string>();
        foreach (var type in TestEnvironment.ModelTypes.Where(t => t != typeof(HistoryHash) && t != typeof(AuditHistory)))
        foreach (var p in new[] {a.Length / 2, a.Length})
        {
            var (numbersA, stringsA) = Summary(await streamA.GetModel(type, p));
            var (numbersB, stringsB) = Summary(await streamB.GetModel(type, p));
            if (!numbersA.SequenceEqual(numbersB) || stringsA != stringsB)
                differences.Add($"{type.Name}@{p}");
        }

        differences.Should().BeEmpty("a difference means a cross-reference was broken by the pseudonymisation");
    }

    private static (List<decimal> Numbers, int Strings) Summary(object model)
    {
        var numbers = new List<decimal>();
        var strings = 0;
        Walk(JsonSerializer.SerializeToNode(model, model.GetType()));
        numbers.Sort();
        return (numbers.Select(n => Math.Round(n, 12)).ToList(), strings);

        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var kvp in o)
                    {
                        strings++; // the key
                        Walk(kvp.Value);
                    }

                    break;
                case JsonArray arr:
                    foreach (var item in arr)
                        Walk(item);
                    break;
                case JsonValue v when v.TryGetValue<decimal>(out var d):
                    numbers.Add(d);
                    break;
                case JsonValue:
                    strings++;
                    break;
            }
        }
    }
}
