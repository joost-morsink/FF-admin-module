using System.Diagnostics;
using System.Text.Json;
using FfAdmin.Calculator.Test.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

// A small stopwatch harness (no BenchmarkDotNet: the scenarios take seconds and the numbers are compared as ratios).
// Scenarios are the ones the plan cares about: cold fold per model, cold fold of everything, warm head read after a
// process restart, and appending one event to a warm cache.

var path = args.FirstOrDefault(a => !a.StartsWith("--") && a.EndsWith(".jsonl"))
           ?? Path.Combine(AppContext.BaseDirectory, "events.synthetic.jsonl");
var repeat = int.Parse(ArgValue("--repeat") ?? "3");
var jsonOut = ArgValue("--json");
var only = ArgValue("--only"); // run only the scenarios whose name contains this text
var events = TestEnvironment.LoadEvents(path);
Console.WriteLine($"{events.Length} events from {Path.GetFileName(path)}, {repeat} repeats, best of");

var results = new List<Result>();
double? _override = null; // set by a scenario to replace the stopwatch of the whole run

foreach (var type in TestEnvironment.ModelTypes)
    results.Add(await Measure($"cold head: {type.Name}", async () =>
    {
        var stream = TestEnvironment.ColdStream(events);
        await stream.GetModel(type, events.Length);
        return null;
    }));

results.Add(await Measure("cold head: all models", async () =>
{
    var stream = TestEnvironment.ColdStream(events);
    foreach (var type in TestEnvironment.ModelTypes)
        await stream.GetModel(type, events.Length);
    return null;
}));

results.Add(await Measure("cold head: DonationRecords2 for every donor key", async () =>
{
    var stream = TestEnvironment.ColdStream(events);
    var cancelled = events.OfType<CancelDonation>().Select(c => c.Donation).ToHashSet();
    var ids = events.OfType<NewDonation>().Select(d => d.Donation).Where(d => !cancelled.Contains(d)).Take(300).ToArray();
    var calc = TestEnvironment.Services.GetRequiredService<IModelCalculator<DonationRecords2.Value, string>>();
    var context = await stream.GetAtPosition(events.Length);
    foreach (var id in ids)
        await calc.Calculate(context, id);
    return null;
}));

// Warm: the cache has the whole history; a new process reads the head.
{
    var harness = new CacheHarness("bench");
    var repo = new ArrayRepository(events);
    var stream = await harness.Open(repo);
    foreach (var type in TestEnvironment.ModelTypes)
        await stream.GetModel(type, events.Length);
    await stream.Flush();
    results.Add(await Measure("warm head after restart: all models", async () =>
    {
        harness.RestartProcess();
        harness.Service.ResetCounters();
        var s = await harness.Open(repo);
        foreach (var type in TestEnvironment.ModelTypes)
            await s.GetModel(type, events.Length);
        return $"{harness.Service.Reads} reads, {harness.Service.Misses} misses";
    }));
}

// Append: the cache has everything except the last event.
results.Add(await Measure("append one event to a warm cache: all models", async () =>
{
    var harness = new CacheHarness("bench");
    var repo = new ArrayRepository(events);
    var warm = await harness.Open(repo.WithCount(events.Length - 1));
    foreach (var type in TestEnvironment.ModelTypes)
        await warm.GetModel(type, events.Length - 1);
    await warm.Flush();
    harness.RestartProcess();
    harness.Service.ResetCounters();
    var sw = Stopwatch.StartNew();
    var s = await harness.Open(repo);
    foreach (var type in TestEnvironment.ModelTypes)
        await s.GetModel(type, events.Length);
    sw.Stop();
    _override = sw.Elapsed.TotalMilliseconds; // the warm-up of the cache is setup, not the measurement
    return $"{harness.Service.Reads} reads, {harness.Service.Misses} misses, {harness.Service.Writes} writes";
}));

Console.WriteLine();
foreach (var r in results)
    Console.WriteLine($"{r.Name,-60} {r.Milliseconds,8:N0} ms   {r.Note}");
if (jsonOut is not null)
    File.WriteAllText(jsonOut, JsonSerializer.Serialize(results, new JsonSerializerOptions {WriteIndented = true}));

string? ArgValue(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

async Task<Result> Measure(string name, Func<Task<string?>> run)
{
    if (only is not null && !name.Contains(only, StringComparison.OrdinalIgnoreCase))
        return new Result(name, 0, "skipped");
    var best = double.MaxValue;
    string? note = null;
    for (var i = 0; i < repeat + 1; i++) // the first run warms up the JIT and is dropped
    {
        var sw = Stopwatch.StartNew();
        _override = null;
        var n = await run();
        sw.Stop();
        if (i == 0)
            continue;
        var ms = _override ?? sw.Elapsed.TotalMilliseconds;
        if (ms < best)
        {
            best = ms;
            note = n;
        }
    }

    Console.WriteLine($"done: {name}");
    return new Result(name, Math.Round(best, 1), note);
}

record Result(string Name, double Milliseconds, string? Note);
