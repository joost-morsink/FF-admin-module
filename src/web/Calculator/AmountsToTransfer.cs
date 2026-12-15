using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record AmountsToTransfer(ImmutableDictionary<string, MoneyBag> Values) : IModel<AmountsToTransfer>
{
    public static IMetaModel<AmountsToTransfer> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();
    
    private class Meta : IModel<AmountsToTransfer>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override AmountsToTransfer Empty => new(ImmutableDictionary<string, MoneyBag>.Empty);
        public override IEventProcessor<AmountsToTransfer> GetProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);
    }
    public static implicit operator AmountsToTransfer(ImmutableDictionary<string, MoneyBag> values)
        => new(values);

    private class Impl(IContext<Options> cOptions, IContext<CharityFractionSets> cCharityFractionSets, IContext<Charities> cCharities,
        IContext<Donations2, string, Donations2.Details> cDonations, IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : EventProcessor<AmountsToTransfer>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext context)
        {
            return new Calc(previousContext, context, cOptions, cCharityFractionSets, cCharities, cDonations, cDonationRecords);
        }


        private sealed class Calc(IContext previousContext, IContext currentContext, IContext<Options> cOptions, IContext<CharityFractionSets> cCharityFractionSets, IContext<Charities> cCharities,
            IContext<Donations2, string, Donations2.Details> cDonations, IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : BaseCalculation(previousContext, currentContext)
        {
            public ValueTask<Options> CurrentOptions => GetCurrent(cOptions);
            public ValueTask<Charities> CurrentCharities => GetCurrent(cCharities);
            public ValueTask<CharityFractionSets> CurrentCharityFractionSets => GetCurrent(cCharityFractionSets);
            protected override async ValueTask<AmountsToTransfer> NewCharity(AmountsToTransfer model, NewCharity e)
            {
                var newValues = model.Values.SetItem(e.Code, MoneyBag.Empty);
                return new(newValues);
            }

            protected override async ValueTask<AmountsToTransfer> ConvTransfer(AmountsToTransfer model, ConvTransfer e)
            {
                var newValues = model.Values.SetItem(e.Charity, model.Values[e.Charity].Add(e.Currency, -(Real)e.Amount));
                return new(newValues);
            }

            protected override async ValueTask<AmountsToTransfer> ConvExit(AmountsToTransfer model,  ConvExit e)
            {
                var option = (await CurrentOptions).Values[e.Option];
                // Themes are resolved with the current partitions, so changes to a theme also apply to earlier donations
                FractionSet charityFractionSet =
                    CharityFractionSets.ResolveShares(await CurrentCharities, (await CurrentCharityFractionSets).Shares[e.Option]);

                var newValues = AddAmountToCharity(charityFractionSet.Aggregate(model.Values,
                        (acc, frac) =>
                            AddAmountToCharity(acc, frac.Key, option.Currency,
                                frac.Value * option.CharityFraction * e.Amount /
                                (option.G4gFraction + option.CharityFraction)))
                    , "FF", option.Currency,
                    e.Amount * option.G4gFraction / (option.G4gFraction + option.CharityFraction));

                return new(newValues);
            }

            protected override async ValueTask<AmountsToTransfer> CancelDonation(AmountsToTransfer model, CancelDonation e)
            {
                var donation = (await GetPrevious(cDonations, await GetPrevious(cDonations), e.Donation)).Values.GetValueOrDefault(e.Donation);
                if (donation is null)
                    return model;
                // Everything that was allocated out of the donation by exits is claimed back from the beneficiaries
                var exited = await cDonationRecords.ExitedAllocations(PreviousContext, e.Donation);
                if (exited.CharityAmount == 0 && exited.FfAmount == 0)
                    return model;

                var currency = (await CurrentOptions).Values[donation.OptionId].Currency;
                // The beneficiaries are the ones the exits actually allocated to, with the partitions of the time of each exit
                var values = exited.Beneficiaries.Aggregate(model.Values,
                    (acc, b) => AddAmountToCharity(acc, b.Key, currency, -b.Value));
                return new(AddAmountToCharity(values, "FF", currency, -exited.FfAmount));
            }

            private static ImmutableDictionary<string, MoneyBag> AddAmountToCharity(ImmutableDictionary<string, MoneyBag> values,
                string charity, string currency, Real amount)
                => values.SetItem(charity, values.GetValueOrDefault(charity, MoneyBag.Empty).Add(currency, amount));
        }
    }
}
