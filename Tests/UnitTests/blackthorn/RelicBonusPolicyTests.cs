using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RelicBonusPolicyTests
{
    private static RealmRelicState State(int enemyStrength = 0, int enemyMagic = 0, int homeLost = 0) =>
        new(enemyStrengthRelics: enemyStrength, enemyMagicRelics: enemyMagic, homeRelicsLost: homeLost);

    private static StandingBonusGrant Choice(int rank, EStandingBonus bonus)
    {
        Assert.True(RealmStandingCatalog.TryGetChoice(rank, bonus, out StandingBonusGrant grant), $"{bonus} is not offered at rank {rank}.");
        return grant;
    }

    #region Standing factor

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 2, 0.8)]
    [InlineData(0, 1, 0.9)]
    [InlineData(0, 0, 1.0)]
    [InlineData(1, 0, 1.2)]
    [InlineData(2, 0, 1.4)]
    [InlineData(3, 0, 1.6)]
    [InlineData(4, 0, 1.8)]
    [InlineData(1, 1, 1.1)]
    [InlineData(2, 1, 1.3)]
    public void TheStandingFactorAddsATwentiethPerEnemyRelicAndLosesATenthPerHomeRelic(int enemyRelics, int homeLost, double expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.GetStandingFactor(enemyRelics: enemyRelics, homeRelicsLost: homeLost), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HoldingBothHomeRelicsAndNothingElseIsTheNormalState()
    {
        RealmRelicState state = State();

        Assert.True(state.IsNormal);
        Assert.Equal(1.0, state.StandingFactor, 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Strength), 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetStructureDamageMultiplier(state), 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetGuardMultiplier(state), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheMostARealmCanHoldIsFourEnemyRelics()
    {
        Assert.Equal(1.8, RelicBonusPolicy.MaxStandingFactor, 9);
    }

    #endregion

    #region Scaling shapes

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1.15, 1.2, 1.18)]
    [InlineData(1.50, 1.8, 1.90)]
    [InlineData(1.10, 0.8, 1.08)]
    [InlineData(1.25, 0.9, 1.225)]
    [InlineData(1.00, 1.8, 1.00)]
    public void AMultiplierMovesByItsDistanceFromNoChange(double value, double factor, double expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.ScaleMultiplier(value: value, factor: factor), 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.50, 1.2, 0.40)]
    [InlineData(0.50, 1.8, 0.10)]
    [InlineData(0.50, 0.8, 0.60)]
    [InlineData(0.50, 2.5, 0.00)]
    public void AReductionGrowsWithTheFactorAndNeverPassesZero(double value, double factor, double expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.ScaleMultiplier(value: value, factor: factor), 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(3.0, 1.2, 3.6)]
    [InlineData(2.0, 0.8, 1.6)]
    [InlineData(25.0, 1.8, 45.0)]
    public void AnAmountScalesLiterally(double value, double factor, double expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.ScaleAmount(value: value, factor: factor), 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.8, 0.300)]
    [InlineData(0.9, 0.275)]
    [InlineData(1.0, 0.250)]
    [InlineData(1.2, 0.200)]
    [InlineData(1.4, 0.150)]
    [InlineData(1.6, 0.100)]
    [InlineData(1.8, 0.050)]
    public void ACostShrinksWithEnemyRelicsAndGrowsWithLostHomeRelics(double factor, double expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.ScaleCost(cost: 0.25, factor: factor), 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(25, 0.9, 22)]
    [InlineData(25, 1.2, 30)]
    [InlineData(2500, 0.8, 2000)]
    [InlineData(0, 1.8, 0)]
    public void ARewardScalesAndRoundsDown(long amount, double factor, long expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.ScaleReward(amount: amount, factor: factor));
    }

    #endregion

    #region Daily cap and carry cap

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 0, 2, 8)]
    [InlineData(0, 0, 1, 9)]
    [InlineData(0, 0, 0, 10)]
    [InlineData(1, 0, 0, 11)]
    [InlineData(1, 1, 0, 12)]
    [InlineData(2, 1, 0, 13)]
    [InlineData(2, 2, 0, 14)]
    [InlineData(0, 1, 1, 10)]
    public void TheDailyCapMovesOnePointPerRelic(int enemyStrength, int enemyMagic, int homeLost, int expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.GetDailyCap(baseCap: 10, state: State(enemyStrength, enemyMagic, homeLost)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheDailyCapNeverFallsBelowOne()
    {
        Assert.Equal(1, RelicBonusPolicy.GetDailyCap(baseCap: 1, state: State(homeLost: 2)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ARealmsCapChangesNothingElseInTheRolloverSettings()
    {
        StandingRolloverSettings settings = StandingRolloverSettings.Default.WithDailyCap(13);

        Assert.Equal(13, settings.DailyCap);
        Assert.Equal(StandingRolloverSettings.Default.QualifyDays, settings.QualifyDays);
        Assert.Equal(StandingRolloverSettings.Default.MaxRank, settings.MaxRank);
        Assert.Equal(StandingRolloverSettings.Default.UnswornMaxRank, settings.UnswornMaxRank);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.8, 9)]
    [InlineData(0.9, 9)]
    [InlineData(1.0, 10)]
    [InlineData(1.2, 11)]
    [InlineData(1.4, 12)]
    [InlineData(1.6, 13)]
    [InlineData(1.8, 14)]
    public void OnlyTheResourceCapAboveTheBaseIsScaledAndItRoundsDown(double factor, int expected)
    {
        Assert.Equal(expected, RelicBonusPolicy.GetResourceCarryCap(baseCap: KeepReforgeService.FrontierResourceCarryCap, standingCap: 10, factor: factor));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheResourceStackCoversTheLargestCapRelicsCanReach()
    {
        int largest = RelicBonusPolicy.GetResourceCarryCap(
            baseCap: KeepReforgeService.FrontierResourceCarryCap,
            standingCap: (int) Choice(3, EStandingBonus.ResourceCarryCap).BaseValue,
            factor: RelicBonusPolicy.MaxStandingFactor);

        Assert.Equal(KeepReforgeService.MaxFrontierResourceCarryCap, largest);
    }

    #endregion

    #region Flat bonuses

    [Fact]
    [Trait("Category", "Unit")]
    public void MonsterDamageFollowsTheTypeOfTheEnemyRelic()
    {
        RealmRelicState state = State(enemyStrength: 2, enemyMagic: 1);

        Assert.Equal(1.2, RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Strength), 9);
        Assert.Equal(1.1, RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Magic), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void StructureDamageAndGuardsCountEveryEnemyRelic()
    {
        RealmRelicState state = State(enemyStrength: 2, enemyMagic: 1);

        Assert.Equal(1.3, RelicBonusPolicy.GetStructureDamageMultiplier(state), 9);
        Assert.Equal(1.3, RelicBonusPolicy.GetGuardMultiplier(state), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ALostHomeRelicTakesNothingOffTheFlatBonuses()
    {
        RealmRelicState state = State(homeLost: 2);

        Assert.Equal(1.0, RelicBonusPolicy.GetMonsterDamageMultiplier(state, eRelicType.Strength), 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetStructureDamageMultiplier(state), 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetGuardMultiplier(state), 9);
        Assert.Equal(1.0, RelicBonusPolicy.GetCampResourceRateMultiplier(state, percentPerEnemyRelic: 25), 9);
        Assert.Equal(5, RelicBonusPolicy.GetRepairPercent(basePercent: 5, state: state, percentPerEnemyRelic: 5));
        Assert.Equal(0.8, state.StandingFactor, 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 60000)]
    [InlineData(1, 48000)]
    [InlineData(2, 40000)]
    [InlineData(3, 34286)]
    [InlineData(4, 30000)]
    public void ACampGeneratesAQuarterFasterPerEnemyRelicWithoutCompounding(int enemyRelics, int expectedIntervalMs)
    {
        RealmRelicState state = State(enemyStrength: Math.Min(2, enemyRelics), enemyMagic: Math.Max(0, enemyRelics - 2));

        Assert.Equal(expectedIntervalMs, RelicBonusPolicy.GetCampResourceIntervalMs(baseIntervalMs: 60000, state: state, percentPerEnemyRelic: 25));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ANegativeCampRateSettingNeverSlowsACampDown()
    {
        Assert.Equal(60000, RelicBonusPolicy.GetCampResourceIntervalMs(baseIntervalMs: 60000, state: State(enemyStrength: 2), percentPerEnemyRelic: -50));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0, 5)]
    [InlineData(1, 10)]
    [InlineData(2, 15)]
    [InlineData(4, 25)]
    public void AResourceRepairRestoresFiveMorePercentPerEnemyRelic(int enemyRelics, int expectedPercent)
    {
        RealmRelicState state = State(enemyStrength: Math.Min(2, enemyRelics), enemyMagic: Math.Max(0, enemyRelics - 2));

        Assert.Equal(expectedPercent, RelicBonusPolicy.GetRepairPercent(basePercent: 5, state: state, percentPerEnemyRelic: 5));
    }

    #endregion

    #region Standing bonuses

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EStandingBonus.SiegeMaster)]
    [InlineData(EStandingBonus.CraftingSpeed)]
    [InlineData(EStandingBonus.GroupExperienceGain)]
    [InlineData(EStandingBonus.TinderboxDuration)]
    [InlineData(EStandingBonus.FirstKillBonus)]
    [InlineData(EStandingBonus.RvRFirstKill)]
    [InlineData(EStandingBonus.MasterpieceChance)]
    [InlineData(EStandingBonus.ReforgeDuration)]
    [InlineData(EStandingBonus.HomeTurf)]
    [InlineData(EStandingBonus.DropChance)]
    public void EveryMagnitudeBonusIsScaledByRelics(EStandingBonus bonus)
    {
        Assert.True(RealmStandingCatalog.IsRelicScaled(bonus));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(EStandingBonus.NeverWasteADrop)]
    [InlineData(EStandingBonus.UnlockSpecSwap)]
    [InlineData(EStandingBonus.UnlockStatRespec)]
    [InlineData(EStandingBonus.StandingChannel)]
    [InlineData(EStandingBonus.StandingMerchant)]
    [InlineData(EStandingBonus.AccountVault)]
    [InlineData(EStandingBonus.BossCheck)]
    [InlineData(EStandingBonus.SummonNpc)]
    [InlineData(EStandingBonus.SkinGlowExtraction)]
    [InlineData(EStandingBonus.ExtractionCrafter)]
    [InlineData(EStandingBonus.AutoTrinket)]
    [InlineData(EStandingBonus.DoubleDailies)]
    [InlineData(EStandingBonus.Bannerlord)]
    [InlineData(EStandingBonus.HorseRouteSpeed)]
    [InlineData(EStandingBonus.FrontierMobility)]
    public void TheUnaffectedBonusesAreNeverTouchedByRelics(EStandingBonus bonus)
    {
        Assert.False(RealmStandingCatalog.IsRelicScaled(bonus));
        Assert.False(RealmStandingCatalog.IsRelicAffected(bonus));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheResourceCapIsScaledWhereItIsReadRatherThanAsAnAmount()
    {
        Assert.False(RealmStandingCatalog.IsRelicScaled(EStandingBonus.ResourceCarryCap));
        Assert.True(RealmStandingCatalog.IsRelicAffected(EStandingBonus.ResourceCarryCap));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AGrantValueScalesByItsShape()
    {
        Assert.Equal(1.18, RealmStandingCatalog.GetRelicScaledValue(Choice(1, EStandingBonus.CraftingSpeed), value: 1.15, relicFactor: 1.2), 9);
        Assert.Equal(3.6, RealmStandingCatalog.GetRelicScaledValue(Choice(6, EStandingBonus.MasterpieceChance), value: 3.0, relicFactor: 1.2), 9);
        Assert.Equal(0.4, RealmStandingCatalog.GetRelicScaledValue(Choice(6, EStandingBonus.ReforgeDuration), value: 0.5, relicFactor: 1.2), 9);
        Assert.Equal(10.0, RealmStandingCatalog.GetRelicScaledValue(Choice(3, EStandingBonus.ResourceCarryCap), value: 10.0, relicFactor: 1.2), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AHeldBonusIsDescribedAsTheRelicsMakeIt()
    {
        string text = RealmStandingCatalog.DescribeGrantAtRank(Choice(6, EStandingBonus.MasterpieceChance), grantRank: 6, currentRank: 6, relicFactor: 1.2);

        Assert.Contains("3.6 percentage points", text);
        Assert.Contains("20% stronger", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AWeakenedBonusSaysSo()
    {
        string text = RealmStandingCatalog.DescribeGrantAtRank(Choice(6, EStandingBonus.MasterpieceChance), grantRank: 6, currentRank: 6, relicFactor: 0.9);

        Assert.Contains("2.7 percentage points", text);
        Assert.Contains("10% weaker", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheNormalStateAddsNoRelicLine()
    {
        string text = RealmStandingCatalog.DescribeGrantAtRank(Choice(6, EStandingBonus.MasterpieceChance), grantRank: 6, currentRank: 6, relicFactor: 1.0);

        Assert.DoesNotContain("relics", text);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheGrowthClauseFollowsTheLadderNotTheRelics()
    {
        StandingBonusGrant grant = Choice(1, EStandingBonus.CraftingSpeed);

        Assert.Contains("grows", RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 1, currentRank: 5, relicFactor: 1.8));
        Assert.DoesNotContain("grows", RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 1, currentRank: 8, relicFactor: 0.8));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnUnaffectedSwitchIsDescribedTheSameWhateverTheRelics()
    {
        StandingBonusGrant grant = Choice(4, EStandingBonus.AutoTrinket);

        Assert.Equal(
            RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 4, currentRank: 4, relicFactor: 1.0),
            RealmStandingCatalog.DescribeGrantAtRank(grant, grantRank: 4, currentRank: 4, relicFactor: 1.8));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.8, 1.8)]
    [InlineData(1.0, 2.0)]
    [InlineData(1.2, 2.2)]
    [InlineData(1.8, 2.8)]
    public void TheRestedPoolGrowsByWhatTheBonusAdds(double factor, double expected)
    {
        Assert.Equal(expected, RestedExperienceUtil.GetRestedIncreaseMultiplier(relicFactor: factor), 9);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0.8, 800)]
    [InlineData(1.0, 1000)]
    [InlineData(1.2, 1200)]
    [InlineData(1.8, 1800)]
    public void TheSwornCraftBuyDistanceScales(double factor, int expected)
    {
        Assert.Equal(expected, RealmStandingCatalog.GetCraftBuyDistanceBonus(isSworn: true, relicFactor: factor));
        Assert.Equal(0, RealmStandingCatalog.GetCraftBuyDistanceBonus(isSworn: false, relicFactor: factor));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheFirstKillRealmPointBonusScales()
    {
        Assert.Equal(1.30, RvRFirstKillPolicy.GetFirstKillRealmPointMultiplier(relicFactor: 1.2), 9);
        Assert.Equal(1.20, RvRFirstKillPolicy.GetFirstKillRealmPointMultiplier(relicFactor: 0.8), 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheMarkEnemyRewardScalesAndRoundsDown()
    {
        Assert.Equal(22, MarkEnemyPolicy.GetRealmPointReward(relicFactor: 0.9));
        Assert.Equal(45, MarkEnemyPolicy.GetRealmPointReward(relicFactor: 1.8));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheUnswornSiegeMasterFigureScales()
    {
        Assert.Equal(0.18, SiegeMasterPolicy.GetUnswornSpeedBonus(relicFactor: 1.2), 6);
    }

    #endregion

    #region Realm point sharing

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(1.4, 250, 150)]
    [InlineData(1.8, 250, 50)]
    [InlineData(0.8, 250, 300)]
    public void RelicsMoveThePriceOfSharingButNeverTheTargetsShare(double factor, long expectedShared, long expectedCost)
    {
        RealmPointSharingPolicy.GetSplit(1000, relicFactor: factor, out long shared, out long cost);

        Assert.Equal(expectedShared, shared);
        Assert.Equal(expectedCost, cost);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void WhatRelicsSaveOnSharingTheEarnerKeeps()
    {
        Assert.Equal(0.55, RealmPointSharingPolicy.GetKeptShare(relicFactor: 1.2), 9);
        Assert.Equal(0.45, RealmPointSharingPolicy.GetKeptShare(relicFactor: 0.8), 9);
    }

    #endregion

    #region Objectives

    [Fact]
    [Trait("Category", "Unit")]
    public void RelicsScaleEveryPartOfAnObjectiveRewardButTheItem()
    {
        RealmObjectiveReward normal = RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.PvE,
            valueFraction: 0.5,
            participated: true,
            sponsored: false,
            sworn: false,
            relicFactor: 1.0);

        RealmObjectiveReward boosted = RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.PvE,
            valueFraction: 0.5,
            participated: true,
            sponsored: false,
            sworn: false,
            relicFactor: 1.4);

        Assert.Equal(RelicBonusPolicy.ScaleReward(amount: RealmObjectivePolicy.PvE.Money, factor: 0.5 * 1.4), boosted.Money);
        Assert.Equal(normal.ExperienceBubbles * 1.4, boosted.ExperienceBubbles, 9);
        Assert.Equal(normal.ItemChance, boosted.ItemChance, 9);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ALostHomeRelicNeverCostsAFullValueObjectiveItsItem()
    {
        RealmObjectiveReward reward = RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.PvE,
            valueFraction: 1.0,
            participated: true,
            sponsored: false,
            sworn: false,
            relicFactor: 0.8);

        Assert.Equal(1.0, reward.ItemChance, 9);
        Assert.Equal(RelicBonusPolicy.ScaleReward(amount: RealmObjectivePolicy.PvE.Money, factor: 0.8), reward.Money);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AFullRvrObjectiveAtTwoEnemyRelicsPaysTheTable()
    {
        RealmObjectiveReward reward = RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.RvR,
            valueFraction: 1.0,
            participated: true,
            sponsored: false,
            sworn: false,
            relicFactor: 1.4);

        Assert.Equal(3500, reward.RealmPoints);
        Assert.Equal(1400, reward.BountyPoints);
        Assert.Equal(2.1, reward.ExperienceBubbles, 9);
    }

    #endregion
}
