using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FfAdmin.Calculator.Function;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using CacheImpl = FfAdmin.Calculator.Function.ModelCache;

namespace FfAdmin.Calculator.Test.Infrastructure;

public static class TestEnvironment
{
    /// <summary>The header models registered in Calculator.Function/Program.cs (v1 models and MonthlyDonations are not).</summary>
    public static readonly Type[] ModelTypes =
    [
        typeof(HistoryHash), typeof(Index), typeof(Charities), typeof(Options), typeof(CharityBalance),
        typeof(ValidationErrors), typeof(OptionWorthHistory), typeof(MinimalExits), typeof(IdealOptionValuations),
        typeof(AmountsToTransfer), typeof(CumulativeInterest), typeof(DonationStatistics), typeof(AuditHistory),
        typeof(AggregatedDonationsAndTransfers), typeof(Donations2), typeof(OptionWorths2), typeof(Donors2),
        typeof(CharityFractionSets), typeof(Allocations), typeof(MonthlyDonations)
    ];

    public static IServiceProvider Services { get; } = BuildServices();

    private static IServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services
            .AddContext<HistoryHash>().AddContext<Index>().AddContext<Charities>().AddContext<Options>()
            .AddContext<CharityBalance>().AddContext<ValidationErrors>().AddContext<OptionWorthHistory>()
            .AddContext<MinimalExits>().AddContext<IdealOptionValuations>().AddContext<AmountsToTransfer>()
            .AddContext<CumulativeInterest>().AddContext<DonationStatistics>().AddContext<AuditHistory>()
            .AddContext<AggregatedDonationsAndTransfers>().AddContext<Donations2>().AddContext<OptionWorths2>()
            .AddContext<Donors2>().AddContext<CharityFractionSets>().AddContext<Allocations>().AddContext<MonthlyDonations>()
            .AddModelCalculator<DonationRecords2, DonationRecords2.Value, string>()
            .AddModelCalculator<DonorDashboardStats2, DonorDashboardStats2.Stat, string>()
            .AddModelCalculator<DonationExistence, DonationExistence.Result, IEnumerable<string>>()
            .AddSingleton<MetaModels>();
        return services.BuildServiceProvider();
    }

    // ---- events -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The synthetic history (golden/events.synthetic.jsonl, made by scripts/generate-synthetic-events.py). Set
    /// FF_EVENTS_FILE to run against another file, for example the pseudonymised or unmodified production export
    /// (private, never committed); the golden master is then kept in separate, git-ignored "local" files.
    /// </summary>
    public static Event[] LoadEvents(string? file = null)
    {
        file ??= Environment.GetEnvironmentVariable("FF_EVENTS_FILE")
                 ?? Path.Combine(AppContext.BaseDirectory, "golden", "events.synthetic.jsonl");
        if (!File.Exists(file))
            Assert.Inconclusive($"{file} is not available; generate it with scripts/generate-synthetic-events.py.");
        using var stream = File.OpenRead(file);
        return Event.ReadAll(stream).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Injects the events that the real history does not contain (but that the code must handle): cancellations,
    /// charity updates and zero-amount donations. Deterministic per seed. Inserted events reuse the timestamp of the
    /// event they follow, so the timeline stays ordered.
    /// </summary>
    public static Event[] Mutate(Event[] events, int seed, bool cancels = true, double rate = 0.01)
    {
        var rnd = new Random(seed);
        var result = new List<Event>(events.Length + events.Length / 50);
        var live = new List<string>();
        var charities = events.OfType<NewCharity>().Select(c => c.Code).Where(c => c != "FF").ToArray();
        var template = events.OfType<NewDonation>().First();
        var extra = 0;
        foreach (var e in events)
        {
            result.Add(e);
            if (e is NewDonation nd)
                live.Add(nd.Donation);
            if (rnd.NextDouble() >= rate || live.Count == 0)
                continue;
            var kind = rnd.Next(4);
            if (!cancels && kind == 0)
                kind = 1;
            switch (kind)
            {
                case 0: // cancel
                {
                    var id = live[rnd.Next(live.Count)];
                    live.Remove(id);
                    result.Add(new CancelDonation {Timestamp = e.Timestamp, Donation = id});
                    break;
                }
                case 1: // move to another charity
                    result.Add(new UpdateCharityForDonation
                    {
                        Timestamp = e.Timestamp,
                        Donation = live[rnd.Next(live.Count)],
                        Charity = charities[rnd.Next(charities.Length)]
                    });
                    break;
                default: // zero amount
                {
                    var id = $"9{seed:D2}{extra++:D5}";
                    live.Add(id);
                    result.Add(new NewDonation
                    {
                        Timestamp = e.Timestamp, Execute_timestamp = e.Timestamp, Donation = id,
                        Donor = template.Donor, Charity = charities[rnd.Next(charities.Length)],
                        Option = template.Option, Currency = template.Currency, Amount = 0, Exchanged_amount = 0,
                        Transaction_reference = $"zero-{seed}-{id}"
                    });
                    break;
                }
            }
        }

        return result.ToArray();
    }

    // ---- evaluation -------------------------------------------------------------------------------------------

    public static EventStream ColdStream(Event[] events)
        => new(Services, Services.GetRequiredService<MetaModels>(), new ArrayRepository(events), IModelCache.Empty,
            IModelCacheStrategy.Default);

    public static async Task<object> GetModel(this EventStream stream, Type type, int position)
        => (await (await stream.GetAtPosition(position)).GetContext(type))!;

    /// <summary>Positions worth looking at: after the events that change the model structure, plus the head.</summary>
    public static int[] InterestingPositions(Event[] events, int maxPerType = 4)
    {
        var positions = new SortedSet<int> {1, Math.Min(100, events.Length), events.Length};
        foreach (var group in events.Select((e, i) => (e, i)).GroupBy(x => x.e.Type))
        {
            var items = group.ToArray();
            var take = group.Key is EventType.CONV_EXIT or EventType.META_CHARITY_PARTITION or EventType.CONV_ENTER
                or EventType.DONA_CANCEL or EventType.DONA_UPDATE_CHARITY
                ? Math.Min(items.Length, maxPerType * 2)
                : Math.Min(items.Length, maxPerType);
            for (var k = 0; k < take; k++)
                positions.Add(items[take == 1 ? 0 : k * (items.Length - 1) / (take - 1)].i + 1);
        }

        return positions.ToArray();
    }

    // ---- canonical JSON ---------------------------------------------------------------------------------------

    /// <summary>
    /// JSON with ordinally sorted object keys. Decimals are NOT rounded: sums over dictionaries run in key order, so
    /// the values do not depend on the per-process string hash seed (plan item 1i, K4).
    /// </summary>
    public static string Canonical(object? model)
    {
        if (model is null)
            return "null";
        var node = JsonSerializer.SerializeToNode(model, model.GetType());
        return Canonicalize(node)?.ToJsonString() ?? "null";
    }

    private static JsonNode? Canonicalize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
            {
                var sorted = new JsonObject();
                foreach (var kvp in o.OrderBy(k => k.Key, StringComparer.Ordinal).ToArray())
                    sorted[kvp.Key] = Canonicalize(kvp.Value);
                return sorted;
            }
            case JsonArray a:
                return new JsonArray(a.Select(Canonicalize).ToArray());
            case JsonValue v when v.TryGetValue<decimal>(out var d):
                return JsonNode.Parse(d.ToString("0.############################",
                    System.Globalization.CultureInfo.InvariantCulture));
            default:
                return node?.DeepClone();
        }
    }

    // ---- per-key views of partitioned models and calculators ----------------------------------------------------

    /// <summary>
    /// The entry of ONE key in a detail bucket, or "absent". Buckets are never compared as a whole: their membership
    /// may depend on the evaluation path, while the value of a key is what every engine must agree on (that a bucket
    /// holds only its own keys is asserted separately, in BucketTests).
    /// </summary>
    public static object DetailEntry(object details, string key)
    {
        var property = details.GetType().GetProperty("Values") ?? details.GetType().GetProperty("Shares")
            ?? throw new InvalidOperationException($"{details.GetType().Name} has no Values/Shares");
        var dictionary = (System.Collections.IDictionary) property.GetValue(details)!;
        return dictionary.Contains(key) ? dictionary[key]! : "absent";
    }

    /// <summary>The keys stored in a detail bucket.</summary>
    public static string[] DetailKeys(object details)
    {
        var property = details.GetType().GetProperty("Values") ?? details.GetType().GetProperty("Shares")
            ?? throw new InvalidOperationException($"{details.GetType().Name} has no Values/Shares");
        return ((System.Collections.IDictionary) property.GetValue(details)!).Keys.Cast<string>().ToArray();
    }

    public static string[] Sample(string[] all, int n)
        => all.Length <= n ? all : Enumerable.Range(0, n).Select(i => all[i * (all.Length - 1) / (n - 1)]).ToArray();

    /// <summary>An exception is recorded as the result, so that known bugs are part of the picture, not a crash.</summary>
    public static async Task<string> Try<T>(Func<ValueTask<T>> calculate) where T : notnull
    {
        try
        {
            return Canonical(await calculate());
        }
        catch (Exception ex)
        {
            return $"{{\"exception\":\"{ex.GetType().Name}\"}}";
        }
    }

    /// <summary>
    /// Per-key detail entries (Donations2, OptionWorths2, Donors2) for a sample of keys at one position and, when
    /// asked, the three calculators for a sample of keys. key -> canonical JSON.
    /// </summary>
    public static async Task<Dictionary<string, string>> KeyedViews(EventStream stream, Event[] events, int position,
        bool calculators, int sampleSize = 12)
    {
        var result = new Dictionary<string, string>();
        var donations = Sample(events.OfType<NewDonation>().Select(d => d.Donation).Distinct().ToArray(), sampleSize);
        var donors = Sample(events.OfType<NewDonation>().Select(d => d.Donor).Distinct().ToArray(), sampleSize);
        var ctx = await stream.GetAtPosition(position);

        foreach (var (type, keys) in new[] {(typeof(Donations2), donations), (typeof(OptionWorths2), donations), (typeof(Donors2), donors)})
        {
            var header = (await ctx.GetContext(type))!;
            foreach (var key in keys)
                result[$"{type.Name}/{key}@{position}"] = await Try(async () => DetailEntry((await ctx.GetContext(header, key))!, key));
        }

        if (!calculators)
            return result;

        foreach (var d in donations)
            result[$"DonationRecords2/{d}@{position}"] = await Try(
                () => Services.GetRequiredService<IModelCalculator<DonationRecords2.Value, string>>().Calculate(ctx, d));
        foreach (var d in donors)
            result[$"DonorDashboardStats2/{d}@{position}"] = await Try(
                () => Services.GetRequiredService<IModelCalculator<DonorDashboardStats2.Stat, string>>().Calculate(ctx, d));
        result[$"DonationExistence@{position}"] = await Try(async () =>
        {
            var r = await Services.GetRequiredService<IModelCalculator<DonationExistence.Result, IEnumerable<string>>>()
                .Calculate(ctx, donations.Append("does-not-exist").ToArray());
            // The order of the lists follows the buckets, which is not part of the contract.
            return new DonationExistence.Result(r.Existing.Sort(StringComparer.Ordinal), r.NotExisting.Sort(StringComparer.Ordinal));
        });
        return result;
    }

    public static string Hash(string canonical)
        => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical)))[..16].ToLowerInvariant();

    /// <summary>Source folder of the golden files (they live next to the tests, not in bin).</summary>
    /// <summary>"local." when the tests run on a file given in FF_EVENTS_FILE, so that they never touch the committed masters.</summary>
    public static string GoldenPrefix { get; } =
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FF_EVENTS_FILE")) ? "" : "local.";
    public static string GoldenDirectory { get; } = Path.Combine(SourceDirectory(), "golden");

    private static string SourceDirectory([CallerFilePath] string path = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, ".."));

    // ---- cache path -------------------------------------------------------------------------------------------
}

