using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record DonationStatistics(ImmutableDictionary<string, DonationStatistic> Statistics) : IModel<DonationStatistics>
{
    public static IMetaModel<DonationStatistics> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();

    private class Meta : IModel<DonationStatistics>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override DonationStatistics Empty => new(ImmutableDictionary<string, DonationStatistic>.Empty);
        public override IEventProcessor<DonationStatistics> GetProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);
    }
    public static implicit operator DonationStatistics(ImmutableDictionary<string, DonationStatistic> statistics)
        => new(statistics);
    
    public DonationStatistics Mutate(string currency, Func<DonationStatistic, DonationStatistic> mutator)
        => new(Statistics.SetItem(currency,
            mutator(Statistics.GetValueOrDefault(currency, DonationStatistic.Empty(currency)))));

    private class Impl(IContext<Donations2, string, Donations2.Details> cDonations, IContext<Options> cOptions, IContext<OptionWorths2> cOptionWorths, IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : EventProcessor<DonationStatistics>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(previousContext, currentContext, cDonations, cOptions, cOptionWorths, cDonationRecords);
        }

        private class Calc(IContext previousContext, IContext currentContext, IContext<Donations2, string, Donations2.Details> cDonations, IContext<Options> cOptions, IContext<OptionWorths2> cOptionWorths, IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : BaseCalculation(previousContext, currentContext)
        {
            public async ValueTask<Donation?> GetPreviousDonation(string id)
                => (await GetPrevious(cDonations, await GetPrevious(cDonations), id)).Values.GetValueOrDefault(id);
            public ValueTask<Options> CurrentOptions => GetCurrent(cOptions);
            public ValueTask<OptionWorths2> CurrentOptionWorths => GetCurrent(cOptionWorths);
            
            protected override async ValueTask<DonationStatistics> NewDonation(DonationStatistics model, NewDonation e)
            {
                var option = (await CurrentOptions).Values.GetValueOrDefault(e.Option);
                if (option is null)
                    return model;
                return model.Mutate(option.Currency,
                    s => s with {Worth = s.Worth + e.Exchanged_amount, Amount = s.Amount + e.Exchanged_amount});
            }

            protected override async ValueTask<DonationStatistics> CancelDonation(DonationStatistics model, CancelDonation e)
            {
                var donation = await GetPreviousDonation(e.Donation);
                if (donation is null)
                    return model;
                var option = (await CurrentOptions).Values.GetValueOrDefault(donation.OptionId);
                if (option is null)
                    return model;
                // What has been allocated out of the donation is claimed back
                var exited = await cDonationRecords.ExitedAllocations(PreviousContext, e.Donation);
                return await UpdateWorth(model.Mutate(option.Currency,
                        s => s with
                        {
                            Amount = s.Amount - donation.Amount,
                            Allocated = s.Allocated - exited.CharityAmount,
                            FfAllocated = s.FfAllocated - exited.FfAmount
                        }),
                    option.Currency);
            }

            protected override async ValueTask<DonationStatistics> ConvExit(DonationStatistics model, ConvExit e)
            {
                var option = (await CurrentOptions).Values.GetValueOrDefault(e.Option);
                if (option is null)
                    return model;
                // Same split as AmountsToTransfer: the charity fraction goes to charities, the future fund fraction to Give for Good
                var total = option.CharityFraction + option.G4gFraction;
                var ff = total == 0 ? 0 : e.Amount * option.G4gFraction / total;
                return await UpdateWorth(model.Mutate(option.Currency,
                        s => s with {Allocated = s.Allocated + e.Amount - ff, FfAllocated = s.FfAllocated + ff})
                    , option.Currency);
            }

            protected override async ValueTask<DonationStatistics> ConvTransfer(DonationStatistics model,ConvTransfer e)
            {
                return e.Charity == "FF"
                    ? model.Mutate(e.Currency, s => s with {FfTransferred = s.FfTransferred + e.Amount})
                    : model.Mutate(e.Currency, s => s with {Transferred = s.Transferred + e.Amount});
            }

            protected override ValueTask<DonationStatistics> ConvEnter(DonationStatistics model, ConvEnter e)
                => UpdateWorthByOptionId(model, e.Option);

            protected override ValueTask<DonationStatistics> ConvLiquidate(DonationStatistics model, ConvLiquidate e)
                => UpdateWorthByOptionId(model, e.Option);

            protected override ValueTask<DonationStatistics> ConvInvest(DonationStatistics model, ConvInvest e)
                => UpdateWorthByOptionId(model, e.Option);

            protected override ValueTask<DonationStatistics> PriceInfo(DonationStatistics model, PriceInfo e)
                => UpdateWorthByOptionId(model, e.Option);

            protected override ValueTask<DonationStatistics> ConvInflation(DonationStatistics model, ConvInflation e)
                => UpdateWorthByOptionId(model, e.Option);

            protected override ValueTask<DonationStatistics> IncreaseCash(DonationStatistics model, IncreaseCash e)
                => UpdateWorthByOptionId(model, e.Option);

            private async ValueTask<DonationStatistics> UpdateWorthByOptionId(DonationStatistics model, string optionId)
            {
                if (!(await CurrentOptions).Values.TryGetValue(optionId, out var option))
                    return model;
                return await UpdateWorth(model, option.Currency);
            }

            private async ValueTask<DonationStatistics> UpdateWorth(DonationStatistics model, string currency)
            {
                var currentOptionWorths = await CurrentOptionWorths;
                var currentOptions = await CurrentOptions;
                var totalWorth =
                    
                    (from w in currentOptionWorths.Worths.Values
                        join o in currentOptions.Values.Values on w.Id equals o.Id
                        where o.Currency == currency
                        select w.Cash + w.Invested + w.UnenteredDonations.Sum(ud => ud.Amount)).Sum();
                return model.Mutate(currency, s => s with {Worth = totalWorth});
            }
        }
    }
}

public record DonationStatistic(string Currency, Real Amount, Real Worth, Real Allocated, Real Transferred,
    Real FfAllocated, Real FfTransferred)
{
    public static DonationStatistic Empty(string currency) => new(currency, 0, 0, 0, 0, 0, 0);
}
