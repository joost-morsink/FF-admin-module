using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record Allocations(ImmutableList<Allocation2> Values) : IModel<Allocations>
{
    public static IMetaModel<Allocations> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();

    private class Meta : IModel<Allocations>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override Allocations Empty { get; } = new([]);
        public override IEventProcessor<Allocations> GetProcessor(IServiceProvider services)
            => ActivatorUtilities.CreateInstance<Impl>(services);
    }

    public static implicit operator Allocations(ImmutableList<Allocation2> values)
        => new(values);
    
    private class Impl(IContext<CharityFractionSets> cCharityFractionSets, IContext<Charities> cCharities, IContext<Options> cOptions) : EventProcessor<Allocations>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(cCharityFractionSets, cCharities, cOptions, previousContext, currentContext);
        }

        private sealed class Calc(IContext<CharityFractionSets> cCharityFractionSets, IContext<Charities> cCharities, IContext<Options> cOptions, IContext previousContext, IContext currentContext)
            : BaseCalculation(previousContext, currentContext)
        {
            public ValueTask<CharityFractionSets> CurrentCharityFractionSets()
                => GetCurrent(cCharityFractionSets);

            protected override async ValueTask<Allocations> ConvExit(Allocations model, ConvExit e)
            {
                // The partitions and the option fractions that are current at this exit are recorded with the allocation,
                // so the allocation can always be reconstructed as it was made.
                var partitions = CharityFractionSets.PartitionsOf(await GetCurrent(cCharities));
                var option = (await GetCurrent(cOptions)).Values[e.Option];
                var charityFractionSet = CharityFractionSets.ResolveShares(partitions,
                    (await CurrentCharityFractionSets()).Shares[e.Option]);

                var allocation = new Allocation2(
                    e.Timestamp,
                    e.Option,
                    e.Amount,
                    charityFractionSet,
                    option.CharityFraction,
                    option.G4gFraction,
                    partitions
                );

                // Add the new allocation to the existing list of allocations
                return model.Values.Add(allocation);
            }
        }
    }
}
/// <summary>
/// The allocation of an exit. <c>CharityFractions</c> are the ultimate beneficiaries of the option's shares.
/// <c>CharityFraction</c> and <c>G4gFraction</c> are the option fractions at the exit (the rest of the exit goes to Give for Good),
/// <c>Partitions</c> are the partitions of the themes at the exit.
/// </summary>
public record Allocation2(DateTimeOffset Timestamp, string OptionId, Real Amount, FractionSet CharityFractions,
    Real CharityFraction, Real G4gFraction, ImmutableDictionary<string, FractionSet> Partitions);
