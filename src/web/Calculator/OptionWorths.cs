using System.Security;
using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator;

[Obsolete("Use OptionWorths2 instead")]
public record OptionWorths(ImmutableDictionary<string, OptionWorth> Worths) : IModel<OptionWorths>
{
    public static IMetaModel<OptionWorths> GetMetaModel()
        => Meta.Instance;

    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();

    private class Meta : IModel<OptionWorths>.BaseSimpleMetaModel
    {
        public static Meta Instance { get; } = new();
        public override OptionWorths Empty => new(ImmutableDictionary<string, OptionWorth>.Empty);

        public override IEventProcessor<OptionWorths> GetProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);
    }

    public static implicit operator OptionWorths(ImmutableDictionary<string, OptionWorth> dict)
        => new(dict);

    public OptionWorths Mutate(string key, Func<OptionWorth, OptionWorth> mutator)
        => new(Worths.SetItem(key, mutator(Worths[key])));

    private class Impl(IContext<Donations> cDonations) : EventProcessor<OptionWorths>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(previousContext, currentContext, cDonations);
        }

        private sealed class Calc(IContext previousContext, IContext currentContext, IContext<Donations> cDonations)
            : BaseCalculation(previousContext, currentContext)
        {
            public ValueTask<Donations> CurrentDonations => GetCurrent(cDonations);
            public ValueTask<Donations> PreviousDonations => GetPrevious(cDonations);

            protected override async ValueTask<OptionWorths> NewDonation(OptionWorths model, NewDonation e)
            {
                return model.Mutate(e.Option, option =>
                {
                    var donation = new Donation(e.Donation, e.Timestamp, e.Execute_timestamp, e.Option, e.Charity,
                        (Real)e.Exchanged_amount, e.Currency, (Real)e.Amount);

                    return option with {UnenteredDonations = option.UnenteredDonations.Add(donation)};
                });
            }

            protected override async ValueTask<OptionWorths> CancelDonation(OptionWorths model, CancelDonation e)
            {
                var donation = (await PreviousDonations).Values.GetValueOrDefault(e.Donation);
                if (donation is null)
                    return model;

                return model.Mutate(donation.OptionId, option =>
                {
                    var unenteredDonation = option.UnenteredDonations.FirstOrDefault(d => d.Id == e.Donation);
                    if (unenteredDonation is null)
                    {
                        if (option.DonationFractions.ContainsKey(e.Donation))
                            return option with {Cash = option.Cash - donation.Amount, DonationFractions = option.DonationFractions.Remove(e.Donation)};
                        return option;
                    }

                    return option with {UnenteredDonations = option.UnenteredDonations.Remove(unenteredDonation)};
                });
            }

            protected override async ValueTask<OptionWorths> NewOption(OptionWorths model, NewOption e)
            {
                var worth = new OptionWorth(e.Code, e.Timestamp, (Real)0, (Real)0, FractionSet.Empty,
                    ImmutableList<Donation>.Empty);
                return model with {Worths = model.Worths.Add(e.Code, worth)};
            }

            protected override async ValueTask<OptionWorths> ConvEnter(OptionWorths model, ConvEnter e)
            {
                return model.Mutate(e.Option, option =>
                {
                    var oldWorth = (Real)(e.Invested_amount + option.Cash);

                    var donations = option.UnenteredDonations.ToLookup(ue => ue.ExecuteTimestamp <= e.Timestamp);
                    var newCash = donations[true].Sum(ue => ue.Amount);

                    var fractions = model.Worths[e.Option].DonationFractions;
                    fractions = fractions.AddRange(from don in donations[true]
                        select (don.Id, don.Amount / (oldWorth == 0 ? 1 : oldWorth)));

                    return option with
                    {
                        Cash = option.Cash + newCash,
                        Timestamp = e.Timestamp,
                        DonationFractions = fractions,
                        Invested = e.Invested_amount,
                        UnenteredDonations = donations[false].ToImmutableList()
                        
                    };
                });
            }

            protected override async ValueTask<OptionWorths> ConvInvest(OptionWorths model, ConvInvest e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Invested = e.Invested_amount, Cash = e.Cash_amount});

            protected override async ValueTask<OptionWorths> ConvLiquidate(OptionWorths model, ConvLiquidate e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Cash = e.Cash_amount, Invested = e.Invested_amount});

            protected override async ValueTask<OptionWorths> ConvExit(OptionWorths model, ConvExit e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Cash = option.Cash - e.Amount});

            protected override async ValueTask<OptionWorths> PriceInfo(OptionWorths model, PriceInfo e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Invested = e.Invested_amount});

            protected override async ValueTask<OptionWorths> IncreaseCash(OptionWorths model, IncreaseCash e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Cash = option.Cash + e.Amount});

            protected override async ValueTask<OptionWorths> ConvInflation(OptionWorths model, ConvInflation e)
                => model.Mutate(e.Option, option =>
                    option with {Timestamp = e.Timestamp, Invested = e.Invested_amount});
        }
    }
}

