using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record MonthlyDonations(ImmutableDictionary<string, ImmutableSortedDictionary<DateOnly, MonthlyDonations.Data>> Donations) : IModel<MonthlyDonations>
{
    public static IMetaModel<MonthlyDonations> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();
    
    private class Meta : IModel<MonthlyDonations>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override MonthlyDonations Empty => MonthlyDonations.Empty;
        public override IEventProcessor<MonthlyDonations> GetProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);
    }
    private static DateOnly ToMonth(DateOnly date)
        => new (date.Year, date.Month, 1);
    private static DateOnly ToMonth(DateTimeOffset date)
        => ToMonth(date.ToUniversalTime().DateTime);
    private static DateOnly ToMonth(DateTime date)
        => new(date.Year, date.Month,1);
    
    public record Data(MoneyBag Donated, Real Exchanged)
    {
        public static Data Empty { get; } = new Data(MoneyBag.Empty, 0);
    }

    public MonthlyDonations Add(string option, DateOnly month, string currency, Real amount, Real exchanged)
    {
        month = ToMonth(month);
        var perOption = Donations.GetValueOrDefault(option) ?? ImmutableSortedDictionary<DateOnly, Data>.Empty;
        var perMonth = perOption.GetValueOrDefault(month) ?? Data.Empty;
        var newDonations = perOption.SetItem(month, perMonth with
        {
            Donated = perMonth.Donated.Add(currency, amount),
            Exchanged = perMonth.Exchanged + exchanged
        });
        return Donations.SetItem(option, newDonations);
    }
    public static implicit operator MonthlyDonations(ImmutableDictionary<string, ImmutableSortedDictionary<DateOnly, Data>> donations)
        => new (donations);

    public static MonthlyDonations Empty { get; } = new(ImmutableDictionary<string, ImmutableSortedDictionary<DateOnly, Data>>.Empty);

    public static IEventProcessor<MonthlyDonations> GetProcessor(IServiceProvider serviceProvider)
        => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);

    private class Impl(IContext<Donations2, string, Donations2.Details> cDonations) : EventProcessor<MonthlyDonations>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calculation(cDonations, previousContext, currentContext);
        }

        private sealed class Calculation(IContext<Donations2, string, Donations2.Details> cDonations, IContext previous, IContext current) : BaseCalculation(previous, current)
        {
            public async ValueTask<Donations2.Details> PreviousDonations(string key) => await GetPrevious(cDonations, await GetPrevious(cDonations), key);
            protected override async ValueTask<MonthlyDonations> NewDonation(MonthlyDonations model, NewDonation e)
            {
                return model.Add(e.Option, ToMonth(e.Timestamp), e.Currency, e.Amount, e.Exchanged_amount);
            }

            protected override async ValueTask<MonthlyDonations> CancelDonation(MonthlyDonations model, CancelDonation e)
            {
                // Cancelling a donation that does not exist changes nothing (as in DonationStatistics).
                var donation = (await PreviousDonations(e.Donation)).Values.GetValueOrDefault(e.Donation);
                if (donation is null)
                    return model;
                return model.Add(donation.OptionId, ToMonth(donation.Timestamp), donation.OriginalCurrency, -donation.OriginalAmount, -donation.Amount);
            }
        }
    }
}
