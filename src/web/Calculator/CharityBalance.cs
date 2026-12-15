using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record CharityBalance(Real Amount) : IModel<CharityBalance>
{
    public static IMetaModel<CharityBalance> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();

    private class Meta : IModel<CharityBalance>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override CharityBalance Empty { get; } = new((Real)0);
        public override IEventProcessor<CharityBalance> GetProcessor(IServiceProvider services)
            => ActivatorUtilities.CreateInstance<Impl>(services);
    }

    private class Impl(IContext<Donations2, string, Donations2.Details> cDonations,
        IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : EventProcessor<CharityBalance>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(previousContext, currentContext, cDonations, cDonationRecords);
        }

        private sealed class Calc(IContext previousContext, IContext currentContext,
            IContext<Donations2, string, Donations2.Details> cDonations,
            IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : BaseCalculation(previousContext, currentContext)
        {
            // Cancelling a donation undoes what the exits allocated out of it (see AmountsToTransfer.CancelDonation),
            // so the money the exits put in the balance for it is taken out again.
            protected override async ValueTask<CharityBalance> CancelDonation(CharityBalance model, CancelDonation e)
            {
                var donation = (await GetPrevious(cDonations, await GetPrevious(cDonations), e.Donation)).Values.GetValueOrDefault(e.Donation);
                if (donation is null)
                    return model;
                var exited = await cDonationRecords.ExitedAllocations(PreviousContext, e.Donation);
                return new(model.Amount - exited.CharityAmount - exited.FfAmount);
            }

            protected override async ValueTask<CharityBalance> ConvExit(CharityBalance model, ConvExit e)
            {
                return new(model.Amount + e.Amount);
            }

            protected override async ValueTask<CharityBalance> ConvTransfer(CharityBalance model, ConvTransfer e)
            {
                return new(model.Amount - e.Amount);
            }
        }
    }
}
