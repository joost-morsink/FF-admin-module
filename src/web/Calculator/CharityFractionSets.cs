using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

public record CharityFractionSets(ImmutableDictionary<string, ImmutableDictionary<string, Real>> Shares) : IModel<CharityFractionSets>
{
    public static IMetaModel<CharityFractionSets> GetMetaModel()
        => Meta.Instance;
    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();
    
    private class Meta : IModel<CharityFractionSets>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override CharityFractionSets Empty { get; } = new(ImmutableDictionary<string, ImmutableDictionary<string, Real>>.Empty);
        public override IEventProcessor<CharityFractionSets> GetProcessor(IServiceProvider services)
            => ActivatorUtilities.CreateInstance<Impl>(services);
    }
    public static implicit operator CharityFractionSets(ImmutableDictionary<string, ImmutableDictionary<string, Real>> fractions)
        => new(fractions);
    
    /// <summary>
    /// The partitions of all themes: the charities that have a partition, mapped to that partition.
    /// </summary>
    internal static ImmutableDictionary<string, FractionSet> PartitionsOf(Charities charities)
        => charities.Values
            .Where(c => c.Value.Fractions is {Count: > 0})
            .ToImmutableDictionary(c => c.Key, c => c.Value.Fractions!);

    /// <summary>
    /// Resolves a charity to the charities that ultimately receive its shares.
    /// A regular charity resolves to itself. A theme (a charity with a partition) resolves recursively to the holders
    /// of its partition, weighted by their fractions. A holder that refers to the theme itself (or closes a cycle)
    /// keeps its part at that charity.
    /// </summary>
    internal static ImmutableDictionary<string, Real> Resolve(IReadOnlyDictionary<string, FractionSet> partitions, string charity)
        => Resolve(partitions, charity, ImmutableHashSet<string>.Empty);

    internal static ImmutableDictionary<string, Real> Resolve(Charities charities, string charity)
        => Resolve(PartitionsOf(charities), charity);

    /// <summary>
    /// Resolves a set of shares per charity to the shares per ultimate beneficiary, using the given partitions.
    /// This is applied when money is allocated (on exit), with the partitions that are current at that moment.
    /// </summary>
    internal static ImmutableDictionary<string, Real> ResolveShares(IReadOnlyDictionary<string, FractionSet> partitions, IEnumerable<KeyValuePair<string, Real>> shares)
    {
        var result = ImmutableDictionary<string, Real>.Empty;
        foreach (var (charity, share) in shares.OrderBy(s => s.Key, StringComparer.Ordinal))
        foreach (var (leaf, weight) in Resolve(partitions, charity).OrderBy(l => l.Key, StringComparer.Ordinal))
            result = result.Mutate(leaf, x => x + share * weight);
        return result;
    }

    internal static ImmutableDictionary<string, Real> ResolveShares(Charities charities, IEnumerable<KeyValuePair<string, Real>> shares)
        => ResolveShares(PartitionsOf(charities), shares);

    private static ImmutableDictionary<string, Real> Resolve(IReadOnlyDictionary<string, FractionSet> partitions, string id, ImmutableHashSet<string> visited)
    {
        if (visited.Contains(id)
            || !partitions.TryGetValue(id, out var partition)
            || partition.Count == 0)
            return ImmutableDictionary<string, Real>.Empty.Add(id, 1);

        var path = visited.Add(id);
        var result = ImmutableDictionary<string, Real>.Empty;
        foreach (var (holder, fraction) in partition)
        {
            var resolved = holder == id
                ? ImmutableDictionary<string, Real>.Empty.Add(id, 1)
                : Resolve(partitions, holder, path);
            foreach (var (leaf, weight) in resolved.OrderBy(l => l.Key, StringComparer.Ordinal))
                result = result.Mutate(leaf, x => x + fraction * weight);
        }

        return result;
    }

    private class Impl(IContext<OptionWorths2, string, OptionWorths2.Details> cOptionWorths,
            IContext<Donations2, string, Donations2.Details> cDonations)
        : EventProcessor<CharityFractionSets>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(cOptionWorths, cDonations, previousContext, currentContext);
        }

        private sealed class Calc(IContext<OptionWorths2, string, OptionWorths2.Details> cOptionWorths,
            IContext<Donations2, string, Donations2.Details> cDonations,
            IContext previousContext, IContext currentContext)
            : BaseCalculation(previousContext, currentContext)
        {
            public async ValueTask<OptionWorths2> CurrentOptionWorths()
                => await GetCurrent(cOptionWorths);
            public async ValueTask<OptionWorths2.Details> CurrentOptionWorths(string id)
                => await GetCurrent(cOptionWorths, await CurrentOptionWorths(), id);

            // The donation as it was before the event; the current context already contains the updated charity.
            public async ValueTask<Donation> PreviousDonation(string id)
                => (await GetPrevious(cDonations, await GetPrevious(cDonations), id)).Values[id];

            protected override ValueTask<CharityFractionSets> NewOption(CharityFractionSets model, NewOption e)
                => new(model.Shares.Add(e.Code, ImmutableDictionary<string, Real>.Empty));
            

            protected override async ValueTask<CharityFractionSets> ConvEnter(CharityFractionSets model, ConvEnter e)
            {
                var ow = await CurrentOptionWorths();
                var entering = ow.Worths[e.Option].EnteringDonations;
                if (entering is null) // No donations have entered
                    return model;
                var addedFractions = from d in entering.Donations
                    group d by d.CharityId
                    into g
                    select (g.Key, AddedFraction: g.Sum(d => d.Amount) / entering.Factor);
                var option = model.Shares[e.Option];
                // Shares are kept per charity as donated (a theme is not resolved here, that happens on exit)
                var newOption = addedFractions.Aggregate(option, (acc, af) => acc.Mutate(af.Key, x => x + af.AddedFraction));
                return model.Shares.SetItem(e.Option, newOption);
            }

            protected override async ValueTask<CharityFractionSets> CancelDonation(CharityFractionSets model, CancelDonation e)
            {
                var previousHeader = await GetPrevious(cOptionWorths);
                var share = (await GetPrevious(cOptionWorths, previousHeader, e.Donation)).Shares.GetValueOrDefault(e.Donation);
                if (share is not {IsEntered: true})
                    return model;

                var donation = (await GetPrevious(cDonations, await GetPrevious(cDonations), e.Donation)).Values[e.Donation];
                var option = model.Shares[donation.OptionId].Mutate(donation.CharityId, x => x - share.Share);
                if (option[donation.CharityId] == 0)
                    option = option.Remove(donation.CharityId);
                return model.Shares.SetItem(donation.OptionId, option);
            }

            protected override async ValueTask<CharityFractionSets> UpdateCharityForDonation(CharityFractionSets model, UpdateCharityForDonation e)
            {
                var ow = await CurrentOptionWorths(e.Donation);
                var donationShare = ow.Shares[e.Donation];
                if (!donationShare.IsEntered)
                    return model;

                var donation = await PreviousDonation(e.Donation);
                if (donation.CharityId == e.Charity)
                    return model;
                var option = model.Shares[donation.OptionId];

                var newOption = option
                    .Mutate(donation.CharityId, x => x - donationShare.Share)
                    .Mutate(e.Charity, x => x + donationShare.Share);

                return model.Shares.SetItem(donation.OptionId, newOption);
            }
        }
    }
}
