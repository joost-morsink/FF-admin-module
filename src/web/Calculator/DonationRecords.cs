using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

/// <summary>
/// What an exit allocated out of a donation. <c>Amount</c> is the part for charities, which is booked under the
/// <c>Charity</c> of the donation and divided over <c>Beneficiaries</c> (the ultimate beneficiaries, when the charity
/// is a theme). <c>FfAmount</c> is the part for Give for Good.
/// </summary>
public record Allocation(string Charity, Real Amount, Real FfAmount, ImmutableDictionary<string, Real> Beneficiaries);

public static class DonationRecordsExt
{
    /// <summary>
    /// The total of everything that was allocated out of a donation by exits so far: the parts for the ultimate
    /// beneficiaries and the part for Give for Good.
    /// </summary>
    public static async ValueTask<ExitedAllocations> ExitedAllocations(
        this IModelCalculator<DonationRecords2.Value, string> calculator, IContext context, string donationId)
    {
        var records = await calculator.Calculate(context, donationId);
        var allocations = records.Records.Select(r => r.Allocation).OfType<Allocation>().ToList();
        var beneficiaries = allocations.SelectMany(a => a.Beneficiaries)
            .Aggregate(ImmutableDictionary<string, Real>.Empty, (acc, b) => acc.Mutate(b.Key, x => x + b.Value));
        return new(beneficiaries, allocations.Sum(a => a.Amount), allocations.Sum(a => a.FfAmount));
    }
}

public record ExitedAllocations(ImmutableDictionary<string, Real> Beneficiaries, Real CharityAmount, Real FfAmount);

public class DonationRecords2(
    IContext<OptionWorthHistory> optionWorthHistory,
    IContext<Allocations> cAllocations,
    IContext<OptionWorths2, string, OptionWorths2.Details> cOptionWorths,
    IContext<Donations2, string, Donations2.Details> cDonations)
    : IModelCalculator<DonationRecords2.Value, string>
{
    public static IModelCalculator<Value, string> Create(IServiceProvider serviceProvider)
        => ActivatorUtilities.CreateInstance<DonationRecords2>(serviceProvider);

    public async ValueTask<Value> Calculate(IContext context, string parameter)
    {
        var worthsHeader = await cOptionWorths.GetValue(context);
        var donationHeader = await cDonations.GetValue(context);
        var donation = (await cDonations.GetValue(context, donationHeader, parameter)).Values[parameter];
        var enteredDonation = (await cOptionWorths.GetValue(context, worthsHeader, parameter)).Shares[parameter];
        var history = (await optionWorthHistory.GetValue(context)).Options[donation.OptionId];
        // The allocations made at each exit hold the partitions and option fractions that were current at that exit.
        var exitAllocations = (await cAllocations.GetValue(context)).Values.Where(a => a.OptionId == donation.OptionId).ToList();
        var exitIndex = 0;

        var result = ImmutableList<DonationRecord2>.Empty.ToBuilder();
        result.Add(new (EventType.DONA_NEW, donation.Timestamp, false, donation.Amount, null));
        
        foreach (var owr in history)
        {
            var exitAllocation = owr.EventType == EventType.CONV_EXIT ? exitAllocations.ElementAtOrDefault(exitIndex++) : null;
            if (!(owr.Timestamp > enteredDonation.Timestamp || owr.Timestamp == enteredDonation.Timestamp && owr.EventType is not EventType.CONV_EXIT and not EventType.CONV_LIQUIDATE))
                continue;

            Allocation? allocation = null;
            if (exitAllocation is not null && owr.Timestamp > enteredDonation.Timestamp)
            {
                // Only the charity fraction of an exit is allocated to charities (the rest goes to Give for Good),
                // exactly as AmountsToTransfer does.
                var exited = (owr.Old.Value - owr.New.Value) * enteredDonation.Share / owr.New.Divisor;
                var total = exitAllocation.G4gFraction + exitAllocation.CharityFraction;
                var charityPart = total == 0 ? 0 : exitAllocation.CharityFraction / total;
                var charityAmount = exited * charityPart;
                // The charity of the donation at the time of the exit
                var charity = enteredDonation.CharityAt(owr.Timestamp) ?? donation.CharityId;
                var beneficiaries = CharityFractionSets.Resolve(exitAllocation.Partitions, charity)
                    .ToImmutableDictionary(b => b.Key, b => b.Value * charityAmount);
                allocation = new Allocation(charity, charityAmount, exited * (1 - charityPart), beneficiaries);
            }
            result.Add(new (owr.EventType, owr.Timestamp, true, owr.New.Value * enteredDonation.Share / owr.New.Divisor, allocation));
        }

        return new(result.ToImmutable());
    }

    public record Value(ImmutableList<DonationRecord2> Records);
}
public record DonationRecord2(EventType eventType, DateTimeOffset Timestamp, bool Entered, Real Worth, Allocation? Allocation);
