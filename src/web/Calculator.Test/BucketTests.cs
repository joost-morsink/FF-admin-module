using FfAdmin.Calculator.Test.Infrastructure;
using FfAdmin.Calculator;
using FfAdmin.Common;
using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator.Test;

/// <summary>
/// A detail bucket must hold exactly the keys that map to it. When the mask grows a new bucket is seeded from the
/// bucket of the previous event under the old mask, which also holds the keys of its sibling; those must be dropped,
/// otherwise a stale copy (for example of a donation that was cancelled in the sibling) is read by events that touch
/// every bucket (ConvEnter) and by anything that enumerates a bucket.
/// </summary>
[TestClass]
[DoNotParallelize]
public class BucketTests
{
    [TestMethod]
    public async Task EveryBucketHoldsOnlyItsOwnKeys_AcrossMaskGrowth()
    {
        var events = TestEnvironment.LoadEvents();
        await AssertBucketsAreClean(events, "synthetic");
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task EveryBucketHoldsOnlyItsOwnKeys_WithCancelsAndUpdates(int seed)
        => await AssertBucketsAreClean(TestEnvironment.Mutate(TestEnvironment.LoadEvents(), seed), $"mutated {seed}");

    /// <summary>
    /// The mask used to follow the number of donations that exist, so cancels at a boundary made it shrink: the
    /// coarser bucket was then built from only one of its two halves, and the keys of the other half were lost.
    /// </summary>
    [TestMethod]
    public async Task MaskNeverShrinks_NoDonationIsLostWhenCancelsCrossABoundary()
    {
        var all = TestEnvironment.LoadEvents();
        var cut = 0;
        var living = new HashSet<string>();
        for (var i = 0; i < all.Length && cut == 0; i++)
        {
            if (all[i] is NewDonation nd) living.Add(nd.Donation);
            if (all[i] is CancelDonation cd) living.Remove(cd.Donation);
            if (living.Count == 497 && all[i] is NewDonation)
                cut = i + 1;
        }

        cut.Should().BeGreaterThan(0);
        var events = all.Take(cut).ToList(); // exactly 497 living donations: the mask has just grown to 5 bits
        var at = events[^1].Timestamp;
        var template = events.OfType<NewDonation>().Last();
        foreach (var id in living.Take(4).ToArray())
            events.Add(new CancelDonation {Timestamp = at = at.AddSeconds(1), Donation = id}); // 497 -> 493: below the boundary
        for (var n = 0; n < 6; n++)
            events.Add(new NewDonation
            {
                Timestamp = at = at.AddSeconds(1), Execute_timestamp = at, Donation = $"after-{n}", Donor = $"after-donor-{n}",
                Charity = template.Charity, Option = template.Option, Currency = template.Currency, Amount = 5m,
                Exchanged_amount = 5m, Transaction_reference = "x"
            }); // 493 -> 499: back over it

        var array = events.ToArray();
        var stream = TestEnvironment.ColdStream(array);
        var lost = new List<string>();
        var existing = new HashSet<string>(living);
        var meta = TestEnvironment.Services.GetRequiredService<MetaModels>().Get(typeof(Donations2))!;
        var previousMask = -1;

        // every position of the window in which the donation count is below the boundary, and the one after it
        for (var position = cut; position <= array.Length; position++)
        {
            if (position > cut)
            {
                if (array[position - 1] is NewDonation nd) existing.Add(nd.Donation);
                if (array[position - 1] is CancelDonation cd) existing.Remove(cd.Donation);
            }

            var ctx = await stream.GetAtPosition(position);
            var header = (Donations2) (await ctx.GetContext(typeof(Donations2)))!;
            header.NumberOfDonations.Should().Be(existing.Count);
            var mask = meta.GetBucket(header, "1")!.Value.MaskBits;
            mask.Should().BeGreaterThanOrEqualTo(previousMask, $"the mask must never shrink (position {position})");
            previousMask = mask;
            foreach (var id in existing)
            {
                var d = (Donations2.Details) (await ctx.GetContext(header, id))!;
                if (!d.Values.ContainsKey(id))
                    lost.Add($"position {position} (mask {header.Peak()}): Donations2 lost {id}");
            }
        }

        lost.Should().BeEmpty();
        var last = (Donations2) (await (await stream.GetAtPosition(array.Length)).GetContext(typeof(Donations2)))!;
        last.Peak().Should().BeGreaterThanOrEqualTo(503, "the peak never goes down: at least 497 + 6 created");
        last.NumberOfDonations.Should().Be(existing.Count);
    }

    private static async Task AssertBucketsAreClean(Event[] events, string label)
    {
        var stream = TestEnvironment.ColdStream(events);
        var metaModels = TestEnvironment.Services.GetRequiredService<MetaModels>();
        var donations = events.OfType<NewDonation>().Select(d => d.Donation).Distinct().ToArray();
        var donors = events.OfType<NewDonation>().Select(d => d.Donor).Distinct().ToArray();
        var violations = new List<string>();
        var maskChanges = 0;
        var previousMask = -1;

        // every 40th event, plus the head: crosses every mask growth of Donations2 (480 > 16 * 2^k)
        var positions = Enumerable.Range(1, events.Length / 40).Select(i => i * 40).Append(events.Length).ToArray();
        foreach (var position in positions)
        {
            var ctx = await stream.GetAtPosition(position);
            foreach (var (type, keys) in new[]
                         {(typeof(Donations2), donations), (typeof(OptionWorths2), donations), (typeof(Donors2), donors)})
            {
                var header = (await ctx.GetContext(type))!;
                var meta = metaModels.Get(type)!;
                if (type == typeof(Donations2))
                {
                    var mask = meta.GetBucket(header, "1")!.Value.MaskBits;
                    if (mask != previousMask) maskChanges++;
                    previousMask = mask;
                }

                // one key per bucket: every bucket is evaluated, an exception (a stale share that can no longer be
                // resolved, see K2) fails the test just like a foreign key does
                foreach (var key in keys.GroupBy(k => meta.GetBucket(header, k)!.Value).Select(g => g.First()))
                {
                    var bucket = meta.GetBucket(header, key)!.Value;
                    var detail = (await ctx.GetContext(header, key))!;
                    var foreign = TestEnvironment.DetailKeys(detail).Where(k => meta.GetBucket(header, k) != bucket).ToArray();
                    if (foreign.Length > 0)
                        violations.Add($"{type.Name}@{position} bucket {bucket.Name}/{bucket.MaskBits} (key {key}) holds {foreign.Length} foreign keys, e.g. {foreign[0]}");
                }
            }
        }

        maskChanges.Should().BeGreaterThan(2, $"the {label} history must grow the mask to be a meaningful test");
        violations.Should().BeEmpty();
    }
}
