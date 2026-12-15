using FfAdmin.Calculator.Test.Infrastructure;

namespace FfAdmin.Calculator.Test;

/// <summary>The synthetic history must be a valid history: the engine's own validator accepts it.</summary>
[TestClass]
public class SyntheticHistoryTests
{
    [TestMethod]
    public async Task SyntheticHistory_PassesTheEnginesOwnValidation()
    {
        var events = TestEnvironment.LoadEvents();
        var stream = TestEnvironment.ColdStream(events);
        var errors = (ValidationErrors) await stream.GetModel(typeof(ValidationErrors), events.Length);

        var amounts = (AmountsToTransfer) await stream.GetModel(typeof(AmountsToTransfer), events.Length);
        var negatives = amounts.Values.Where(c => c.Value.Amounts.Any(a => a.Value < 0)).Select(c => (c.Key, c.Value.Amounts.First(a => a.Value < 0))).Take(5).ToArray();
        errors.Errors.Should().BeEmpty();
        negatives.Should().BeEmpty();
    }
}
