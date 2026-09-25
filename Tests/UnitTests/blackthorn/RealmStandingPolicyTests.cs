using System;
using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RealmStandingPolicyTests
{
    private const int Albion = (int)eRealm.Albion;
    private const int Hibernia = (int)eRealm.Hibernia;

    private static StandingRolloverSettings Settings => new(dailyCap: 10, qualifyDays: 3, maxRank: 8, unswornMaxRank: 4);

    /// <summary>
    /// The cumulative points of each rank, written out here rather than read from the catalog so a
    /// threshold that moves by accident still fails a test. Index equals rank. Flipping
    /// <see cref="RealmStandingCatalog.BetaRankPacing"/> flips every test that reads this with it.
    /// </summary>
    private static readonly int[] Ladder = RealmStandingCatalog.BetaRankPacing
        ? new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80 }
        : new[] { 0, 50, 130, 230, 340, 460, 590, 740, 900 };

    private static StandingAccountSnapshot NewAccount(int swornRealm = 0, bool isFlexible = false) =>
        new() { SwornRealm = swornRealm, IsFlexible = isFlexible };

    private static readonly DateTime Now = new(2026, 9, 21, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A settling period that has already run out, which is what a fresh account carries.</summary>
    private static DateTime Settled => Now.AddDays(-1);

    #region Presentation

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, EStandingOverflowTier.None)]
    [InlineData(1, EStandingOverflowTier.Little)]
    [InlineData(9, EStandingOverflowTier.Little)]
    [InlineData(10, EStandingOverflowTier.Good)]
    [InlineData(49, EStandingOverflowTier.Good)]
    [InlineData(50, EStandingOverflowTier.Huge)]
    public void GetOverflowTier_BandsTheTotalWithoutRevealingIt(int overflowPoints, EStandingOverflowTier expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.GetOverflowTier(overflowPoints));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Every description ends with the same reminder of how overflow feeds the daily maximum.
    public void GetOverflowDescription_NamesTheRealmOnlyWhenThereIsOverflowToTie()
    {
        const string dailyMaximumReminder = " Overflow points will contribute towards your daily maximum as long as you earn at least one point on that day.";

        Assert.Equal(
            "You have no overflow realm standing points." + dailyMaximumReminder,
            RealmStandingPolicy.GetOverflowDescription(EStandingOverflowTier.None, "Albion"));

        Assert.Equal(
            "You have a good amount of overflow realm standing points tied to Albion." + dailyMaximumReminder,
            RealmStandingPolicy.GetOverflowDescription(EStandingOverflowTier.Good, "Albion"));

        Assert.Equal(
            "You have a huge amount of overflow realm standing points." + dailyMaximumReminder,
            RealmStandingPolicy.GetOverflowDescription(EStandingOverflowTier.Huge));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0, 10, 0)]
    [InlineData(5, 0, 10, 50)]
    [InlineData(25, 10, 30, 75)]
    // A score outside the window still reads as a percentage of that window.
    [InlineData(5, 10, 30, 0)]
    [InlineData(40, 10, 30, 100)]
    // At the ceiling there is no next rank to measure against.
    [InlineData(120, 100, 0, 100)]
    public void GetRankProgressPercent_MeasuresAgainstTheCurrentRankWindow(int standingPoints, int currentRankPoints, int nextRankPoints, int expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.GetRankProgressPercent(standingPoints, currentRankPoints, nextRankPoints));
    }

    #endregion Presentation

    #region Standing day

    [Theory]
    [Trait("Category", "Unit")]
    // 2am US Eastern is 07:00 UTC. A moment before it still belongs to the previous day.
    [InlineData("2026-08-30T06:59:00Z", 20260829)]
    [InlineData("2026-08-30T07:00:00Z", 20260830)]
    [InlineData("2026-08-30T23:00:00Z", 20260830)]
    [InlineData("2026-08-31T06:59:59Z", 20260830)]
    public void GetStandingDay_ClosesAtTheConfiguredLocalHour(string utcNow, int expectedDayKey)
    {
        DateTime now = DateTime.Parse(utcNow, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

        (DateTime _, int dayKey) = RealmStandingPolicy.GetStandingDay(now, rolloverHour: 2, utcOffsetHours: -5);

        Assert.Equal(expectedDayKey, dayKey);
    }

    #endregion Standing day

    #region Rollover replay guard

    [Theory]
    [Trait("Category", "Unit")]
    // The nightly pass refuses a day it has already banked, which is what makes a restart or a
    // double tick harmless.
    [InlineData(20260830, 20260830, true)]
    [InlineData(20260829, 20260830, true)]
    [InlineData(20260831, 20260830, false)]
    public void TheNightlyPassRefusesADayItAlreadyBanked(int earnDay, int lastRolloverDay, bool expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.IsEarnDayAlreadyApplied(forced: false, earnDay, lastRolloverDay));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A staff forced rollover always applies, so the day still in progress can be granted into and
    // rolled repeatedly. Recording the day here would make the command block its own replay.
    [InlineData(20260831, 20260831)]
    [InlineData(20260830, 20260831)]
    [InlineData(20260831, 0)]
    public void AForcedRolloverAlwaysApplies(int earnDay, int lastRolloverDay)
    {
        Assert.False(RealmStandingPolicy.IsEarnDayAlreadyApplied(forced: true, earnDay, lastRolloverDay));
    }

    #endregion Rollover replay guard

    #region Earn streak guard

    [Fact]
    [Trait("Category", "Unit")]
    public void TodaysEarningRealmWinsOverTheOverflowFallback()
    {
        // What a state with today's rows loaded reports. Before the daily rows were loaded on
        // demand, a relog produced realmEarnedToday 0 and this fell through to the fallback below.
        int active = RealmStandingPolicy.GetActiveEarnRealm(
            realmEarnedToday: Albion,
            overflowRealm: Hibernia,
            earnDayStreak: 2,
            pendingPoints: 5,
            overflowPoints: 0);

        Assert.Equal(Albion, active);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OnTheFirstEarningDayLosingTodaysRowsSilencesTheGuard()
    {
        // The exact regression: an account with no streak, no bank and no overflow has nothing but
        // today's rows to say which realm it is running. Reading them as empty makes the guard
        // report that a foreign realm is safe to earn for, which is what breaks the run.
        int withRows = RealmStandingPolicy.GetActiveEarnRealm(
            realmEarnedToday: Albion,
            overflowRealm: 0,
            earnDayStreak: 0,
            pendingPoints: 0,
            overflowPoints: 0);

        int withoutRows = RealmStandingPolicy.GetActiveEarnRealm(
            realmEarnedToday: 0,
            overflowRealm: 0,
            earnDayStreak: 0,
            pendingPoints: 0,
            overflowPoints: 0);

        Assert.True(RealmStandingPolicy.WouldBreakEarnStreak(earningRealm: Hibernia, activeEarnRealm: withRows));
        Assert.False(RealmStandingPolicy.WouldBreakEarnStreak(earningRealm: Hibernia, activeEarnRealm: withoutRows));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MidRunTheOverflowFallbackStillAnswersCorrectly()
    {
        // Why the regression was narrow: once a run is going, overflow carries the realm even with
        // today's rows missing.
        int active = RealmStandingPolicy.GetActiveEarnRealm(
            realmEarnedToday: 0,
            overflowRealm: Albion,
            earnDayStreak: 2,
            pendingPoints: 3,
            overflowPoints: 0);

        Assert.Equal(Albion, active);
        Assert.True(RealmStandingPolicy.WouldBreakEarnStreak(earningRealm: Hibernia, activeEarnRealm: active));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAccountWithNothingRunningBreaksNothing()
    {
        Assert.False(RealmStandingPolicy.WouldBreakEarnStreak(earningRealm: Albion, activeEarnRealm: 0));
        Assert.False(RealmStandingPolicy.WouldBreakEarnStreak(earningRealm: Albion, activeEarnRealm: Albion));
    }

    #endregion Earn streak guard

    #region Choice change cost

    [Theory]
    [Trait("Category", "Unit")]
    // The price the design sets, descending from the top rank: 2p, 1.5p, 1p, 1p, 750g, 750g, 500g, 500g.
    [InlineData(1, 0, 500)]
    [InlineData(2, 0, 500)]
    [InlineData(3, 0, 750)]
    [InlineData(4, 0, 750)]
    [InlineData(5, 1, 0)]
    [InlineData(6, 1, 0)]
    [InlineData(7, 1, 500)]
    [InlineData(8, 2, 0)]
    public void AChoiceChangeCostsWhatTheRankIsWorth(int rank, int platinum, int gold)
    {
        Assert.Equal(Money.GetMoney(0, platinum, gold, 0, 0), RealmStandingCatalog.GetChoiceChangeCost(rank));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryRankThatOffersAChoiceCanHaveThatChoiceBoughtBack()
    {
        for (int rank = 1; rank <= RealmStandingCatalog.MaxRank; rank++)
        {
            // Only one direction is an invariant: a rank with nothing to pick may still keep its
            // price, because a rank emptied while the ladder is retuned will be filled again.
            if (RealmStandingCatalog.HasChoices(rank))
                Assert.True(RealmStandingCatalog.GetChoiceChangeCost(rank) > 0, $"Rank {rank} offers a choice with no price to change it.");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AChangeCostsMoreTheHigherTheRank()
    {
        for (int rank = 2; rank <= RealmStandingCatalog.MaxRank; rank++)
        {
            Assert.True(
                RealmStandingCatalog.GetChoiceChangeCost(rank) >= RealmStandingCatalog.GetChoiceChangeCost(rank - 1),
                $"Rank {rank} must not be cheaper to change than rank {rank - 1}.");
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ARankNeverPickedIsFilledInForFree()
    {
        Assert.True(RealmStandingPolicy.CanChooseBonus(
            targetRank: 2,
            currentRank: 4,
            hasExistingChoice: false,
            hasChangeCredit: false,
            reason: out string reason));

        Assert.Null(reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ChangingAPickNeedsAChangeToHaveBeenBought()
    {
        Assert.False(RealmStandingPolicy.CanChooseBonus(
            targetRank: 2,
            currentRank: 4,
            hasExistingChoice: true,
            hasChangeCredit: false,
            reason: out string reason));

        Assert.Contains("/standing change 2", reason);

        Assert.True(RealmStandingPolicy.CanChooseBonus(
            targetRank: 2,
            currentRank: 4,
            hasExistingChoice: true,
            hasChangeCredit: true,
            reason: out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ARankAboveTheOneHeldCannotBeChosenAtAll()
    {
        Assert.False(RealmStandingPolicy.CanChooseBonus(
            targetRank: 5,
            currentRank: 4,
            hasExistingChoice: false,
            hasChangeCredit: true,
            reason: out string reason));

        Assert.Contains("between 1 and 4", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuyingAChangeQuotesTheRankPriceAndAllowsIt()
    {
        Assert.True(RealmStandingPolicy.CanBuyChoiceChange(
            targetRank: 6,
            currentRank: 8,
            hasExistingChoice: true,
            hasChangeCredit: false,
            money: Money.GetMoney(0, 1, 0, 0, 0),
            cost: out long cost,
            reason: out string reason));

        Assert.Equal(Money.GetMoney(0, 1, 0, 0, 0), cost);
        Assert.Null(reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AChangeCannotBeBoughtTwiceForTheSameRank()
    {
        Assert.False(RealmStandingPolicy.CanBuyChoiceChange(
            targetRank: 6,
            currentRank: 8,
            hasExistingChoice: true,
            hasChangeCredit: true,
            money: Money.GetMoney(0, 100, 0, 0, 0),
            cost: out _,
            reason: out string reason));

        Assert.Contains("already bought a change", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AChangeCannotBeBoughtForARankThatWasNeverPicked()
    {
        // Nothing to buy back, and the pick itself is free, so this must point at /standing choose.
        Assert.False(RealmStandingPolicy.CanBuyChoiceChange(
            targetRank: 6,
            currentRank: 8,
            hasExistingChoice: false,
            hasChangeCredit: false,
            money: Money.GetMoney(0, 100, 0, 0, 0),
            cost: out _,
            reason: out string reason));

        Assert.Contains("/standing choose 6", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AChangeIsRefusedWithoutTheCoinForIt()
    {
        long cost = RealmStandingCatalog.GetChoiceChangeCost(7);

        Assert.False(RealmStandingPolicy.CanBuyChoiceChange(
            targetRank: 7,
            currentRank: 7,
            hasExistingChoice: true,
            hasChangeCredit: false,
            money: cost - 1,
            cost: out long quoted,
            reason: out string reason));

        Assert.Equal(cost, quoted);
        Assert.Contains("which you do not have", reason);

        Assert.True(RealmStandingPolicy.CanBuyChoiceChange(
            targetRank: 7,
            currentRank: 7,
            hasExistingChoice: true,
            hasChangeCredit: false,
            money: cost,
            cost: out _,
            reason: out _));
    }

    #endregion Choice change cost

    #region Wording

    private static StandingBonusGrant Choice(int rank, EStandingBonus bonus)
    {
        Assert.True(RealmStandingCatalog.TryGetChoice(rank, bonus, out StandingBonusGrant grant), $"{bonus} is not offered at rank {rank}.");
        return grant;
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AMultiplierIsDescribedAsAPercentageNotAsItsRawValue()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(1, EStandingBonus.CraftingSpeed));

        Assert.Contains("15%", text);
        Assert.Contains("5% per additional rank", text);
        Assert.Contains("up to 50%", text);
        Assert.DoesNotContain("1.15", text);
        Assert.DoesNotContain("0.05", text);
        Assert.DoesNotContain("1.5", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AReductionReadsAsAReductionWithAPositiveMagnitude()
    {
        // 0.50 must not surface as "increases by -50%".
        string text = RealmStandingCatalog.DescribeGrant(Choice(6, EStandingBonus.ReforgeDuration));

        Assert.StartsWith("Reduces", text);
        Assert.Contains("50%", text);
        Assert.DoesNotContain("-50%", text);
        Assert.DoesNotContain("Increases", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAbsoluteCapIsNotDescribedAsAnIncrease()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(3, EStandingBonus.ResourceCarryCap));

        Assert.Contains("carry 10", text);
        Assert.Contains("base limit is 5", text);
        Assert.DoesNotContain("Increases", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PercentagePointsAreNotDescribedAsAMultiplier()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(6, EStandingBonus.MasterpieceChance));

        Assert.Contains("3 percentage points", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAmountGrowthClauseNamesItsUnit()
    {
        string text = RealmStandingCatalog.DescribeGrantAtRank(Choice(2, EStandingBonus.TinderboxDuration), grantRank: 2, currentRank: 5);

        Assert.Contains("16 minutes longer", text);
        Assert.Contains("3 minutes per rank", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheGrowthClauseDisappearsOnceTheValueIsCapped()
    {
        StandingBonusGrant grant = Choice(1, EStandingBonus.CraftingSpeed);

        Assert.Contains("grows", RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 1, currentRank: 5));
        Assert.DoesNotContain("grows", RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 1, currentRank: 8));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ABonusWithCaveatsSaysSo()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(1, EStandingBonus.GroupExperienceGain));

        Assert.Contains("solo", text);
        Assert.Contains("only the strongest", text);
        // The newcomer top up rides on this bonus, so the offer has to name it.
        Assert.Contains("level 50", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AStubIsNotGivenAnInventedEffect()
    {
        StandingBonusGrant grant = Choice(8, EStandingBonus.ExtractionCrafter);

        Assert.False(RealmStandingCatalog.IsImplemented(EStandingBonus.ExtractionCrafter));
        Assert.Contains("not active yet", RealmStandingCatalog.DescribeGrant(grant));

        // A stub is named and left at that, never given a magnitude it does not have.
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.ExtractionCrafter), RealmStandingCatalog.GetShortLabel(grant));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DoubleDailies_IsLiveAndSaysHowFarTheRepeatGoes()
    {
        StandingBonusGrant grant = Choice(2, EStandingBonus.DoubleDailies);
        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.DoubleDailies));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.DoubleDailies));
        Assert.DoesNotContain("not active yet", text);

        // Both dailies double, the repeat pays the same, and the allowance comes back at the
        // rotation. A player who reads only this sentence must not be surprised by any of the three.
        Assert.Contains("twice", text);
        Assert.Contains("group daily", text);
        Assert.Contains("rotation", text);

        // A switch carries no magnitude, so the chip is the name alone.
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.DoubleDailies), RealmStandingCatalog.GetShortLabel(grant));
        Assert.Equal(DoubleDailiesPolicy.BaseCompletionsPerWindow + 1, DoubleDailiesPolicy.BonusCompletionsPerWindow);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Home Turf is the rank 5 automatic, so it fills 10% faster there and 5% a rank on top, and
    // only for time spent logged out in a town or a capital.
    [InlineData(5, 1.10)]
    [InlineData(6, 1.15)]
    [InlineData(7, 1.20)]
    [InlineData(8, 1.25)]
    public void HomeTurf_FillsFivePercentFasterARankToAQuarterAtTheTop(int currentRank, double expected)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(rank: currentRank, choiceByRank: null);

        Assert.Equal(expected, table.Values[(int)EStandingBonus.HomeTurf], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // It carries three things at once, so the offer has to name all of them.
    public void HomeTurf_OfferNamesTheRestedFillTheLogoutAndTheTeleports()
    {
        StandingBonusGrant grant = RealmStandingCatalog.GetAutomatic(5)[0];

        Assert.Equal(EStandingBonus.HomeTurf, grant.Bonus);
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.HomeTurf));

        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.Contains("rested", text);
        Assert.Contains("10%", text);
        Assert.Contains("up to 25%", text);
        Assert.Contains("log out instantly", text);
        Assert.Contains("teleporters", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Nobody holding it is the common case, and the pool must fill at exactly the ordinary pace.
    public void HomeTurf_LeavesTheRestedFillAloneWithoutTheBonus()
    {
        Assert.Equal(1.0, HomeTurfPolicy.GetRestedFillRate(player: null), 6);
        Assert.False(HomeTurfPolicy.AllowsInstantQuit(player: null));
        Assert.False(HomeTurfPolicy.HasFreeTeleports(player: null));

        long ordinary = RestedExperienceUtil.CalculateBufferToAdd(168.0, RestedExperienceUtil.MAX_RESTED_BUFFER);

        Assert.Equal(ordinary, RestedExperienceUtil.CalculateBufferToAdd(168.0, RestedExperienceUtil.MAX_RESTED_BUFFER, fillRate: 1.0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // A faster fill reaches the same full pool sooner rather than overfilling it.
    public void HomeTurf_AFasterFillStillStopsAtThePool()
    {
        long max = RestedExperienceUtil.MAX_RESTED_BUFFER;

        // A quarter of the week at a quarter more than the ordinary rate.
        Assert.Equal((long)(max * 0.25 * 1.25), RestedExperienceUtil.CalculateBufferToAdd(42.0, max, fillRate: 1.25));
        Assert.Equal(max, RestedExperienceUtil.CalculateBufferToAdd(168.0, max, fillRate: 1.25));
    }

    #region Realm point sharing

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1000, 250, 250)]
    [InlineData(1, 0, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(4, 1, 1)]
    [InlineData(999, 249, 249)]
    [InlineData(0, 0, 0)]
    [InlineData(-500, 0, 0)]
    public void AKillIsSplitAQuarterToTheTargetAndAQuarterToTheCost(long finalAmount, long expectedShared, long expectedCost)
    {
        RealmPointSharingPolicy.GetSplit(finalAmount, out long shared, out long cost);

        Assert.Equal(expectedShared, shared);
        Assert.Equal(expectedCost, cost);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1000)]
    [InlineData(999)]
    [InlineData(7)]
    [InlineData(1)]
    public void TheEarnerKeepsAtLeastHalfOfWhatTheKillPaid(long finalAmount)
    {
        RealmPointSharingPolicy.GetSplit(finalAmount, out long shared, out long cost);
        long kept = finalAmount - shared - cost;

        // Rounding is never allowed to pay out more than the kill was worth, and what it does
        // leave over belongs to the earner rather than the target.
        Assert.True(shared + cost <= finalAmount);
        Assert.True(kept >= finalAmount / 2);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RealmPointSharingIsLiveAndSaysWhatItSharesAndWhatItCosts()
    {
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.RealmPointSharing));

        string description = RealmStandingCatalog.DescribeGrant(Choice(7, EStandingBonus.RealmPointSharing));

        Assert.DoesNotContain("not active yet", description);
        Assert.Contains("/rpshare", description);
        Assert.Contains("player kill", description);
        Assert.Contains("50%", description);
        Assert.Contains("25%", description);
    }

    #endregion

    [Theory]
    [Trait("Category", "Unit")]
    // Declared so the ladder can show the whole shape while the behaviour is still to be written.
    [InlineData(EStandingBonus.ExtractionCrafter, 8)]
    public void ADeclaredStubIsOfferedAtItsRankAndSaysItIsNotLiveYet(EStandingBonus bonus, int rank)
    {
        StandingBonusGrant grant = Choice(rank, bonus);

        Assert.False(RealmStandingCatalog.IsImplemented(bonus));
        Assert.Contains("not active yet", RealmStandingCatalog.DescribeGrant(grant));
        Assert.Equal(RealmStandingCatalog.GetBonusName(bonus), RealmStandingCatalog.GetShortLabel(grant));
        // A stub must still resolve from what a player or the launcher types, or it cannot be
        // picked once it goes live.
        Assert.True(RealmStandingCatalog.TryParseBonus(bonus.ToString(), rank, out EStandingBonus parsed));
        Assert.Equal(bonus, parsed);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StandingMerchant_IsLiveAndListsEveryDustPrice()
    {
        StandingBonusGrant grant = RealmStandingCatalog.GetAutomatic(7)[0];

        Assert.Equal(EStandingBonus.StandingMerchant, grant.Bonus);
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.StandingMerchant));

        string text = RealmStandingCatalog.DescribeGrant(grant);
        Assert.DoesNotContain("not active yet", text);
        Assert.Contains("Veil Dust", text);
        Assert.Contains(GameVeilDustMerchant.BasePrice.ToString(), text);
        Assert.Contains(GameVeilDustMerchant.HardZonePrice.ToString(), text);
        Assert.Contains(GameVeilDustMerchant.EpicZonePrice.ToString(), text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheExtractionBonusIsLiveAndSaysWhatItCosts()
    {
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.SkinGlowExtraction));

        string text = RealmStandingCatalog.DescribeGrant(Choice(7, EStandingBonus.SkinGlowExtraction));

        Assert.DoesNotContain("not active yet", text);
        Assert.Contains("primed", text);
        Assert.Contains("1000", text);
        // One bonus, both cuts.
        Assert.Contains("appearance", text);
        Assert.Contains("glow", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryImplementedBonusHasItsOwnWording()
    {
        for (int rank = 1; rank <= RealmStandingCatalog.MaxRank; rank++)
        {
            foreach (StandingBonusGrant grant in RealmStandingCatalog.GetChoices(rank))
                AssertWorded(grant);

            foreach (StandingBonusGrant grant in RealmStandingCatalog.GetAutomatic(rank))
                AssertWorded(grant);
        }
    }

    private static void AssertWorded(StandingBonusGrant grant)
    {
        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.EndsWith(".", text);

        if (!RealmStandingCatalog.IsImplemented(grant.Bonus))
            return;

        // An implemented bonus must not fall through to the bare "Name {0}" placeholder template.
        Assert.DoesNotContain("{0}", text);

        if (!grant.IsAmount && !RealmStandingCatalog.IsSwitchBonus(grant.Bonus) && !grant.IsTiered)
            Assert.Contains("%", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheShortLabelIsTheNamePlusTheValue()
    {
        // Composed from GetBonusName rather than hard-coded, so retuning a display name is not a
        // test failure. What is pinned is the shape and the unit.
        StandingBonusGrant crafting = Choice(1, EStandingBonus.CraftingSpeed);
        StandingBonusGrant reforge = Choice(6, EStandingBonus.ReforgeDuration);
        StandingBonusGrant carry = Choice(3, EStandingBonus.ResourceCarryCap);

        Assert.Equal($"{RealmStandingCatalog.GetBonusName(EStandingBonus.CraftingSpeed)} +15%", RealmStandingCatalog.GetShortLabel(crafting));
        Assert.Equal($"{RealmStandingCatalog.GetBonusName(EStandingBonus.ReforgeDuration)} -50%", RealmStandingCatalog.GetShortLabel(reforge));
        Assert.Equal($"{RealmStandingCatalog.GetBonusName(EStandingBonus.ResourceCarryCap)} 10", RealmStandingCatalog.GetShortLabel(carry));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ASwitchBonusLabelIsJustItsName()
    {
        StandingBonusGrant channel = RealmStandingCatalog.GetAutomatic(6)[0];

        Assert.Equal(RealmStandingCatalog.GetBonusName(channel.Bonus), RealmStandingCatalog.GetShortLabel(channel));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NeverWasteADrop_IsARankFourSwitchThatSaysWhatItKeeps()
    {
        StandingBonusGrant grant = RealmStandingCatalog.GetAutomatic(4)[0];

        Assert.Equal(EStandingBonus.NeverWasteADrop, grant.Bonus);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.NeverWasteADrop));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.NeverWasteADrop));
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.NeverWasteADrop), RealmStandingCatalog.GetShortLabel(grant));

        string text = RealmStandingCatalog.DescribeGrant(grant);
        Assert.Contains("potion", text);
        Assert.Contains("ten minutes", text);
        Assert.Contains("thirty", text);
        Assert.Contains("an hour", text);
        Assert.Contains("release", text);
        Assert.Contains("resurrected", text);
    }

    #endregion Wording

    #region Qualification

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_BanksUntilTheThirdSameRealmEarningDay()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();
        StandingRolloverSettings settings = Settings;

        Assert.Equal(0, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 1, settings));
        Assert.Equal(0, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 1, settings));
        Assert.Equal(2, account.PendingPoints);

        Assert.Equal(3, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 1, settings));
        Assert.Equal(3, realm.StandingPoints);
        Assert.Equal(0, account.PendingPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_KeepsApplyingOnceQualified()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();
        StandingRolloverSettings settings = Settings;

        for (int day = 0; day < 3; day++)
            RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 1, settings);

        Assert.Equal(1, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 1, settings));
        Assert.Equal(4, realm.StandingPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_EarningForAnotherRealmClearsTheBankAndTheStreak()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot albion = new();
        StandingRealmSnapshot hibernia = new();
        StandingRolloverSettings settings = Settings;

        RealmStandingPolicy.ApplyEarnDay(ref account, ref albion, Albion, 5, settings);
        RealmStandingPolicy.ApplyEarnDay(ref account, ref albion, Albion, 5, settings);
        Assert.Equal(10, account.PendingPoints);

        Assert.Equal(0, RealmStandingPolicy.ApplyEarnDay(ref account, ref hibernia, Hibernia, 1, settings));
        Assert.Equal(1, account.PendingPoints);
        Assert.Equal(1, account.EarnDayStreak);
        Assert.Equal(0, account.OverflowPoints);
        Assert.Equal(Hibernia, account.OverflowRealm);
    }

    #endregion Qualification

    #region Cap and overflow

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_CapsTheFlushTotalAndBanksTheRemainder()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();
        StandingRolloverSettings settings = Settings;

        RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 15, settings);
        RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 15, settings);

        Assert.Equal(10, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 15, settings));
        Assert.Equal(10, realm.StandingPoints);
        Assert.Equal(35, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_DrawsFromOverflowOnlyUpToTheCap()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();
        StandingRolloverSettings settings = Settings;

        for (int day = 0; day < 3; day++)
            RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 15, settings);

        int overflowBefore = account.OverflowPoints;

        // Settle any rank up the banked days paid for, because a realm owing a decision is frozen
        // and would route the next day to overflow instead of drawing from it.
        realm.Rank = RealmStandingCatalog.GetRankForPoints(realm.StandingPoints);
        realm.PendingDecision = false;

        // Earning something under the cap tops the day back up to the cap out of overflow.
        Assert.Equal(10, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 3, settings));
        Assert.Equal(overflowBefore - 7, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_EarningNothingDrawsNothingFromOverflow()
    {
        StandingAccountSnapshot account = NewAccount();
        account.OverflowPoints = 50;
        account.OverflowRealm = Albion;
        account.EarnDayStreak = 3;
        StandingRealmSnapshot realm = new();

        Assert.Equal(0, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 0, Settings));
        Assert.Equal(50, account.OverflowPoints);
        Assert.Equal(0, realm.StandingPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyEarnDay_EarningTheFullCapLeavesOverflowUntouched()
    {
        StandingAccountSnapshot account = NewAccount();
        account.OverflowPoints = 50;
        account.OverflowRealm = Albion;
        account.EarnDayStreak = 3;
        StandingRealmSnapshot realm = new();

        Assert.Equal(10, RealmStandingPolicy.ApplyEarnDay(ref account, ref realm, Albion, 10, Settings));
        Assert.Equal(50, account.OverflowPoints);
    }

    #endregion Cap and overflow

    #region Ranks, ceilings and stalling

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_RankZeroOwesTheDecisionBeforeItBecomesRankOne()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, RealmStandingCatalog.GetThreshold(1), Settings);

        Assert.Equal(0, realm.Rank);   // rank 1 is taken with /standing advance, like every other rank
        Assert.True(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_AboveRankOneTheRankWaitsForTheDecision()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new() { Rank = 1, StandingPoints = RealmStandingCatalog.GetThreshold(1) };

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, RealmStandingCatalog.GetThreshold(2) - realm.StandingPoints, Settings);

        // The rank waits for the player to pick the bonus that comes with it.
        Assert.Equal(1, realm.Rank);
        Assert.True(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_APendingDecisionFreezesTheRealmAndBanksThePoints()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new() { Rank = 3, StandingPoints = 250, PendingDecision = true };

        Assert.Equal(0, RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 10, Settings));
        Assert.Equal(250, realm.StandingPoints);
        Assert.Equal(10, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_UnswornStopsAtOneRankPastTheCeiling()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new() { Rank = 4, StandingPoints = RealmStandingCatalog.GetThreshold(5) - 5 };

        Assert.Equal(5, RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 10, Settings));
        Assert.Equal(RealmStandingCatalog.GetThreshold(5), realm.StandingPoints);
        Assert.Equal(4, realm.Rank);
        Assert.False(realm.PendingDecision);
        Assert.Equal(5, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_SwearingUnlocksTheRankAboveTheUnswornCeiling()
    {
        StandingAccountSnapshot account = NewAccount(swornRealm: Albion);
        StandingRealmSnapshot realm = new() { Rank = 4, StandingPoints = RealmStandingCatalog.GetThreshold(5) - 1 };

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 1, Settings);

        Assert.True(realm.PendingDecision);
        Assert.Equal(4, realm.Rank);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_MaxRankStopsAtItsThresholdAndOwesNothing()
    {
        // There is nothing left to decide at the top rank now that a re-pick is bought with coin,
        // so the score stops dead on the threshold and the surplus goes to overflow.
        StandingAccountSnapshot account = NewAccount(swornRealm: Albion);
        int ceiling = RealmStandingCatalog.GetThreshold(8);
        StandingRealmSnapshot realm = new() { Rank = 8, StandingPoints = ceiling - 4 };

        Assert.Equal(4, RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 10, Settings));
        Assert.Equal(ceiling, realm.StandingPoints);
        Assert.False(realm.PendingDecision);
        Assert.Equal(6, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_MaxRankNeverFreezesOnEarningMore()
    {
        StandingAccountSnapshot account = NewAccount(swornRealm: Albion);
        StandingRealmSnapshot realm = new() { Rank = 8, StandingPoints = RealmStandingCatalog.GetThreshold(8) };

        Assert.Equal(0, RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 500, Settings));
        Assert.False(realm.PendingDecision);
        Assert.Equal(500, account.OverflowPoints);
    }

    #endregion Ranks, ceilings and stalling

    #region Staff rank stepping

    [Theory]
    [Trait("Category", "Unit")]
    // What /standingadmin uprank grants: exactly the gap to the next threshold, from wherever the
    // score sits relative to the threshold of the rank the player currently holds.
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 5)]
    [InlineData(3, -5)]
    public void UprankGrantsExactlyTheGapToTheNextThreshold(int rank, int offsetFromThreshold)
    {
        int points = Ladder[rank] + offsetFromThreshold;
        int target = RealmStandingCatalog.GetThreshold(rank + 1);

        Assert.Equal(Ladder[rank + 1] - points, Math.Max(1, target - points));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UprankLandsExactlyOnTheThresholdAndOwesADecision()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new() { Rank = 2, StandingPoints = Ladder[2] };
        int target = RealmStandingCatalog.GetThreshold(3);

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, target - realm.StandingPoints, Settings);

        Assert.Equal(target, realm.StandingPoints);
        Assert.True(realm.PendingDecision);
        Assert.Equal(2, realm.Rank);            // the rank waits for the player's decision
        Assert.Equal(0, account.OverflowPoints); // nothing spilled, the grant was exact
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UprankFromUnrankedOwesTheRankOneDecisionWithoutGrantingTheRank()
    {
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new();

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, RealmStandingCatalog.GetThreshold(1), Settings);

        Assert.Equal(0, realm.Rank);
        Assert.True(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UprankCannotPushAnUnswornAccountPastTheCeiling()
    {
        // At the unsworn ceiling the points spill to overflow and no decision is armed, which is
        // why the command refuses rather than silently doing nothing.
        StandingAccountSnapshot account = NewAccount();
        StandingRealmSnapshot realm = new() { Rank = 4, StandingPoints = RealmStandingCatalog.GetThreshold(5) };

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 100, Settings);

        Assert.Equal(4, realm.Rank);
        Assert.False(realm.PendingDecision);
        Assert.Equal(100, account.OverflowPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // What /standingadmin downrank leaves behind: the threshold of the rank below.
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    public void DownrankFallsBackToTheThresholdOfTheRankBelow(int rank)
    {
        Assert.Equal(Ladder[rank - 1], RealmStandingCatalog.GetThreshold(rank - 1));
    }

    #endregion Staff rank stepping

    #region Oaths

    [Fact]
    [Trait("Category", "Unit")]
    public void GetForsakenPoints_ClampsToTheUnswornCeiling()
    {
        Assert.Equal(RealmStandingCatalog.GetThreshold(4), RealmStandingPolicy.GetForsakenPoints(Ladder[8], Settings));
        Assert.Equal(Ladder[3], RealmStandingPolicy.GetForsakenPoints(Ladder[3], Settings));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(false, 0, 1, true)]
    [InlineData(false, 1, 1, true)]
    [InlineData(false, 1, 2, false)]
    [InlineData(true, 1, 2, true)]
    public void IsCharacterAllowed_BlocksOffRealmCharactersUnlessStaff(bool isStaff, int swornRealm, int characterRealm, bool expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.IsCharacterAllowed(isStaff, swornRealm, characterRealm));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanSwear_RefusesDuringTheCooldown()
    {
        DateTime now = new(2026, 8, 30, 0, 0, 0, DateTimeKind.Utc);

        Assert.False(RealmStandingPolicy.CanSwear(0, false, 1, now.AddDays(5), default, now, Albion, out _));
        Assert.True(RealmStandingPolicy.CanSwear(0, false, 1, now.AddDays(-1), default, now, Albion, out _));
        Assert.False(RealmStandingPolicy.CanSwear(Hibernia, false, 1, default, default, now, Albion, out _));
    }

    #endregion Oaths

    #region Standings

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, false, EStandingMode.Neutral)]
    [InlineData(0, true, EStandingMode.Flexible)]
    [InlineData(1, false, EStandingMode.Sworn)]
    // An oath outranks the stored flag, so a row that somehow carries both reads as sworn rather
    // than as a flexible account with the run of every realm.
    [InlineData(1, true, EStandingMode.Sworn)]
    public void GetMode_ReadsTheOathBeforeTheStoredFlag(int swornRealm, bool isFlexible, EStandingMode expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.GetMode(swornRealm, isFlexible));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnterFlexible_OnlyFromASettledNeutralAccount()
    {
        Assert.True(RealmStandingPolicy.CanEnterFlexible(0, false, Settled, Now, out _));

        // Already flexible, still settling, and sworn: each is refused for its own reason.
        Assert.False(RealmStandingPolicy.CanEnterFlexible(0, true, Settled, Now, out _));
        Assert.False(RealmStandingPolicy.CanEnterFlexible(0, false, Now.AddDays(3), Now, out _));
        Assert.False(RealmStandingPolicy.CanEnterFlexible(Albion, false, Settled, Now, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanEnterNeutral_OnlyFromASettledFlexibleAccount()
    {
        Assert.True(RealmStandingPolicy.CanEnterNeutral(0, true, Settled, Now, out _));

        Assert.False(RealmStandingPolicy.CanEnterNeutral(0, false, Settled, Now, out _));
        Assert.False(RealmStandingPolicy.CanEnterNeutral(0, true, Now.AddDays(3), Now, out _));
        Assert.False(RealmStandingPolicy.CanEnterNeutral(Albion, true, Settled, Now, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Flexible standing may not swear at all, however long it has been settled.
    public void CanSwear_RefusesFlexibleStandingOutright()
    {
        Assert.False(RealmStandingPolicy.CanSwear(0, true, 4, Settled, Settled, Now, Albion, out string reason));
        Assert.Contains("/standing neutral", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // The week a mode change imposes is also a week before an oath, which is what makes the trip
    // out to flexible standing and back a real decision rather than a detour.
    public void CanSwear_WaitsForTheStandingToSettle()
    {
        Assert.False(RealmStandingPolicy.CanSwear(0, false, 1, Settled, Now.AddDays(5), Now, Albion, out _));
        Assert.True(RealmStandingPolicy.CanSwear(0, false, 1, Settled, Settled, Now, Albion, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // An account that has never changed standing carries no settling date at all, so it may swear
    // the moment it decides to.
    public void CanSwear_ANewAccountNeedNotWait()
    {
        Assert.True(RealmStandingPolicy.CanSwear(0, false, 1, default, default, Now, Albion, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // An oath is sworn on a standing already earned. A realm that has never ranked the player has
    // nothing to swear on, however long every cooldown has been clear.
    public void CanSwear_RefusesARealmTheAccountHasNoRankIn()
    {
        Assert.False(RealmStandingPolicy.CanSwear(0, false, 0, Settled, Settled, Now, Albion, out string reason));
        Assert.Contains($"rank {RealmStandingPolicy.MinimumSwearRank}", reason);

        Assert.True(RealmStandingPolicy.CanSwear(0, false, RealmStandingPolicy.MinimumSwearRank, Settled, Settled, Now, Albion, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // The rank gate is read before the clocks, so a player who has earned nothing is told what to
    // go and do rather than given a date that would not have let them swear anyway.
    public void CanSwear_NamesTheMissingRankRatherThanTheCooldown()
    {
        Assert.False(RealmStandingPolicy.CanSwear(0, false, 0, Now.AddDays(20), Now.AddDays(5), Now, Albion, out string reason));
        Assert.Contains("rank", reason);
        Assert.DoesNotContain("again on", reason);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ApplyStanding_FlexibleTakesTheRankWithoutOwingADecision()
    {
        StandingAccountSnapshot account = NewAccount(isFlexible: true);
        StandingRealmSnapshot realm = new();

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, RealmStandingCatalog.GetThreshold(1), Settings);

        Assert.Equal(1, realm.Rank);
        Assert.False(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // A day big enough to cross two thresholds pays out both ranks, because there is no decision
    // in between to stop on.
    public void ApplyStanding_FlexibleClimbsEveryThresholdOnePassCrosses()
    {
        StandingAccountSnapshot account = NewAccount(isFlexible: true);
        StandingRealmSnapshot realm = new();

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, Ladder[3], Settings);

        Assert.Equal(3, realm.Rank);
        Assert.False(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Flexible standing stops at the same ceiling an unsworn account does, and the points it cannot
    // absorb go to overflow rather than being lost.
    public void ApplyStanding_FlexibleStopsAtTheUnswornCeiling()
    {
        StandingAccountSnapshot account = NewAccount(isFlexible: true);
        StandingRealmSnapshot realm = new();

        RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, Ladder[8], Settings);

        Assert.Equal(Settings.UnswornMaxRank, realm.Rank);
        Assert.False(realm.PendingDecision);
        Assert.Equal(Ladder[8] - RealmStandingCatalog.GetThreshold(5), account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Flexible standing is never frozen, so a realm it earns in keeps taking points where a neutral
    // account with a decision owed would bank them all in overflow.
    public void ApplyStanding_FlexibleIsNeverFrozen()
    {
        StandingAccountSnapshot account = NewAccount(isFlexible: true);
        StandingRealmSnapshot realm = new() { Rank = 1, StandingPoints = Ladder[1] };

        Assert.Equal(10, RealmStandingPolicy.ApplyStanding(ref account, ref realm, Albion, 10, Settings));
        Assert.Equal(0, account.OverflowPoints);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // What crossing into flexible standing does with a decision the player never spent: the rank
    // was already paid for, so it is granted rather than lost.
    public void ResolvePendingAsFlexible_PaysOutTheRankThatWasOwed()
    {
        StandingRealmSnapshot realm = new() { Rank = 1, StandingPoints = Ladder[2], PendingDecision = true };

        Assert.Equal(1, RealmStandingPolicy.ResolvePendingAsFlexible(ref realm, maxRank: 4));
        Assert.Equal(2, realm.Rank);
        Assert.False(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // A decision owed at the ceiling has no rank left to pay out, but it still has to be cleared or
    // the realm would stay frozen for as long as the account is flexible.
    public void ResolvePendingAsFlexible_ClearsTheDecisionEvenWithNoRankToTake()
    {
        StandingRealmSnapshot realm = new() { Rank = 4, StandingPoints = Ladder[4], PendingDecision = true };

        Assert.Equal(0, RealmStandingPolicy.ResolvePendingAsFlexible(ref realm, maxRank: 4));
        Assert.Equal(4, realm.Rank);
        Assert.False(realm.PendingDecision);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Flexible standing holds the automatic bonuses of every rank it has reached and none of the
    // choices, which is the whole of what it gives up. Withholding the choices at the lookup is
    // what leaves the stored picks intact to come back to.
    public void BuildBonusTable_WithheldChoicesStillLeaveTheAutomaticBonuses()
    {
        EStandingBonus[] picked = NoChoices;
        picked[1] = EStandingBonus.CraftingSpeed;

        StandingBonusTable neutral = RealmStandingBonusMgr.BuildBonusTable(rank: 4, choiceByRank: picked);
        StandingBonusTable flexible = RealmStandingBonusMgr.BuildBonusTable(rank: 4, choiceByRank: NoChoices);

        Assert.True(neutral.Values[(int)EStandingBonus.CraftingSpeed] > 0.0);
        Assert.Equal(0.0, flexible.Values[(int)EStandingBonus.CraftingSpeed]);

        // The rank 3 automatic is held either way.
        Assert.Equal(1.0, neutral.Values[(int)EStandingBonus.UnlockStatRespec]);
        Assert.Equal(1.0, flexible.Values[(int)EStandingBonus.UnlockStatRespec]);
    }

    #endregion Standings

    #region Bonus resolution

    private static EStandingBonus[] NoChoices => new EStandingBonus[RealmStandingCatalog.MaxRank + 1];

    private static EStandingBonus[] ChoiceAt(int rank, EStandingBonus bonus)
    {
        EStandingBonus[] choices = NoChoices;
        choices[rank] = bonus;
        return choices;
    }

    private static List<(StandingBonusGrant Grant, int GrantRank)> Grants(params (StandingBonusGrant, int)[] grants)
    {
        return new List<(StandingBonusGrant, int)>(grants);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Rank 2 is still a choice short while the ladder is retuned, so what is pinned here is that
    // every rank hands over exactly one bonus of its own accord and never offers more than three
    // choices.
    public void EveryRankGrantsOneAutomaticBonusAndAtMostThreeChoices()
    {
        for (int rank = 1; rank <= RealmStandingCatalog.MaxRank; rank++)
        {
            Assert.Equal(1, RealmStandingCatalog.GetAutomatic(rank).Count);
            Assert.InRange(RealmStandingCatalog.GetChoices(rank).Count, 0, 3);
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildBonusTable_CarriesAutomaticBonusesUpFromEveryEarnedRank()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(rank: 6, choiceByRank: null);

        // Rank 1 grants the horse route speed and rank 6 the chat channel; a rank 6 player has both.
        Assert.Equal(2, table.Tiers[(int)EStandingBonus.HorseRouteSpeed]);
        Assert.Equal(1.0, table.Values[(int)EStandingBonus.StandingChannel]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildBonusTable_IgnoresRanksTheAccountHasNotEarned()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(rank: 3, choiceByRank: null);

        Assert.Equal(1, table.Tiers[(int)EStandingBonus.HorseRouteSpeed]);
        Assert.Equal(0.0, table.Values[(int)EStandingBonus.StandingChannel]);
        Assert.Equal(0.0, table.Values[(int)EStandingBonus.AccountVault]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildBonusTable_AppliesAStoredChoice()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: 3,
            choiceByRank: ChoiceAt(3, EStandingBonus.RvRFirstKill));

        Assert.Equal(1.05, table.Values[(int)EStandingBonus.RvRFirstKill], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BuildBonusTable_IgnoresAChoiceThatIsNotOfferedAtThatRank()
    {
        // Crafting speed is a rank 1 choice, so naming it at rank 4 resolves to nothing.
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: 4,
            choiceByRank: ChoiceAt(4, EStandingBonus.CraftingSpeed));

        Assert.Equal(0.0, table.Values[(int)EStandingBonus.CraftingSpeed]);
    }

    #endregion Bonus resolution

    #region Amount bonuses

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAmountBonusIsPublishedAsItsLiteralValue()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: 3,
            choiceByRank: ChoiceAt(3, EStandingBonus.ResourceCarryCap));

        // The carry cap is an absolute total, not a multiplier.
        Assert.Equal(10.0, table.Values[(int)EStandingBonus.ResourceCarryCap], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheMasterpieceAndFirstKillAmountsMatchTheCatalog()
    {
        StandingBonusTable masterpiece = RealmStandingBonusMgr.BuildBonusTable(
            rank: 6,
            choiceByRank: ChoiceAt(6, EStandingBonus.MasterpieceChance));

        StandingBonusTable firstKill = RealmStandingBonusMgr.BuildBonusTable(
            rank: 3,
            choiceByRank: ChoiceAt(3, EStandingBonus.FirstKillBonus));

        Assert.Equal(3.0, masterpiece.Values[(int)EStandingBonus.MasterpieceChance], 6);
        Assert.Equal(2.0, firstKill.Values[(int)EStandingBonus.FirstKillBonus], 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The campfire pick is taken at rank 2 and adds three minutes for each rank above it.
    [InlineData(2, 7.0)]
    [InlineData(5, 16.0)]
    [InlineData(8, 25.0)]
    public void AnAmountBonusScalesLikeAMultiplierDoes(int currentRank, double expected)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: currentRank,
            choiceByRank: ChoiceAt(2, EStandingBonus.TinderboxDuration));

        Assert.Equal(expected, table.Values[(int)EStandingBonus.TinderboxDuration], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TwoAmountGrantsOfTheSameBonusSum()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            Grants(
                (StandingBonusGrant.Amount(EStandingBonus.FirstKillBonus, 2), 3),
                (StandingBonusGrant.Amount(EStandingBonus.FirstKillBonus, 1), 5)),
            currentRank: 6);

        Assert.Equal(3.0, table.Values[(int)EStandingBonus.FirstKillBonus], 6);
    }

    #endregion Amount bonuses

    #region Per rank scaling

    [Theory]
    [Trait("Category", "Unit")]
    // The rank 1 choices are tuned so seven ranks of growth land exactly on the cap.
    [InlineData(EStandingBonus.CraftingSpeed, 1.15, 1.50)]
    [InlineData(EStandingBonus.GroupExperienceGain, 1.10, 1.24)]
    public void TheRankOneChoicesReachTheirCapExactlyAtTheTopRank(EStandingBonus bonus, double atRankOne, double atRankEight)
    {
        StandingBonusTable low = RealmStandingBonusMgr.BuildBonusTable(rank: 1, choiceByRank: ChoiceAt(1, bonus));
        StandingBonusTable high = RealmStandingBonusMgr.BuildBonusTable(rank: 8, choiceByRank: ChoiceAt(1, bonus));

        Assert.Equal(atRankOne, low.Values[(int)bonus], 6);
        Assert.Equal(atRankEight, high.Values[(int)bonus], 6);

        RealmStandingCatalog.TryGetChoice(1, bonus, out StandingBonusGrant grant);
        Assert.Equal(grant.MaxValue, high.Values[(int)bonus], 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A grant of 6% growing 2% a rank, capped at 20%.
    [InlineData(2, 1.06)]
    [InlineData(3, 1.08)]
    [InlineData(6, 1.14)]
    [InlineData(8, 1.18)]
    public void ScalingGrant_GrowsWithRanksHeldAboveTheGrantingRank(int currentRank, double expected)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            Grants((StandingBonusGrant.Scaling(EStandingBonus.CraftingSpeed, 1.06, 0.02, maxValue: 1.20), 2)),
            currentRank);

        Assert.Equal(expected, table.Values[(int)EStandingBonus.CraftingSpeed], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ScalingGrant_StopsAtItsCap()
    {
        StandingBonusGrant grant = StandingBonusGrant.Scaling(EStandingBonus.CraftingSpeed, 1.06, 0.02, maxValue: 1.20);

        Assert.Equal(1.06, grant.GetValueAtRank(grantRank: 2, currentRank: 2), 6);
        Assert.Equal(1.20, grant.GetValueAtRank(grantRank: 2, currentRank: 20), 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FlatGrant_DoesNotGrowWithRank()
    {
        StandingBonusGrant grant = StandingBonusGrant.Flat(EStandingBonus.RvRFirstKill, 1.03);

        Assert.Equal(1.03, grant.GetValueAtRank(grantRank: 5, currentRank: 8), 6);
        Assert.False(grant.IsScaling);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AReductionCapsDownwardRatherThanUpward()
    {
        StandingBonusGrant grant = StandingBonusGrant.Scaling(EStandingBonus.ReforgeDuration, 0.90, -0.05, maxValue: 0.75);

        Assert.Equal(0.90, grant.GetValueAtRank(grantRank: 4, currentRank: 4), 6);
        Assert.Equal(0.80, grant.GetValueAtRank(grantRank: 4, currentRank: 6), 6);
        Assert.Equal(0.75, grant.GetValueAtRank(grantRank: 4, currentRank: 8), 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TwoMultiplierGrantsOfTheSameBonusSumTheirPercentages()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            Grants(
                (StandingBonusGrant.Scaling(EStandingBonus.CraftingSpeed, 1.05, 0.02), 2),
                (StandingBonusGrant.Flat(EStandingBonus.CraftingSpeed, 1.12), 4)),
            currentRank: 6);

        // 5% + 2% x 4 ranks = 13%, plus a flat 12%.
        Assert.Equal(1.25, table.Values[(int)EStandingBonus.CraftingSpeed], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ASwitchBonusStaysAtOneHoweverHighTheRank()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(rank: 8, choiceByRank: null);

        Assert.Equal(1.0, table.Values[(int)EStandingBonus.UnlockStatRespec]);
        Assert.Equal(1.0, table.Values[(int)EStandingBonus.StandingChannel]);
    }

    #endregion Per rank scaling

    #region Step unlocks

    [Fact]
    [Trait("Category", "Unit")]
    public void TieredGrant_SupportsIrregularSpacing()
    {
        StandingBonusGrant grant = StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 2, 5, 6);

        Assert.Equal(0, grant.GetTierAtRank(1));
        Assert.Equal(1, grant.GetTierAtRank(2));
        Assert.Equal(1, grant.GetTierAtRank(4));
        Assert.Equal(2, grant.GetTierAtRank(5));
        Assert.Equal(3, grant.GetTierAtRank(6));
        Assert.Equal(3, grant.GetTierAtRank(8));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    [InlineData(7, 3)]
    public void BuildBonusTable_PublishesTheTierReached(int currentRank, int expectedTier)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            Grants((StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 2, 5, 7), 2)),
            currentRank);

        Assert.Equal(expectedTier, table.Tiers[(int)EStandingBonus.BossCheck]);

        // A tiered bonus also reads as held, so either accessor works on it.
        Assert.Equal(1.0, table.Values[(int)EStandingBonus.BossCheck]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TwoTieredGrantsTakeTheHighestTier()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            Grants(
                (StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 2, 8), 2),
                (StandingBonusGrant.Tiered(EStandingBonus.BossCheck, 3, 4, 5), 3)),
            currentRank: 5);

        Assert.Equal(3, table.Tiers[(int)EStandingBonus.BossCheck]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnUnheldTieredBonusReportsNoTier()
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(rank: 8, choiceByRank: null);

        Assert.Equal(0, table.Tiers[(int)EStandingBonus.BossCheck]);
    }

    #endregion Step unlocks

    #region Sources

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EStandingSource.EnhanceForOther, 1, 6)]
    [InlineData(EStandingSource.CraftedItemAssessed, 1, 6)]
    [InlineData(EStandingSource.CraftOrderForOther, 2, 6)]
    [InlineData(EStandingSource.ReforgeContribution, 3, 10)]
    [InlineData(EStandingSource.ZoneExploration, 3, 0)]
    [InlineData(EStandingSource.ZoneNamedKills, 3, 0)]
    [InlineData(EStandingSource.Level50, 30, 0)]
    [InlineData(EStandingSource.RealmRank5, 50, 0)]
    public void ASourceIsWorthItsPointsAndHoldsItsDailyLimit(EStandingSource source, int expectedPoints, int expectedLimit)
    {
        Assert.Equal(expectedPoints, RealmStandingPolicy.GetSourcePoints(source));
        Assert.Equal(expectedLimit, RealmStandingPolicy.GetDailyLimit(source));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EachCountedSourceKeepsItsOwnCounter()
    {
        long counts = 0;
        long counts2 = 0;

        EStandingSource[] sources =
        {
            EStandingSource.EnhanceForOther,
            EStandingSource.CraftedItemAssessed,
            EStandingSource.CraftOrderForOther,
            EStandingSource.ReforgeContribution
        };

        // A distinct value per counter rather than each source's own limit: two sources sharing a
        // limit would hide a write that landed in the wrong slot, and a retuned cap would drift the
        // expectations. That a counter is wide enough for its limit is covered separately.
        for (int i = 0; i < sources.Length; i++)
        {
            int slot = RealmStandingPolicy.GetCountedSourceSlot(sources[i]);
            (counts, counts2) = RealmStandingPolicy.SetSourceCount(counts, counts2, slot, i + 1);
        }

        for (int i = 0; i < sources.Length; i++)
            Assert.Equal(i + 1, RealmStandingPolicy.GetSourceCount(counts, counts2, RealmStandingPolicy.GetCountedSourceSlot(sources[i])));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RewritingOneCounterLeavesTheOthersAlone()
    {
        (long counts, long counts2) = RealmStandingPolicy.SetSourceCount(0, 0, 0, 7);
        (counts, counts2) = RealmStandingPolicy.SetSourceCount(counts, counts2, 1, 3);
        (counts, counts2) = RealmStandingPolicy.SetSourceCount(counts, counts2, 0, 1);

        Assert.Equal(1, RealmStandingPolicy.GetSourceCount(counts, counts2, 0));
        Assert.Equal(3, RealmStandingPolicy.GetSourceCount(counts, counts2, 1));
        Assert.Equal(0, RealmStandingPolicy.GetSourceCount(counts, counts2, 2));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheSecondWordKeepsItsOwnCountersAndTheLastSlotOfTheFirstSurvivesTheSignBit()
    {
        // Slot 15 sits on the sign bit of the first word, and slot 16 opens the second. Both are
        // the places a single word implementation would silently fold back onto slot 0.
        (long counts, long counts2) = RealmStandingPolicy.SetSourceCount(0, 0, 15, 3);
        (counts, counts2) = RealmStandingPolicy.SetSourceCount(counts, counts2, 16, 2);
        (counts, counts2) = RealmStandingPolicy.SetSourceCount(counts, counts2, 17, 1);

        Assert.Equal(3, RealmStandingPolicy.GetSourceCount(counts, counts2, 15));
        Assert.Equal(2, RealmStandingPolicy.GetSourceCount(counts, counts2, 16));
        Assert.Equal(1, RealmStandingPolicy.GetSourceCount(counts, counts2, 17));
        Assert.Equal(0, RealmStandingPolicy.GetSourceCount(counts, counts2, 0));
        Assert.Equal(0, RealmStandingPolicy.GetSourceCount(counts, counts2, 1));

        // A slot past the pair of words must not wrap onto one of them.
        (long unchanged, long unchanged2) = RealmStandingPolicy.SetSourceCount(counts, counts2, RealmStandingPolicy.CountedSourceSlots, 9);
        Assert.Equal(counts, unchanged);
        Assert.Equal(counts2, unchanged2);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EStandingSource.GovannonKill, 4)]
    [InlineData(EStandingSource.LegionKill, 4)]
    [InlineData(EStandingSource.GolestandtKill, 3)]
    [InlineData(EStandingSource.GjalpinulvaKill, 3)]
    [InlineData(EStandingSource.CuuldurachKill, 3)]
    [InlineData(EStandingSource.GreenKnightKill, 2)]
    [InlineData(EStandingSource.GlacierGiantKill, 2)]
    [InlineData(EStandingSource.EvernKill, 2)]
    public void ABossPaysItsPointsUnderAThreeADayCap(EStandingSource source, int expectedPoints)
    {
        Assert.Equal(expectedPoints, RealmStandingPolicy.GetSourcePoints(source));
        Assert.Equal(3, RealmStandingPolicy.GetDailyLimit(source));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EStandingSource.SupplyCampCapture)]
    [InlineData(EStandingSource.ScoutCampCapture)]
    public void ACampCaptureIsWorthAPointUnderAFiveADayCap(EStandingSource source)
    {
        Assert.Equal(1, RealmStandingPolicy.GetSourcePoints(source));
        Assert.Equal(5, RealmStandingPolicy.GetDailyLimit(source));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HoldingAKeepIsWorthAPointUnderATenADayCap()
    {
        Assert.Equal(1, RealmStandingPolicy.GetSourcePoints(EStandingSource.KeepDefense));
        Assert.Equal(10, RealmStandingPolicy.GetDailyLimit(EStandingSource.KeepDefense));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TakingAKeepIsWorthTwoPointsUnderATenADayCap()
    {
        Assert.Equal(2, RealmStandingPolicy.GetSourcePoints(EStandingSource.KeepCapture));
        Assert.Equal(10, RealmStandingPolicy.GetDailyLimit(EStandingSource.KeepCapture));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TakingAnEnemyRelicOutpaysWinningOurOwnBack()
    {
        Assert.Equal(5, RealmStandingPolicy.GetSourcePoints(EStandingSource.RelicCapture));
        Assert.Equal(4, RealmStandingPolicy.GetDailyLimit(EStandingSource.RelicCapture));

        Assert.Equal(3, RealmStandingPolicy.GetSourcePoints(EStandingSource.RelicRestored));
        Assert.Equal(2, RealmStandingPolicy.GetDailyLimit(EStandingSource.RelicRestored));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("1e7798d7-0ecb-4543-a852-f2b49479d05b", EStandingSource.GovannonKill)]
    [InlineData("9d58f76f-ac4b-4681-b576-fe674d2cb61c", EStandingSource.LegionKill)]
    [InlineData("a693373e-86f5-4df8-af8c-d86266d5ac89", EStandingSource.GolestandtKill)]
    [InlineData("702fe166-e34a-49da-a811-81d71e223cf3", EStandingSource.GjalpinulvaKill)]
    [InlineData("100030567", EStandingSource.CuuldurachKill)]
    [InlineData("1d8c83b4-507d-43a8-bde3-e34a79e48dff", EStandingSource.GreenKnightKill)]
    [InlineData("453216da-01b9-4121-9aab-36a688e33ecb", EStandingSource.GlacierGiantKill)]
    [InlineData("4f065817-767f-44fd-8aff-216a34ee7012", EStandingSource.EvernKill)]
    [InlineData("not-a-boss", EStandingSource.None)]
    [InlineData("", EStandingSource.None)]
    [InlineData(null, EStandingSource.None)]
    public void OnlyTheListedMobsPayForTheirDeath(string mobId, EStandingSource expected)
    {
        Assert.Equal(expected, RealmStandingKills.GetKillSource(mobId));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryCountedSourceOwnsADistinctSlotThatHoldsItsLimit()
    {
        Dictionary<int, EStandingSource> bySlot = new();

        foreach (EStandingSource source in Enum.GetValues<EStandingSource>())
        {
            int slot = RealmStandingPolicy.GetCountedSourceSlot(source);

            if (slot < 0)
            {
                Assert.Equal(0, RealmStandingPolicy.GetDailyLimit(source));
                continue;
            }

            Assert.InRange(slot, 0, RealmStandingPolicy.CountedSourceSlots - 1);
            Assert.False(bySlot.ContainsKey(slot), $"{source} shares slot {slot} with {(bySlot.TryGetValue(slot, out EStandingSource other) ? other : EStandingSource.None)}.");
            bySlot[slot] = source;

            // A counter that cannot hold its own limit would silently stop paying out early.
            int limit = RealmStandingPolicy.GetDailyLimit(source);
            Assert.True(limit > 0);
            (long counts, long counts2) = RealmStandingPolicy.SetSourceCount(0, 0, slot, limit);
            Assert.Equal(limit, RealmStandingPolicy.GetSourceCount(counts, counts2, slot));
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnUncountedSourceHasNoSlotAndNoLimit()
    {
        // NewContact is deduplicated for the life of the account by the contact table, so it must
        // carry no daily limit of its own: a day spent meeting ten new people pays ten points.
        Assert.Equal(-1, RealmStandingPolicy.GetCountedSourceSlot(EStandingSource.NewContact));
        Assert.Equal(0, RealmStandingPolicy.GetDailyLimit(EStandingSource.NewContact));
        Assert.Equal(0, RealmStandingPolicy.GetSourceCount(long.MaxValue, long.MaxValue, -1));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A day already opened decides the run, whatever the account level fields say.
    [InlineData(Hibernia, Albion, 2, 0, 0, Hibernia)]
    // With no day open the streak, the bank or the overflow names the realm being protected.
    [InlineData(0, Albion, 2, 0, 0, Albion)]
    [InlineData(0, Albion, 0, 4, 0, Albion)]
    [InlineData(0, Albion, 0, 0, 6, Albion)]
    // An account with nothing banked has no run to lose.
    [InlineData(0, Albion, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    public void TheActiveEarnRealmIsTheRunTheAccountWouldLose(
        int realmEarnedToday, int overflowRealm, int earnDayStreak, int pendingPoints, int overflowPoints, int expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.GetActiveEarnRealm(realmEarnedToday, overflowRealm, earnDayStreak, pendingPoints, overflowPoints));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(Albion, Hibernia, true)]
    [InlineData(Albion, Albion, false)]
    [InlineData(Albion, 0, false)]
    public void EarningElsewhereOnlyBreaksAnAccountThatHasARunGoing(int earningRealm, int activeEarnRealm, bool expected)
    {
        Assert.Equal(expected, RealmStandingPolicy.WouldBreakEarnStreak(earningRealm, activeEarnRealm));
    }

    #endregion Sources

    #region Frontier mobility

    [Fact]
    [Trait("Category", "Unit")]
    // Three unrelated things ride on one switch, so the offer has to name all of them and say that
    // a besieged keep is no more open to a holder than to anyone else.
    public void FrontierMobility_OfferNamesEveryWayItMovesYou()
    {
        StandingBonusGrant grant = Choice(6, EStandingBonus.FrontierMobility);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.FrontierMobility));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.FrontierMobility));

        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.DoesNotContain("not active yet", text);
        Assert.Contains("behind the exposed one", text);
        Assert.Contains("portal keep", text);
        Assert.Contains("ceremony", text);
        Assert.Contains("under siege", text);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Each frontier belongs to the realm whose border keep stands in it, which is what tells a
    // holder fighting at home from one deep in somebody else's land.
    [InlineData(239, (int)eRealm.Albion)]
    [InlineData(240, (int)eRealm.Midgard)]
    [InlineData(241, (int)eRealm.Hibernia)]
    [InlineData(1, (int)eRealm.None)]
    [InlineData(249, (int)eRealm.None)]
    public void FrontierMobility_AFrontierBelongsToTheRealmWhoseBorderKeepStandsInIt(int regionId, int expectedRealm)
    {
        Assert.Equal((eRealm)expectedRealm, FrontierMobilityPolicy.GetFrontierRealm((ushort)regionId));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The porter sends a holder back to their own realm's border keep, in their own frontier.
    [InlineData((int)eRealm.Albion, 239)]
    [InlineData((int)eRealm.Midgard, 240)]
    [InlineData((int)eRealm.Hibernia, 241)]
    public void FrontierMobility_EveryRealmHasABorderKeepInItsOwnFrontier(int realm, int expectedRegion)
    {
        GameLocation home = FrontierMobilityPolicy.GetHomeBorderKeep((eRealm)realm);

        Assert.NotNull(home);
        Assert.Equal(expectedRegion, home.RegionID);
        Assert.Equal((eRealm)realm, FrontierMobilityPolicy.GetFrontierRealm(home.RegionID));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Nobody holding it is the common case, and nothing about a death or a porter may change.
    public void FrontierMobility_ChangesNothingWithoutTheBonus()
    {
        Assert.False(FrontierMobilityPolicy.HasBonus(player: null));
        Assert.False(FrontierMobilityPolicy.IsInEnemyFrontier(player: null));
        Assert.Null(FrontierMobilityPolicy.GetEnemyFrontierStrongpoint(player: null));
        Assert.False(FrontierMobilityPolicy.CanPortHomeFrom(player: null, porter: null));
        Assert.Null(FrontierMobilityPolicy.GetHomeBorderKeep(eRealm.None));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Every realm holds a strongpoint in each of the two frontiers that are not its own, and none
    // in its own, which is what a release deep in enemy land falls back to.
    [InlineData((int)eRealm.Albion, 239, false)]
    [InlineData((int)eRealm.Albion, 240, true)]
    [InlineData((int)eRealm.Albion, 241, true)]
    [InlineData((int)eRealm.Midgard, 239, true)]
    [InlineData((int)eRealm.Midgard, 240, false)]
    [InlineData((int)eRealm.Midgard, 241, true)]
    [InlineData((int)eRealm.Hibernia, 239, true)]
    [InlineData((int)eRealm.Hibernia, 240, true)]
    [InlineData((int)eRealm.Hibernia, 241, false)]
    public void FrontierMobility_EveryRealmHoldsAStrongpointInBothEnemyFrontiers(int realm, int regionId, bool expected)
    {
        Assert.Equal(expected, FrontierMobilityPolicy.HasStrongpointIn((eRealm)realm, (ushort)regionId));
    }

    #endregion Frontier mobility

    #region Siege master

    [Theory]
    [Trait("Category", "Unit")]
    // 15% at the rank it is granted, 5% a rank on top of that, reaching half again at the top. The
    // growth is what an oath buys; the policy is what holds an unsworn holder at the base figure.
    [InlineData(1, 1.15)]
    [InlineData(2, 1.20)]
    [InlineData(5, 1.35)]
    [InlineData(8, 1.50)]
    public void SiegeMaster_GrowsFivePercentARankToHalfAgainAtTheTop(int currentRank, double expected)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: currentRank,
            choiceByRank: ChoiceAt(1, EStandingBonus.SiegeMaster));

        Assert.Equal(expected, table.Values[(int)EStandingBonus.SiegeMaster], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Without an oath the bonus is whatever rank 1 grants, however far up the ladder the holder is.
    public void SiegeMaster_UnswornIsHeldAtTheRankItWasGranted()
    {
        Assert.Equal(0.15, SiegeMasterPolicy.GetUnswornSpeedBonus(), 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Nobody holding the bonus is the common case by far, and it must cost the delay nothing.
    [InlineData(20)]
    [InlineData(0)]
    [InlineData(-1)]
    public void SiegeMaster_LeavesADelayAloneWithoutTheBonus(int delay)
    {
        Assert.Equal(delay, SiegeMasterPolicy.ApplyToDelay(player: null, delay));
        Assert.Equal(0, SiegeMasterPolicy.GetRepairContribution(player: null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Both halves have to reach the player, so the offer names the repair contribution as well.
    public void SiegeMaster_OfferNamesTheSpeedTheGrowthAndTheContribution()
    {
        StandingBonusGrant grant = Choice(1, EStandingBonus.SiegeMaster);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.SiegeMaster));
        Assert.Equal(1.15, grant.BaseValue, 6);
        Assert.Equal(1.50, grant.MaxValue, 6);

        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.Contains("ram", text);
        Assert.Contains("repair", text);
        Assert.Contains("15%", text);
        Assert.Contains("5% per additional rank", text);
        Assert.Contains("up to 50%", text);
        Assert.Contains("contribution point", text);
        Assert.Contains("oath", text);
    }

    #endregion Siege master

    #region Bannerlord

    [Fact]
    [Trait("Category", "Unit")]
    // The quiet half is the part anyone holding it gets, so the bonus is a switch offered at rank 4.
    public void Bannerlord_IsASwitchOfferedAtRankFour()
    {
        StandingBonusGrant grant = Choice(4, EStandingBonus.Bannerlord);

        Assert.Equal(EStandingBonus.Bannerlord, grant.Bonus);
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.Bannerlord));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.Bannerlord));
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.Bannerlord), RealmStandingCatalog.GetShortLabel(grant));
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Rank 4 is as far as an unsworn holder reaches, so the bonus has to read as held from there up.
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    public void Bannerlord_IsHeldAtEveryRankFromTheOneThatGrantsIt(int currentRank)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: currentRank,
            choiceByRank: ChoiceAt(4, EStandingBonus.Bannerlord));

        Assert.Equal(RealmStandingBonusMgr.NoBonus, table.Values[(int)EStandingBonus.Bannerlord], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Both halves have to reach the player, and the offer has to say which one the oath pays for.
    public void Bannerlord_OfferNamesTheDelayTheSpeedAndTheOath()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(4, EStandingBonus.Bannerlord));

        Assert.Contains("10 seconds", text);
        Assert.Contains("50%", text);
        Assert.Contains("sworn", text);
        Assert.Contains("scout post", text);
        Assert.Contains("supply camp", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // The numbers the sentence quotes are the ones the game plays by, not a second copy of them.
    public void Bannerlord_DelayIsTenSecondsAndTheSpeedIsHalf()
    {
        Assert.Equal(10000, BannerlordPolicy.AnnouncementDelayMilliseconds);
        Assert.Equal(0.50, BannerlordPolicy.SwornCaptureSpeedBonus, 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Nobody holding the bonus is the common case by far, and it must cost a capture nothing.
    [InlineData(30000)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Bannerlord_LeavesACaptureTimeAloneWithoutTheBonus(int captureTime)
    {
        Assert.Equal(captureTime, BannerlordPolicy.ApplyToCaptureTime(capturer: null, post: null, captureTime));
        Assert.False(BannerlordPolicy.HasSwornHolderPresent(capturer: null, post: null));
        Assert.False(BannerlordPolicy.HasBonus(player: null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // Without a holder to hold it back, the announcement is made there and then.
    public void Bannerlord_AnnouncesAtOnceWithoutAHolder()
    {
        int announced = 0;

        BannerlordPolicy.Announce(capturer: null, objective: null, () => announced++);

        Assert.Equal(1, announced);
    }

    #endregion Bannerlord

    #region RvR objective

    [Fact]
    [Trait("Category", "Unit")]
    public void RvrObjective_IsASwitchOfferedAtRankEight()
    {
        StandingBonusGrant grant = Choice(8, EStandingBonus.RvrObjective);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.RvrObjective));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.RvrObjective));
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.RvrObjective), RealmStandingCatalog.GetShortLabel(grant));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RvrObjective_OfferNamesTheDurationTheRewardAndTheVote()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(8, EStandingBonus.RvrObjective));

        Assert.Contains("12 hours", text);
        Assert.Contains("2,500 realm points", text);
        Assert.Contains("1,000 bounty points", text);
        Assert.Contains("100 gold", text);
        Assert.Contains("vote", text);
        Assert.Contains("once per objective", text);
        Assert.DoesNotContain("not active yet", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PveObjective_IsASwitchOfferedAtRankEightBesideTheRvrOne()
    {
        StandingBonusGrant grant = Choice(8, EStandingBonus.PveObjective);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.PveObjective));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.PveObjective));

        // Both are choices at the same rank, which is what keeps a player from holding both.
        Assert.True(RealmStandingCatalog.TryGetChoice(8, EStandingBonus.RvrObjective, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PveObjective_OfferNamesTheClearsTheKillsAndTheReward()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(8, EStandingBonus.PveObjective));

        Assert.Contains("250 gold", text);
        Assert.Contains("reward item", text);
        Assert.Contains("fifteen minute grace period", text);
        Assert.Contains("Legion", text);
        Assert.Contains("vote", text);
        Assert.DoesNotContain("not active yet", text);
    }

    #endregion RvR objective

    #region Mark enemy

    [Fact]
    [Trait("Category", "Unit")]
    public void MarkEnemy_IsASwitchOfferedAtRankFive()
    {
        StandingBonusGrant grant = Choice(5, EStandingBonus.MarkEnemy);

        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.MarkEnemy));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.MarkEnemy));
        Assert.Equal(RealmStandingCatalog.GetBonusName(EStandingBonus.MarkEnemy), RealmStandingCatalog.GetShortLabel(grant));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MarkEnemy_OfferNamesTheCommandTheRewardAndTheRules()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(5, EStandingBonus.MarkEnemy));

        Assert.Contains("/mark", text);
        Assert.Contains($"{MarkEnemyPolicy.RealmPointReward} realm points", text);
        Assert.Contains("larger", text);
        Assert.Contains("combat", text);
        Assert.DoesNotContain("not active yet", text);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Only a strictly larger group is worth marking, which leaves a solo enemy unmarkable.
    [InlineData(1, 2, true)]
    [InlineData(4, 8, true)]
    [InlineData(8, 8, false)]
    [InlineData(6, 5, false)]
    [InlineData(1, 1, false)]
    [InlineData(0, 1, false)]
    public void MarkEnemy_RequiresALargerGroup(int markerSize, int targetSize, bool expected)
    {
        Assert.Equal(expected, MarkEnemyPolicy.IsLargerGroup(markerGroupSize: markerSize, targetGroupSize: targetSize));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0L, 1000L, false)]
    [InlineData(10_000L, 69_999L, true)]
    [InlineData(10_000L, 70_000L, false)]
    public void MarkEnemy_CooldownRunsFromTheLastMark(long lastMarkedAt, long now, bool expected)
    {
        Assert.Equal(expected, MarkEnemyPolicy.IsOnCooldown(lastMarkedAt: lastMarkedAt, now: now, cooldownSeconds: 60));
    }

    [Fact]
    [Trait("Category", "Unit")]
    // A death that paid nobody leaves the mark, the marking realm earning pays it, and only
    // another realm earning spends it for nothing.
    public void MarkEnemy_SettlesAgainstTheRealmsThatEarned()
    {
        int albion = MarkEnemyPolicy.GetRealmBit(eRealm.Albion);
        int hibernia = MarkEnemyPolicy.GetRealmBit(eRealm.Hibernia);

        Assert.Equal(MarkEnemyPolicy.ESettlement.Keep, MarkEnemyPolicy.Settle(earningRealms: 0, markingRealm: eRealm.Albion));
        Assert.Equal(MarkEnemyPolicy.ESettlement.Pay, MarkEnemyPolicy.Settle(earningRealms: albion, markingRealm: eRealm.Albion));
        Assert.Equal(MarkEnemyPolicy.ESettlement.Pay, MarkEnemyPolicy.Settle(earningRealms: albion | hibernia, markingRealm: eRealm.Albion));
        Assert.Equal(MarkEnemyPolicy.ESettlement.Lose, MarkEnemyPolicy.Settle(earningRealms: hibernia, markingRealm: eRealm.Albion));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eRealm.Albion, "An Albion enemy group of 8 has been sighted by Telchar in Downy Fellwood Camp")]
    [InlineData(eRealm.Midgard, "A Midgard enemy group of 8 has been sighted by Telchar in Downy Fellwood Camp")]
    [InlineData(eRealm.Hibernia, "A Hibernia enemy group of 8 has been sighted by Telchar in Downy Fellwood Camp")]
    public void MarkEnemy_SightingReadsNaturallyForEveryRealm(eRealm enemyRealm, string expected)
    {
        Assert.Equal(expected, MarkEnemyPolicy.BuildSightingMessage(enemyRealm: enemyRealm, groupSize: 8, markerName: "Telchar", polygonName: "Downy Fellwood Camp"));
    }

    #endregion Mark enemy

    #region Drop chance

    [Theory]
    [Trait("Category", "Unit")]
    // A flat quarter more from the rank it is taken at, with no growth into the ranks above it.
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void DropChance_IsAFlatQuarterMoreAtEveryRank(int currentRank)
    {
        StandingBonusTable table = RealmStandingBonusMgr.BuildBonusTable(
            rank: currentRank,
            choiceByRank: ChoiceAt(5, EStandingBonus.DropChance));

        Assert.Equal(1.25, table.Values[(int)EStandingBonus.DropChance], 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // One bonus now covers gear and collectables alike, and it is a magnitude rather than a switch.
    public void DropChance_IsASingleMagnitudeOfferedAtRankFive()
    {
        Assert.False(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.DropChance));
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.DropChance));

        StandingBonusGrant grant = Choice(5, EStandingBonus.DropChance);

        Assert.False(grant.IsAmount);
        Assert.False(grant.IsTiered);
        Assert.False(grant.IsScaling);
        Assert.Equal("+25%", RealmStandingCatalog.FormatValue(grant, grant.BaseValue));

        string text = RealmStandingCatalog.DescribeGrant(grant);

        Assert.Contains("gear", text);
        Assert.Contains("seals", text);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A share of the chance the drop already had, so a rare and a common drop gain alike.
    [InlineData(5.0, 1.05, 5.25)]
    [InlineData(5.0, 1.20, 6.0)]
    [InlineData(15.0, 1.20, 18.0)]
    // The cap is absolute: a chance below it may be carried up to 40 but no further.
    [InlineData(35.0, 1.20, 40.0)]
    [InlineData(39.0, 1.05, 40.0)]
    // A drop already at or above the cap is left exactly as it was, never pulled down to it.
    [InlineData(40.0, 1.20, 40.0)]
    [InlineData(80.0, 1.20, 80.0)]
    [InlineData(100.0, 1.20, 100.0)]
    // Nothing to scale, or nobody holding the bonus.
    [InlineData(0.0, 1.20, 0.0)]
    [InlineData(5.0, 1.0, 5.0)]
    public void DropChance_ScalesTheChanceAndStopsAtTheCap(double baseChance, double multiplier, double expected)
    {
        Assert.Equal(expected, DropChancePolicy.ApplyToChance(baseChance, multiplier), 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The set generator has no per item chance, so a trophy's real chance is the set gate times its
    // share of the drop slots, and the bonus roll is worth the share of that the multiplier adds.
    // A sixty item set at a 20% gate taking two items: 0.2 * 2/60 * 0.20.
    [InlineData(20.0, 2, 60, 1.20, 0.0013333333)]
    // The same bonus on a small set is worth proportionally more, because the trophy was likelier.
    [InlineData(30.0, 1, 5, 1.20, 0.012)]
    // Half the multiplier is half the roll.
    [InlineData(30.0, 1, 5, 1.10, 0.006)]
    // More slots than items means the trophy was certain once the gate passed.
    [InlineData(50.0, 4, 3, 1.20, 0.1)]
    public void DropChance_SetBonusRollIsTheShareTheMultiplierAdds(
        double gateChance, int dropCount, int eligibleItems, double multiplier, double expected)
    {
        Assert.Equal(expected, DropChancePolicy.GetSetBonusRollChance(gateChance, dropCount, eligibleItems, multiplier), 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.0, 2, 60, 1.20)]
    [InlineData(20.0, 0, 60, 1.20)]
    [InlineData(20.0, 2, 0, 1.20)]
    [InlineData(20.0, 2, 60, 1.0)]
    public void DropChance_SetBonusRollIsNothingWithoutABonusOrASet(
        double gateChance, int dropCount, int eligibleItems, double multiplier)
    {
        Assert.Equal(0.0, DropChancePolicy.GetSetBonusRollChance(gateChance, dropCount, eligibleItems, multiplier), 6);
    }

    #endregion Drop chance

    #region Auto trinket

    [Fact]
    [Trait("Category", "Unit")]
    // /autotrinket is gated on it, so it has to be a held-or-not switch the rank 4 choice can grant.
    public void AutoTrinket_IsAnImplementedSwitchOfferedAtRankFour()
    {
        Assert.True(RealmStandingCatalog.IsImplemented(EStandingBonus.AutoTrinket));
        Assert.True(RealmStandingCatalog.IsSwitchBonus(EStandingBonus.AutoTrinket));

        Assert.True(RealmStandingCatalog.TryGetChoice(4, EStandingBonus.AutoTrinket, out StandingBonusGrant grant));
        Assert.False(grant.IsAmount);
        Assert.False(grant.IsTiered);
        Assert.False(grant.IsScaling);
        Assert.Equal(1.0, grant.BaseValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AutoTrinket_SaysWhatItUnlocks()
    {
        string text = RealmStandingCatalog.DescribeGrant(Choice(4, EStandingBonus.AutoTrinket));

        Assert.Contains("/autotrinket", text);
        Assert.DoesNotContain("not active yet", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    // /autotrinket reads the table on every salvage, so taking the choice has to light it up and
    // leaving it untaken has to leave it dark.
    public void AutoTrinket_IsHeldOnlyWhenTheRankFourChoiceWasTaken()
    {
        StandingBonusTable taken = RealmStandingBonusMgr.BuildBonusTable(
            rank: 4, choiceByRank: ChoiceAt(4, EStandingBonus.AutoTrinket));

        StandingBonusTable notTaken = RealmStandingBonusMgr.BuildBonusTable(
            rank: 8, choiceByRank: ChoiceAt(4, EStandingBonus.BossCheck));

        Assert.Equal(1.0, taken.Values[(int)EStandingBonus.AutoTrinket]);
        Assert.Equal(0.0, notTaken.Values[(int)EStandingBonus.AutoTrinket]);
    }

    #endregion Auto trinket
}