public record OptionWorth(
    string Id,
    DateTimeOffset Timestamp,
    Real Invested,
    Real Cash,
    FractionSet DonationFractions,
    ImmutableList<Donation> UnenteredDonations)
{
    public Real TotalWorth => Invested + Cash;
}

public record OptionWorths2(int NumberOfDonations, Real TotalUnentered, ImmutableDictionary<string, OptionWorths2.Header> Worths,
        int Created = 0)
    : IModel<OptionWorths2, string, OptionWorths2.Details>
{
    /// <summary>The most donations that ever existed at once: the bucket mask never shrinks (see Donations2).</summary>
    public int Peak() => Math.Max(Created, NumberOfDonations);

    static IMetaModel IModel.GetMetaModel()
        => GetMetaModel();

    public static IMetaModel<OptionWorths2, string, Details> GetMetaModel()
        => Meta.Instance;

    private class Meta : IMetaModel<OptionWorths2, string, Details>
    {
        public static Meta Instance { get; } = new();

        public int MaskBits(OptionWorths2 header)
            => MetaModels.MaskBitsForCount(header.Peak());

        public OptionWorths2 Empty => new(0, 0, ImmutableDictionary<string, Header>.Empty);
        public Details EmptyDetail => new(ImmutableDictionary<string, EnteredDonation>.Empty);

        public Bucket? GetBucket(OptionWorths2 header, string key)
            => GetBucket(key, MaskBits(header));

        private Bucket GetBucket(string key, int maskBits)
            => new(KeyHash(key), maskBits);
        public int KeyHash(string key)
            => key.GetNumeric();

        public IEnumerable<string> GetKeysForEvent(Event e)
        {
            return e switch
            {
                NewDonation nd => [nd.Donation],
                CancelDonation cd => [cd.Donation],
                UpdateCharityForDonation ucd => [ucd.Donation],
                _ => []
            };
        }

        public IEventProcessor<OptionWorths2> GetProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<Impl>(serviceProvider);

        public IEventProcessor<Details> GetDetailProcessor(IServiceProvider serviceProvider)
            => ActivatorUtilities.CreateInstance<DetailsImpl>(serviceProvider);

        public Details CleanDetail(Details detail, Bucket bucket)
            => new(detail.Shares.Where(kvp => GetBucket(kvp.Key, bucket.MaskBits) == bucket).ToImmutableDictionary());

        public bool IsMegaEvent(Event e)
            => e is ConvEnter;
    }

    public record Header(
        string Id,
        DateTimeOffset Timestamp,
        Real Invested,
        Real Cash,
        Real DonationFractionDivisor,
        ImmutableList<Donation> UnenteredDonations,
        Entering? EnteringDonations)
    {
        public Real CalculateFactor()
            => DonationFractionDivisor == 0 ? 1 : (Invested + Cash) / DonationFractionDivisor;

        public Real TotalWorth()
            => Cash + Invested;
    }

    public record Details(ImmutableDictionary<string, EnteredDonation> Shares);

    /// <summary>
    /// The shares of a donation in an option. <c>Charities</c> is the history of the charity of the donation, starting
    /// at the moment it entered, so allocations can be attributed to the charity the donation had at the time of an exit.
    /// </summary>
    public record EnteredDonation(DateTimeOffset? Timestamp, Real Share, ImmutableList<CharityAssignment> Charities)
    {
        public EnteredDonation(DateTimeOffset? timestamp, Real share) : this(timestamp, share, ImmutableList<CharityAssignment>.Empty)
        {
        }

        public string? CharityAt(DateTimeOffset timestamp)
            => Charities.LastOrDefault(c => c.Timestamp <= timestamp)?.CharityId;

        public bool IsEntered => Timestamp.HasValue;

        public EnteredDonation() : this(null, 0)
        {
        }
    }

    public record CharityAssignment(DateTimeOffset Timestamp, string CharityId);

    public record Entering(Real Divisor, Real Factor, ImmutableList<Donation> Donations);

    private class Impl(
        IContext<Donations2, string, Donations2.Details> cDonations,
        IContext<OptionWorths2, string, Details> cDetails,
        IModelCalculator<DonationRecords2.Value, string> cDonationRecords) : EventProcessor<OptionWorths2>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(previousContext, currentContext, cDonations, cDetails, cDonationRecords);
        }

        private sealed class Calc(
            IContext previousContext,
            IContext currentContext,
            IContext<Donations2, string, Donations2.Details> cDonations,
            IContext<OptionWorths2, string, Details> cDetails,
            IModelCalculator<DonationRecords2.Value, string> cDonationRecords)
            : BaseCalculation(previousContext, currentContext)
        {
            protected override ValueTask<OptionWorths2> NewOption(OptionWorths2 model, NewOption e)
                => new(model with
                {
                    Worths = model.Worths.Add(e.Code,
                        new Header(e.Code, e.Timestamp, 0, 0, 0, ImmutableList<Donation>.Empty, null))
                });

            protected override ValueTask<OptionWorths2> NewDonation(OptionWorths2 model, NewDonation e)
                => new(new OptionWorths2(
                    model.NumberOfDonations + 1,
                    model.TotalUnentered + (Real)e.Exchanged_amount,
                    model.Worths.SetItem(e.Option,
                        model.Worths[e.Option] with
                        {
                            UnenteredDonations = model.Worths[e.Option].UnenteredDonations.Add(
                                new Donation(e.Donation, e.Timestamp, e.Execute_timestamp, e.Option, e.Charity,
                                    (Real)e.Exchanged_amount, e.Currency, (Real)e.Amount)),
                            EnteringDonations = null
                        }),
                    model.Peak() + 1));

            protected override async ValueTask<OptionWorths2> CancelDonation(OptionWorths2 model, CancelDonation e)
            {
                var donations = await GetPrevious(cDonations);
                var donation = (await GetPrevious(cDonations, donations, e.Donation)).Values.GetValueOrDefault(e.Donation);
                if (donation is null || !model.Worths.TryGetValue(donation.OptionId, out var worth))
                    return model;

                var unentered = worth.UnenteredDonations.FirstOrDefault(d => d.Id == e.Donation);
                if (unentered is not null)
                    return model with
                    {
                        NumberOfDonations = model.NumberOfDonations - 1, Created = model.Peak(),
                        Worths = model.Worths.SetItem(donation.OptionId,
                            worth with {UnenteredDonations = worth.UnenteredDonations.Remove(unentered), EnteringDonations = null}),
                        TotalUnentered = model.TotalUnentered - unentered.Amount
                    };

                // The donation has entered: the donated amount is taken from the cash, except for the part that has
                // already been exited. That part is clawed back from the charities (see AmountsToTransfer).
                var previousHeader = await GetPrevious(cDetails);
                var share = (await GetPrevious(cDetails, previousHeader, e.Donation)).Shares.GetValueOrDefault(e.Donation);
                if (share is not {IsEntered: true})
                    return model with {NumberOfDonations = model.NumberOfDonations - 1, Created = model.Peak()};
                var exited = await cDonationRecords.ExitedAllocations(PreviousContext, e.Donation);
                return model with
                {
                    NumberOfDonations = model.NumberOfDonations - 1, Created = model.Peak(),
                    Worths = model.Worths.SetItem(donation.OptionId, worth with
                    {
                        Cash = worth.Cash - donation.Amount + exited.CharityAmount + exited.FfAmount,
                        DonationFractionDivisor = worth.DonationFractionDivisor - share.Share,
                        EnteringDonations = null
                    })
                };
            }

            protected override ValueTask<OptionWorths2> UpdateCharityForDonation(OptionWorths2 model, UpdateCharityForDonation e)
            {
                // Only donations that have not entered yet are kept in the header.
                // Entered donations are handled by CharityFractionSets, using the shares in the details.
                foreach (var (optionId, worth) in model.Worths)
                {
                    var donation = worth.UnenteredDonations.FirstOrDefault(d => d.Id == e.Donation);
                    if (donation is null)
                        continue;
                    var updated = worth with
                    {
                        UnenteredDonations =
                        worth.UnenteredDonations.Replace(donation, donation with {CharityId = e.Charity}),
                        EnteringDonations = null
                    };
                    return new(model with {Worths = model.Worths.SetItem(optionId, updated)});
                }

                return new(model);
            }

            protected override ValueTask<OptionWorths2> ConvEnter(OptionWorths2 model, ConvEnter e)
            {
                var worth = model.Worths[e.Option];
                var split = worth.UnenteredDonations.ToLookup(d => d.ExecuteTimestamp <= e.Timestamp);
                var entering = split[true].Sum(d => d.Amount);
                if (entering == 0m)
                    return new(model with
                    {
                        Worths = model.Worths.SetItem(e.Option,
                            worth with
                            {
                                Timestamp = e.Timestamp, Invested = e.Invested_amount, EnteringDonations = null
                            })
                    });

                var factor = (worth with {Invested = e.Invested_amount}).CalculateFactor();

                return new(model with
                {
                    TotalUnentered = model.TotalUnentered - entering,
                    Worths = model.Worths.SetItem(e.Option,
                        model.Worths[e.Option] with
                        {
                            Timestamp = e.Timestamp,
                            Invested = e.Invested_amount,
                            Cash = worth.Cash + entering,
                            DonationFractionDivisor = worth.DonationFractionDivisor + entering / factor,
                            UnenteredDonations = split[false].ToImmutableList(),
                            EnteringDonations = new(worth.DonationFractionDivisor + entering / factor, factor, split[true].ToImmutableList())
                        })
                });
            }

            protected override ValueTask<OptionWorths2> ConvExit(OptionWorths2 model, ConvExit e)
                => UpdateAmounts(model, e.Option, e.Timestamp, cash: c => c - e.Amount);

            protected override ValueTask<OptionWorths2> ConvInvest(OptionWorths2 model, ConvInvest e)
                => UpdateAmounts(model, e.Option, e.Timestamp, _ => e.Invested_amount, _ => e.Cash_amount);

            protected override ValueTask<OptionWorths2> ConvLiquidate(OptionWorths2 model, ConvLiquidate e)
                => UpdateAmounts(model, e.Option, e.Timestamp, _ => e.Invested_amount, _ => e.Cash_amount);

            protected override ValueTask<OptionWorths2> PriceInfo(OptionWorths2 model, PriceInfo e)
                => UpdateAmounts(model, e.Option, e.Timestamp, _ => e.Invested_amount);

            protected override ValueTask<OptionWorths2> IncreaseCash(OptionWorths2 model, IncreaseCash e)
                => UpdateAmounts(model, e.Option, e.Timestamp, cash: c => c + e.Amount);

            protected override ValueTask<OptionWorths2> ConvInflation(OptionWorths2 model, ConvInflation e)
                => UpdateAmounts(model, e.Option, e.Timestamp, _ => e.Invested_amount);
            
            private ValueTask<OptionWorths2> UpdateAmounts(OptionWorths2 model, string option, DateTimeOffset timestamp, Func<Real, Real>? invested = null,
                Func<Real, Real>? cash = null)
            {
                invested ??= x => x;
                cash ??= x => x;
                var worth = model.Worths[option];
                return new(model with
                {
                    Worths = model.Worths.SetItem(option,
                        worth with {Timestamp = timestamp, Invested = invested(worth.Invested), Cash = cash(worth.Cash), EnteringDonations = null})
                });
            }
        }
    }

    private class DetailsImpl(IContext<OptionWorths2> cOptionWorths, IContext<Donations2, string, Donations2.Details> cDonations) : EventProcessor<Details>
    {
        protected override BaseCalculation GetCalculation(IContext previousContext, IContext currentContext)
        {
            return new Calc(cOptionWorths, cDonations, previousContext, currentContext);
        }

        private class Calc(
            IContext<OptionWorths2> cOptionWorths,
            IContext<Donations2, string, Donations2.Details> cDonations,
            IContext previousContext,
            IContext currentContext)
            : BaseCalculation(previousContext, currentContext)
        {
            public async ValueTask<Header> CurrentOptionWorthFor(string optionId)
                => (await GetCurrent(cOptionWorths)).Worths[optionId];

            public async ValueTask<Donation> PreviousDonationFor(string donationId)
                => (await GetPrevious(cDonations, await GetPrevious(cDonations), donationId)).Values[donationId];

            public async ValueTask<Donation> CurrentDonationFor(string donationId)
                => (await GetCurrent(cDonations, await GetPrevious(cDonations), donationId)).Values[donationId];

            protected override ValueTask<Details> NewDonation(Details model, NewDonation e)
                => new(new Details(model.Shares.Add(e.Donation, new())));

            protected override ValueTask<Details> CancelDonation(Details model, CancelDonation e)
                => new(new Details(model.Shares.Remove(e.Donation)));

            protected override ValueTask<Details> UpdateCharityForDonation(Details model, UpdateCharityForDonation e)
                => new(model.Shares.TryGetValue(e.Donation, out var share) && share.IsEntered
                    ? new Details(model.Shares.SetItem(e.Donation,
                        share with {Charities = share.Charities.Add(new CharityAssignment(e.Timestamp, e.Charity))}))
                    : model);

            protected override async ValueTask<Details> ConvEnter(Details model, ConvEnter e)
            {
                var optionWorth = await CurrentOptionWorthFor(e.Option);
                var factor = optionWorth.CalculateFactor();
                var newDetails = ImmutableDictionary<string, EnteredDonation>.Empty.ToBuilder();
                foreach (var share in model.Shares)
                {
                    if (share.Value.IsEntered)
                    {
                        newDetails[share.Key] = share.Value;
                        continue;
                    }

                    var donation = await CurrentDonationFor(share.Key);
                    if (donation.OptionId != e.Option // Not the current option
                        || donation.ExecuteTimestamp > e.Timestamp) // Not to be executed yet
                    {
                        newDetails[share.Key] = share.Value;
                        continue;
                    }

                    newDetails[share.Key] = new(e.Timestamp, donation.Amount / factor,
                        ImmutableList.Create(new CharityAssignment(e.Timestamp, donation.CharityId)));
                }

                return new(newDetails.ToImmutable());
            }
        }
    }
}