/// <summary>
/// One branch of the model cache with the production layers (ModelCache over a blob-like service, CachedModelCache
/// over IMemoryCache). Mirrors BaseCalculator.GetEventStream: the history hash is computed first, because
/// ModelCache.Put drops data for positions without a hash entry.
/// </summary>
public sealed class CacheHarness(string branch = "main")
{
    public InMemoryModelCacheService Service { get; } = new();
    public IMemoryCache Memory { get; private set; } = new MemoryCache(new MemoryCacheOptions());
    public ModelCacheOptions Options { get; } = new();
    public string Branch { get; } = branch;

    /// <summary>Simulates a new process: the per-process memory cache is gone, the stored data stays.</summary>
    public void RestartProcess() => Memory = new MemoryCache(new MemoryCacheOptions());

    public IModelCache CreateCache()
        => new CachedModelCache(Branch, new CacheImpl(Service, Branch, Options), Memory);

    public async Task<EventStream> Open(IEventRepository repository, int? baseSequence = null,
        IEnumerable<Event>? theory = null)
    {
        var stream = new EventStream(TestEnvironment.Services, TestEnvironment.Services.GetRequiredService<MetaModels>(),
            repository, CreateCache(), IModelCacheStrategy.Default);
        if (baseSequence.HasValue)
            stream = stream.Prefix(baseSequence.Value);
        if (theory is not null)
            stream = stream.AddEvents(theory);
        await stream.Get<HistoryHash>(await stream.Events.Count());
        await stream.Flush();
        return stream;
    }
}
