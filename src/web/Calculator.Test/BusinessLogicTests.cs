using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;

namespace FfAdmin.Calculator.Test;

[TestClass]
public class BusinessLogicTests
{
    private const decimal TOLERANCE = 0.000001m;
    private static DateTimeOffset _now = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset Next()
        => _now = _now.AddSeconds(1);

    private static IServiceProvider GetServiceProvider()
    {
        var services = new ServiceCollection();
        services
            .AddContext<Index>()
            .AddContext<Options>()
            .AddContext<Charities>()
            .AddContext<OptionWorthHistory>()
            .AddContext<IdealOptionValuations>()
            .AddContext<MinimalExits>()
            .AddContext<ValidationErrors>()
            .AddContext<AmountsToTransfer>()
            .AddContext<HistoryHash>()
            .AddContext<CharityBalance>()
            .AddContext<CumulativeInterest>()
            .AddContext<DonationStatistics>()
            .AddContext<Donations2>()
            .AddContext<OptionWorths2>()
            .AddContext<Donors2>()
            .AddContext<CharityFractionSets>()
            .AddContext<Allocations>()
            .AddContext<AggregatedDonationsAndTransfers>()
            .AddContext<MonthlyDonations>()
            .AddModelCalculator<DonationRecords2, DonationRecords2.Value, string>()
            .AddModelCalculator<DonorDashboardStats2, DonorDashboardStats2.Stat, string>()
            .AddSingleton<MetaModels>();
        return services.BuildServiceProvider();
    }

    private static readonly IServiceProvider ServiceProvider = GetServiceProvider();

    private static EventStream Stream(params Event[] events)
        => EventStream.Empty(ServiceProvider, IModelCacheStrategy.Default).AddEvents(events);

    // Option "O": 50% charities, 10% Give for Good, 40% reinvestment.
    private static Event[] Setup(params string[] extraCharities)
        => new Event[]
            {
                new NewOption
                {
                    Timestamp = Next(), Code = "O", Name = "Option", Currency = "EUR",
                    Charity_fraction = 0.5m, FutureFund_fraction = 0.1m, Reinvestment_fraction = 0.4m,
                    Bad_year_fraction = 0.01m
                },
                new NewCharity {Timestamp = Next(), Code = "FF", Name = "Give for Good"},
                new NewCharity {Timestamp = Next(), Code = "1", Name = "One"},
                new NewCharity {Timestamp = Next(), Code = "2", Name = "Two"},
            }
            .Concat(extraCharities.Select(c => (Event) new NewCharity {Timestamp = Next(), Code = c, Name = c}))
            .ToArray();

    private static NewDonation Donation(string id, string charity, decimal amount = 10m)
        => new()
        {
            Timestamp = Next(), Execute_timestamp = _now, Donation = id, Donor = "donor", Charity = charity,
            Option = "O", Currency = "EUR", Amount = amount, Exchanged_amount = amount
        };

    private static ConvEnter Enter(decimal invested = 0m)
        => new() {Timestamp = Next(), Option = "O", Invested_amount = invested};

    private static ConvInvest Invest(decimal invested, decimal cash)
        => new() {Timestamp = Next(), Option = "O", Invested_amount = invested, Cash_amount = cash};

    private static ConvLiquidate Liquidate(decimal invested, decimal cash)
        => new() {Timestamp = Next(), Option = "O", Invested_amount = invested, Cash_amount = cash};

    private static ConvExit Exit(decimal amount)
        => new() {Timestamp = Next(), Option = "O", Amount = amount};

    private static ConvTransfer Transfer(string charity, decimal amount)
        => new()
        {
            Timestamp = Next(), Charity = charity, Amount = amount, Currency = "EUR", Exchanged_amount = amount,
            Exchanged_currency = "EUR"
        };

    private static CharityPartition Partition(string charity, params (string holder, decimal fraction)[] parts)
        => new()
        {
            Timestamp = Next(), Charity = charity,
            Partitions = parts.Select(p => new FractionSpec {Holder = p.holder, Fraction = p.fraction}).ToArray()
        };

    private static async Task<T> Last<T>(EventStream stream) where T : class
        => await (await stream.GetLast()).GetContext<T>();

