using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public class DonorDashboardStats2(IContext<Donors2,string, Donors2.Details> cDonors,
    IContext<Donations2, string, Donations2.Details> cDonations,
    IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : IModelCalculator<DonorDashboardStats2.Stat, string>
{
    public record Stat(ImmutableDictionary<string, StatDetail> Donations);

    public record StatDetail(Donation Donation, ImmutableList<DonationRecord2> Records)
    {
        public DonationRecord2 LastRecord()
            => Records.OrderByDescending(r => r.Timestamp).First();
    }
    public async ValueTask<Stat> Calculate(IContext context, string parameter)
    {
        var donations = (await cDonors.GetValue(context, parameter)).Values[parameter];
        // A donor keeps the ids of cancelled donations; they no longer exist and have no records.
        var donationRecords = await Task.WhenAll(
            donations.Select(async d =>
            {
                var donation = (await cDonations.GetValue(context, d)).Values.GetValueOrDefault(d);
                return donation is null ? null : new StatDetail(donation, (await cDonationRecords.Calculate(context, d)).Records);
            }));
        var result = donationRecords.OfType<StatDetail>().ToImmutableDictionary(t => t.Donation.Id);
        return new(result);
    }
}
