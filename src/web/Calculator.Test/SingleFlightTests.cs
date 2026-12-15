namespace FfAdmin.Calculator.Test;

[TestClass]
public class SingleFlightTests
{
    [TestMethod]
    public async Task ManyCallersWithTheSameKey_RunTheWorkOnce_AndGetTheSameResult()
    {
        var flights = new SingleFlight();
        var started = 0;
        var release = new TaskCompletionSource();
        async Task<object> Work()
        {
            Interlocked.Increment(ref started);
            await release.Task;
            return new object();
        }

        var callers = Enumerable.Range(0, 50).Select(_ => Task.Run(() => flights.Run("k", Work))).ToArray();
        await Task.Delay(200);
        flights.Count.Should().Be(1);
        release.SetResult();
        var results = await Task.WhenAll(callers);

        started.Should().Be(1);
        results.Distinct().Should().HaveCount(1);
        flights.Count.Should().Be(0, "only work in flight is shared");
    }

    [TestMethod]
    public async Task AfterTheWorkEnded_TheNextCallerRunsItAgain()
    {
        var flights = new SingleFlight();
        var runs = 0;
        await flights.Run("k", () => Task.FromResult(Interlocked.Increment(ref runs)));
        await flights.Run("k", () => Task.FromResult(Interlocked.Increment(ref runs)));
        runs.Should().Be(2);
    }

    [TestMethod]
    public async Task DifferentKeys_DoNotShare()
    {
        var flights = new SingleFlight();
        var release = new TaskCompletionSource();
        var runs = 0;
        async Task<int> Work()
        {
            Interlocked.Increment(ref runs);
            await release.Task;
            return runs;
        }

        var a = flights.Run("a", Work);
        var b = flights.Run("b", Work);
        release.SetResult();
        await Task.WhenAll(a, b);
        runs.Should().Be(2);
    }

    [TestMethod]
    public async Task AFailure_IsSeenByEveryoneWaiting_ButNotRemembered()
    {
        var flights = new SingleFlight();
        var release = new TaskCompletionSource();
        var runs = 0;
        async Task<int> Failing()
        {
            Interlocked.Increment(ref runs);
            await release.Task;
            throw new InvalidOperationException("boom");
        }

        var callers = Enumerable.Range(0, 10).Select(_ => Task.Run(() => flights.Run("k", Failing))).ToArray();
        await Task.Delay(200);
        release.SetResult();
        foreach (var caller in callers)
            await caller.Invoking(c => c).Should().ThrowAsync<InvalidOperationException>().WithMessage("boom");
        runs.Should().Be(1);
        flights.Count.Should().Be(0);

        (await flights.Run("k", () => Task.FromResult(42))).Should().Be(42, "the failure was not cached");
    }

    [TestMethod]
    public async Task ACallerThatStopsWaiting_DoesNotCancelTheOthers()
    {
        var flights = new SingleFlight();
        var release = new TaskCompletionSource();
        async Task<int> Work()
        {
            await release.Task;
            return 7;
        }

        var first = flights.Run("k", Work);
        var impatient = flights.Run("k", Work).WaitAsync(TimeSpan.FromMilliseconds(50));
        await impatient.Invoking(i => i).Should().ThrowAsync<TimeoutException>();
        var patient = flights.Run("k", Work);
        release.SetResult();
        (await first).Should().Be(7);
        (await patient).Should().Be(7);
    }
}