    private static decimal Amount(AmountsToTransfer a, string charity)
        => a.Values.TryGetValue(charity, out var bag) ? bag.Amounts.GetValueOrDefault("EUR") : 0m;

    // ---- Finding 1: AggregatedDonationsAndTransfers must use the donation as it was *before* the event ----

    [TestMethod]
    public async Task UpdateCharityMovesDonatedAmountInAggregates()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            new UpdateCharityForDonation {Timestamp = Next(), Donation = "d1", Charity = "2"}
        }).ToArray());

        var agg = await Last<AggregatedDonationsAndTransfers>(stream);
        var year = _now.Year;
        agg.Data[new(year, "1")].Donated.Amounts["EUR"].Should().Be(0m);
        agg.Data[new(year, "2")].Donated.Amounts["EUR"].Should().Be(10m);
    }

    // ---- Finding 2: DONA_UPDATE_CHARITY must change the allocation ----

    [TestMethod]
    public async Task UpdateCharityOfEnteredDonationMovesShares()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            new UpdateCharityForDonation {Timestamp = Next(), Donation = "d1", Charity = "2"}
        }).ToArray());

        var cfs = await Last<CharityFractionSets>(stream);
        cfs.Shares["O"].GetValueOrDefault("1").Should().BeApproximately(0m, TOLERANCE);
        cfs.Shares["O"]["2"].Should().BeApproximately(10m, TOLERANCE);
    }

    [TestMethod]
    public async Task UpdateCharityOfUnenteredDonationIsUsedOnEnter()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            new UpdateCharityForDonation {Timestamp = Next(), Donation = "d1", Charity = "2"},
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var cfs = await Last<CharityFractionSets>(stream);
        cfs.Shares["O"].GetValueOrDefault("1").Should().BeApproximately(0m, TOLERANCE);
        cfs.Shares["O"]["2"].Should().BeApproximately(10m, TOLERANCE);

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(5m, TOLERANCE);
    }

    // ---- Finding 3: CONV_ENTER without entering donations must still register the invested amount ----

    [TestMethod]
    public async Task EnterWithoutDonationsRegistersInvestedAmount()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
            Enter(11m)
        }).ToArray());

        var worths = await Last<OptionWorths2>(stream);
        worths.Worths["O"].Invested.Should().Be(11m);
        worths.Worths["O"].Cash.Should().Be(0m);
    }

    [TestMethod]
    public async Task EnterWithoutDonationsDoesNotCountInterestTwice()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
            Enter(11m),
            Invest(11m, 0m)
        }).ToArray());

        var ci = await Last<CumulativeInterest>(stream);
        ci.Options["O"].Value.Should().BeApproximately(1.1m, TOLERANCE);
    }

    // ---- Finding 4: empty partition acts as a regular charity ----

    [TestMethod]
    public async Task EmptyPartitionIsRegularCharity()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("1", 1m), ("2", 1m)),
            Partition("T"),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var charities = await Last<Charities>(stream);
        charities.Values["T"].Fractions.Should().BeNull();

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "T").Should().BeApproximately(5m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(1m, TOLERANCE);
    }

    [TestMethod]
    public async Task SelfOnlyPartitionIsRegularCharity()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("T", 1m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "T").Should().BeApproximately(5m, TOLERANCE);
    }

    // ---- Shares stay with the donated charity; partitions are resolved on exit using the current partitions ----

    [TestMethod]
    public async Task EnteredSharesStayWithTheTheme()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Donation("d1", "T"),
            Enter(),
            Partition("T", ("1", 1m), ("2", 3m))
        }).ToArray());

        var cfs = await Last<CharityFractionSets>(stream);
        cfs.Shares["O"]["T"].Should().BeApproximately(10m, TOLERANCE);
        cfs.Shares["O"].ContainsKey("1").Should().BeFalse();
    }

    [TestMethod]
    public async Task ExitUsesPartitionDefinedBeforeDonation()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("1", 1m), ("2", 3m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(1.25m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(3.75m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(1m, TOLERANCE);
    }

    [TestMethod]
    public async Task ExitUsesPartitionDefinedAfterEntering()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Partition("T", ("1", 1m), ("2", 3m)),
            Exit(6m)
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "T").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "1").Should().BeApproximately(1.25m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(3.75m, TOLERANCE);
    }

    [TestMethod]
    public async Task ExitUsesLatestPartitionWhenRepartitioned()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Partition("T", ("1", 1m), ("2", 3m)),
            Partition("T", ("1", 1m), ("2", 1m)),
            Exit(6m)
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(2.5m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(2.5m, TOLERANCE);
    }

    [TestMethod]
    public async Task NestedPartitionIsResolvedOnExit()
    {
        var stream = Stream(Setup("T", "U").Concat(new Event[]
        {
            Partition("U", ("1", 1m), ("2", 1m)),
            Partition("T", ("U", 1m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(2.5m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(2.5m, TOLERANCE);
    }

    [TestMethod]
    public async Task AllocationsResolveThemesOnExit()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Partition("T", ("1", 1m), ("2", 3m)),
            Exit(6m)
        }).ToArray());

        var allocations = await Last<Allocations>(stream);
        var fs = allocations.Values.Single().CharityFractions;
        fs["T"].Should().Be(0m);
        fs["1"].Should().BeApproximately(0.25m, TOLERANCE);
        fs["2"].Should().BeApproximately(0.75m, TOLERANCE);
    }

    // ---- Adversarial sequences (plan item 3c): repeated enters, zero amounts ----

    [TestMethod]
    public async Task RepeatedEntersWithoutNewDonations_ChangeNothing()
    {
        var once = Stream(Setup().Concat(new Event[] {Donation("d1", "1"), Donation("d2", "2"), Enter(), Invest(20m, 0m), Liquidate(10m, 10m), Exit(6m)}).ToArray());
        var thrice = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"), Donation("d2", "2"), Enter(), Enter(), Enter(), Invest(20m, 0m), Liquidate(10m, 10m), Exit(6m)
        }).ToArray());

        var a = await Last<AmountsToTransfer>(once);
        var b = await Last<AmountsToTransfer>(thrice);
        foreach (var charity in new[] {"1", "2", "FF"})
            Amount(b, charity).Should().BeApproximately(Amount(a, charity), TOLERANCE, charity);
        (await Last<ValidationErrors>(thrice)).Errors.Should().BeEmpty();
        (await Last<CharityBalance>(thrice)).Amount.Should().BeApproximately((await Last<CharityBalance>(once)).Amount, TOLERANCE);
    }

    [TestMethod]
    public async Task ZeroAmountDonations_EnterExitAndCancel_WithoutErrors()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("z1", "1", 0m), Donation("d1", "2"), Donation("z2", "2", 0m),
            Enter(), Invest(10m, 0m), Liquidate(5m, 5m), Exit(4m),
            Cancel("z1"), Donation("z3", "1", 0m), Enter(), Cancel("z2"), Cancel("d1")
        }).ToArray());

        (await Last<ValidationErrors>(stream)).Errors.Should().BeEmpty();
        var amounts = await Last<AmountsToTransfer>(stream);
        amounts.Values.Values.SelectMany(v => v.Amounts.Values).Should().OnlyContain(v => v > -TOLERANCE);
        (await Last<CharityBalance>(stream)).Amount.Should().BeApproximately(0m, TOLERANCE, "everything that was exited was claimed back");
    }

    [TestMethod]
    public async Task ExitWithNothingEntered_DoesNotFail()
    {
        var stream = Stream(Setup().Concat(new Event[] {Enter(), Exit(0m), Donation("d1", "1"), Exit(0m)}).ToArray());
        (await Last<ValidationErrors>(stream)).Errors.Should().BeEmpty();
    }

    // ---- MonthlyDonations (registered in production since plan item 2g) ----

    private static NewDonation At(NewDonation donation, DateTimeOffset at)
    {
        donation.Timestamp = at;
        donation.Execute_timestamp = at;
        return donation;
    }

    [TestMethod]
    public async Task MonthlyDonations_CountsDonationsPerMonth_AndTakesCancelledOnesBack()
    {
        var january = new DateTimeOffset(2024, 1, 15, 12, 0, 0, TimeSpan.Zero);
        var stream = Stream(Setup().Concat(new Event[]
        {
            At(Donation("d1", "1", 10m), january),
            At(Donation("d2", "1", 5m), january.AddMonths(1)),
            Cancel("d1", january.AddMonths(2)),
            Cancel("never-existed", january.AddMonths(2).AddSeconds(1))
        }).ToArray());
        var months = (await Last<MonthlyDonations>(stream)).Donations["O"];
        months[new DateOnly(2024, 1, 1)].Exchanged.Should().Be(0m);
        months[new DateOnly(2024, 2, 1)].Exchanged.Should().Be(5m);
        months[new DateOnly(2024, 2, 1)].Donated.Amounts["EUR"].Should().Be(5m);
    }

    // ---- DonorDashboardStats2 with a cancelled donation (K1) ----

    [TestMethod]
    public async Task DonorDashboard_SkipsCancelledDonations_InsteadOfFailing()
    {
        var stream = Stream(Setup().Concat(new Event[] {Donation("d1", "1"), Donation("d2", "2", 7m), Cancel("d1")}).ToArray());
        var stat = await ServiceProvider.GetRequiredService<IModelCalculator<DonorDashboardStats2.Stat, string>>()
            .Calculate(await stream.GetLast(), "donor");
        stat.Donations.Keys.Should().BeEquivalentTo("d2");
    }

    // ---- Cancellation ----

    private static CancelDonation Cancel(string id, DateTimeOffset? at = null)
        => new() {Timestamp = at ?? Next(), Donation = id};

    [TestMethod]
    public async Task CancelUnenteredDonationRemovesIt()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Donation("d2", "2", 5m),
            Cancel("d1")
        }).ToArray());

        var ow = await Last<OptionWorths2>(stream);
        ow.NumberOfDonations.Should().Be(1);
        ow.TotalUnentered.Should().Be(5m);
        ow.Worths["O"].UnenteredDonations.Select(d => d.Id).Should().BeEquivalentTo("d2");

        var stats = (await Last<DonationStatistics>(stream)).Statistics["EUR"];
        stats.Amount.Should().Be(5m);
        stats.Worth.Should().Be(5m);

        var agg = await Last<AggregatedDonationsAndTransfers>(stream);
        agg.Data[new(_now.Year, "1")].Donated.Amounts["EUR"].Should().Be(0m);
    }

    [TestMethod]
    public async Task CancelIsBookedInTheYearOfTheDonation()
    {
        var donation = Donation("d1", "1");
        var stream = Stream(Setup().Concat(new Event[]
        {
            donation,
            Cancel("d1", donation.Timestamp.AddYears(1))
        }).ToArray());

        var agg = await Last<AggregatedDonationsAndTransfers>(stream);
        agg.Data[new(donation.Timestamp.Year, "1")].Donated.Amounts["EUR"].Should().Be(0m);
        agg.Data.Keys.Should().NotContain(k => k.Year == donation.Timestamp.Year + 1);
    }

    [TestMethod]
    public async Task CancelEnteredDonationRemovesItsShareAndCash()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Donation("d2", "2"),
            Enter(),
            Cancel("d1")
        }).ToArray());

        var worth = (await Last<OptionWorths2>(stream)).Worths["O"];
        worth.Cash.Should().BeApproximately(10m, TOLERANCE);
        worth.DonationFractionDivisor.Should().BeApproximately(10m, TOLERANCE);

        var cfs = (await Last<CharityFractionSets>(stream)).Shares["O"];
        cfs.GetValueOrDefault("1").Should().Be(0m);
        cfs["2"].Should().BeApproximately(10m, TOLERANCE);

        (await Last<OptionWorths2>(stream)).NumberOfDonations.Should().Be(1);
    }

    [TestMethod]
    public async Task CancelEnteredDonationLeavesGrowthToOthers()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Donation("d2", "2"),
            Enter(),
            Invest(14m, 10m),
            Cancel("d1")
        }).ToArray());

        var worth = (await Last<OptionWorths2>(stream)).Worths["O"];
        worth.Cash.Should().BeApproximately(0m, TOLERANCE);
        worth.Invested.Should().BeApproximately(14m, TOLERANCE);
        worth.CalculateFactor().Should().BeApproximately(1.4m, TOLERANCE);
    }

    [TestMethod]
    public async Task CancelAfterExitClawsBackAllocations()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Donation("d2", "2"),
            Enter(),
            Invest(20m, 0m),
            Liquidate(10m, 10m),
            Exit(6m),
            Cancel("d1")
        }).ToArray());

        // Each donation had 3 of the exit: 2.5 for its charity, 0.5 for Give for Good
        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(2.5m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(0.5m, TOLERANCE);

        // The donated amount leaves the cash, the exited part is paid back by the charities
        var worth = (await Last<OptionWorths2>(stream)).Worths["O"];
        worth.Cash.Should().BeApproximately(4m - 10m + 3m, TOLERANCE);
        worth.Invested.Should().BeApproximately(10m, TOLERANCE);
        worth.DonationFractionDivisor.Should().BeApproximately(10m, TOLERANCE);

        var stats = (await Last<DonationStatistics>(stream)).Statistics["EUR"];
        stats.Amount.Should().Be(10m);
        stats.Allocated.Should().BeApproximately(2.5m, TOLERANCE);
        stats.FfAllocated.Should().BeApproximately(0.5m, TOLERANCE);
    }

    [TestMethod]
    public async Task CancelAfterExitAlsoTakesTheClawedBackMoneyOutOfTheCharityBalance()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Donation("d2", "2"),
            Enter(),
            Invest(20m, 0m),
            Liquidate(10m, 10m),
            Exit(6m),
            Cancel("d1")
        }).ToArray());

        // 6 came in with the exit; d1's 3 (2.5 for its charity, 0.5 for Give for Good) is claimed back
        (await Last<CharityBalance>(stream)).Amount.Should().BeApproximately(3m, TOLERANCE);
        (await Last<ValidationErrors>(stream)).Errors.Should().BeEmpty("the balance matches the amounts to transfer");
    }

    [TestMethod]
    public async Task CancelAfterExitClawsBackFromThemeHolders()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("1", 1m), ("2", 3m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m),
            Cancel("d1")
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(0m, TOLERANCE);
    }

    [TestMethod]
    public async Task ExitAllocationsKeepThePartitionOfTheirTime()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("1", 1m), ("2", 3m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m),
            Partition("T", ("1", 1m), ("2", 1m)),
            Exit(0.6m)
        }).ToArray());

        var calc = ServiceProvider.GetRequiredService<IModelCalculator<DonationRecords2.Value, string>>();
        var records = await calc.Calculate(await stream.GetLast(), "d1");
        var allocations = records.Records.Select(r => r.Allocation).OfType<Allocation>().ToList();
        allocations.Should().HaveCount(2);
        allocations[0].Beneficiaries["1"].Should().BeApproximately(1.25m, TOLERANCE);
        allocations[0].Beneficiaries["2"].Should().BeApproximately(3.75m, TOLERANCE);
        allocations[1].Beneficiaries["1"].Should().BeApproximately(0.25m, TOLERANCE);
        allocations[1].Beneficiaries["2"].Should().BeApproximately(0.25m, TOLERANCE);

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(1.5m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(4m, TOLERANCE);
    }

    [TestMethod]
    public async Task ExitAllocationsKeepTheCharityOfTheirTime()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m),
            new UpdateCharityForDonation {Timestamp = Next(), Donation = "d1", Charity = "2"},
            Exit(0.6m),
            Cancel("d1")
        }).ToArray());

        var calc = ServiceProvider.GetRequiredService<IModelCalculator<DonationRecords2.Value, string>>();
        var previous = await (await stream.GetLast()).Previous;
        var allocations = (await calc.Calculate(previous, "d1")).Records.Select(r => r.Allocation).OfType<Allocation>().ToList();
        allocations.Select(a => a.Charity).Should().Equal("1", "2");
        allocations[0].Beneficiaries["1"].Should().BeApproximately(5m, TOLERANCE);
        allocations[1].Beneficiaries["2"].Should().BeApproximately(0.5m, TOLERANCE);

        // The cancellation claims back from the charities that actually received the money
        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(0m, TOLERANCE);
    }

    [TestMethod]
    public async Task CancelClawsBackWithPartitionsAndFractionsOfTheExits()
    {
        var stream = Stream(Setup("T").Concat(new Event[]
        {
            Partition("T", ("1", 1m), ("2", 3m)),
            Donation("d1", "T"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m),
            Partition("T", ("1", 1m), ("2", 1m)),
            new UpdateFractions
            {
                Timestamp = Next(), Code = "O", Charity_fraction = 0.3m, FutureFund_fraction = 0.3m,
                Reinvestment_fraction = 0.4m, Bad_year_fraction = 0.01m
            },
            Cancel("d1")
        }).ToArray());

        var amounts = await Last<AmountsToTransfer>(stream);
        Amount(amounts, "1").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "2").Should().BeApproximately(0m, TOLERANCE);
        Amount(amounts, "FF").Should().BeApproximately(0m, TOLERANCE);
    }

    [TestMethod]
    public async Task CancelUnknownDonationIsAValidationErrorOnly()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Cancel("unknown")
        }).ToArray());

        (await Last<ValidationErrors>(stream)).Errors.Should().ContainSingle();
        (await Last<OptionWorths2>(stream)).NumberOfDonations.Should().Be(1);
        (await Last<DonationStatistics>(stream)).Statistics["EUR"].Amount.Should().Be(10m);
    }

    [TestMethod]
    public async Task CancelKnownDonationIsValid()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Cancel("d1")
        }).ToArray());

        (await Last<ValidationErrors>(stream)).Errors.Should().BeEmpty();
    }

    // ---- DonationRecords2 must report the same amount as AmountsToTransfer ----

    [TestMethod]
    public async Task DonationRecordAllocationMatchesAmountsToTransfer()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m)
        }).ToArray());

        var context = await stream.GetLast();
        var calc = ServiceProvider.GetRequiredService<IModelCalculator<DonationRecords2.Value, string>>();
        var records = await calc.Calculate(context, "d1");
        var allocation = records.Records.Single(r => r.Allocation is not null).Allocation!;

        var amounts = await context.GetContext<AmountsToTransfer>();
        allocation.Charity.Should().Be("1");
        allocation.Amount.Should().BeApproximately(Amount(amounts, "1"), TOLERANCE);
        allocation.Amount.Should().BeApproximately(5m, TOLERANCE);
    }

    // ---- Finding 5: DonationStatistics ----

    [TestMethod]
    public async Task StatisticsSplitCharityAndGiveForGood()
    {
        var stream = Stream(Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
            Liquidate(10m, 0m),
            Exit(6m),
            Transfer("FF", 1m),
            Transfer("1", 5m)
        }).ToArray());

        var stats = (await Last<DonationStatistics>(stream)).Statistics["EUR"];
        stats.Allocated.Should().BeApproximately(5m, TOLERANCE);
        stats.FfAllocated.Should().BeApproximately(1m, TOLERANCE);
        stats.Transferred.Should().BeApproximately(5m, TOLERANCE);
        stats.FfTransferred.Should().BeApproximately(1m, TOLERANCE);
    }

    [TestMethod]
    public async Task StatisticsWorthFollowsIncreaseCashAndInflation()
    {
        var events = Setup().Concat(new Event[]
        {
            Donation("d1", "1"),
            Enter(),
            Invest(10m, 0m),
        }).ToList();
        events.Add(new IncreaseCash {Timestamp = Next(), Option = "O", Amount = 2m});
        var afterCash = await Last<DonationStatistics>(Stream(events.ToArray()));
        afterCash.Statistics["EUR"].Worth.Should().Be(12m);

        events.Add(new ConvInflation
            {Timestamp = Next(), Option = "O", Invested_amount = 10.5m, Inflation_factor = 1.01m});
        var afterInflation = await Last<DonationStatistics>(Stream(events.ToArray()));
        afterInflation.Statistics["EUR"].Worth.Should().Be(12.5m);
    }
}
