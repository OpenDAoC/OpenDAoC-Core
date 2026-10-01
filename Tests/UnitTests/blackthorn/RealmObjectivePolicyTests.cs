using System;
using System.Collections.Generic;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class RealmObjectivePolicyTests
{
    private static readonly DateTime Now = new(2026, 9, 25, 12, 0, 0, DateTimeKind.Utc);

    private static RealmObjectiveReward Reward(double valueFraction, bool participated, bool sponsored, bool sworn) =>
        RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.RvR,
            valueFraction: valueFraction,
            participated: participated,
            sponsored: sponsored,
            sworn: sworn,
            relicFactor: 1.0);

    private static RealmObjectiveOption Keep(int keepId) => new(ERealmObjectiveKind.TakeKeep, keepId);

    private static readonly RealmObjectiveOption DarknessFalls = new(ERealmObjectiveKind.TakeDarknessFalls, 0);

    #region Rewards

    [Fact]
    [Trait("Category", "Unit")]
    public void AParticipantInAFullValueObjectiveEarnsTheFullReward()
    {
        RealmObjectiveReward reward = Reward(valueFraction: 1.0, participated: true, sponsored: false, sworn: false);

        Assert.Equal(2500, reward.RealmPoints);
        Assert.Equal(1000, reward.BountyPoints);
        Assert.Equal(Money.GetMoney(0, 0, 100, 0, 0), reward.Money);
        Assert.Equal(1.5, reward.ExperienceBubbles, precision: 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The worked examples from the design: a keep objective is worth half, sworn adds a quarter,
    // and a sponsor who takes part adds a tenth on top, rounded down.
    [InlineData(false, false, 500)]
    [InlineData(true, false, 625)]
    [InlineData(true, true, 687)]
    [InlineData(false, true, 550)]
    public void AKeepObjectivePaysBountyPointsAsTheDesignWorksThrough(bool sworn, bool sponsored, long expectedBountyPoints)
    {
        RealmObjectiveReward reward = Reward(valueFraction: RvrObjectiveCatalog.KeepValue, participated: true, sponsored: sponsored, sworn: sworn);

        Assert.Equal(expectedBountyPoints, reward.BountyPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A sponsor who never took part is paid a quarter of the objective's value, and the oath adds nothing.
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbsentSponsorIsPaidAQuarterOfTheObjectivesValue(bool sworn)
    {
        RealmObjectiveReward reward = Reward(valueFraction: RvrObjectiveCatalog.KeepValue, participated: false, sponsored: true, sworn: sworn);

        Assert.Equal(125, reward.BountyPoints);
        Assert.Equal(312, reward.RealmPoints);
        Assert.Equal(0.1875, reward.ExperienceBubbles, precision: 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnAccountThatNeitherTookPartNorSponsoredEarnsNothing()
    {
        Assert.True(Reward(valueFraction: 1.0, participated: false, sponsored: false, sworn: true).IsEmpty);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(RvrObjectiveCatalog.KeepValue, 1250)]
    [InlineData(RvrObjectiveCatalog.RealmWideValue, 1875)]
    [InlineData(RvrObjectiveCatalog.RelicValue, 2500)]
    public void EachKindOfObjectivePaysItsShareOfTheFullReward(double valueFraction, long expectedRealmPoints)
    {
        Assert.Equal(expectedRealmPoints, Reward(valueFraction: valueFraction, participated: true, sponsored: false, sworn: false).RealmPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // A product that is whole on paper is not floored to one less by binary noise.
    [InlineData(700, 0.1, 70)]
    [InlineData(1000, 0.5 * 1.25 * 1.1, 687)]
    [InlineData(0, 1.0, 0)]
    [InlineData(100, 0.0, 0)]
    public void ScalingRoundsDown(long amount, double multiplier, long expected)
    {
        Assert.Equal(expected, RealmObjectivePolicy.Scale(amount, multiplier));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExperienceIsSizedToWhatABubbleIsWorth()
    {
        Assert.Equal(1500, RealmObjectivePolicy.GetExperience(bubbles: 1.5, oneBubble: 1000));
        Assert.Equal(0, RealmObjectivePolicy.GetExperience(bubbles: 1.5, oneBubble: 0));
    }

    #endregion

    #region PvE rewards

    private static RealmObjectiveReward PveReward(double valueFraction, bool participated, bool sponsored, bool sworn) =>
        RealmObjectivePolicy.CalculateReward(
            settings: RealmObjectivePolicy.PvE,
            valueFraction: valueFraction,
            participated: participated,
            sponsored: sponsored,
            sworn: sworn,
            relicFactor: 1.0);

    [Fact]
    [Trait("Category", "Unit")]
    public void AFullValuePveObjectivePaysGoldExperienceAndACertainItemButNoRealmOrBountyPoints()
    {
        RealmObjectiveReward reward = PveReward(valueFraction: 1.0, participated: true, sponsored: false, sworn: false);

        Assert.Equal(Money.GetMoney(0, 0, 250, 0, 0), reward.Money);
        Assert.Equal(1.5, reward.ExperienceBubbles, precision: 6);
        Assert.Equal(1.0, reward.ItemChance, precision: 6);
        Assert.Equal(0, reward.RealmPoints);
        Assert.Equal(0, reward.BountyPoints);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The item chance is the objective's value, carried by the same multipliers as everything
    // else and never past certain.
    [InlineData(0.5, true, false, false, 0.5)]
    [InlineData(0.5, true, false, true, 0.625)]
    [InlineData(0.5, true, true, true, 0.6875)]
    [InlineData(0.5, false, true, false, 0.125)]
    [InlineData(1.0, true, true, true, 1.0)]
    public void ThePveItemChanceFollowsTheRewardMultipliers(double valueFraction, bool participated, bool sponsored, bool sworn, double expectedChance)
    {
        Assert.Equal(expectedChance, PveReward(valueFraction, participated, sponsored, sworn).ItemChance, precision: 6);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RvrObjectivesPayNoItem()
    {
        Assert.Equal(0.0, Reward(valueFraction: 1.0, participated: true, sponsored: true, sworn: true).ItemChance);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Vendo Caverns has the fewest nameds and Varulvhamn the most, so they set the two ends.
    [InlineData(3, 0.33)]
    [InlineData(17, 0.66)]
    [InlineData(10, 0.495)]
    [InlineData(1, 0.33)]
    [InlineData(20, 0.66)]
    public void ALowLevelDungeonIsWorthMoreTheMoreNamedsItAsksFor(int namedCount, double expectedValue)
    {
        Assert.Equal(expectedValue, RealmObjectivePolicy.GetDungeonValue(namedCount, fewestNameds: 3, mostNameds: 17), precision: 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(0b111L, 3, true)]
    [InlineData(0b101L, 3, false)]
    [InlineData(0L, 1, false)]
    [InlineData(0L, 0, false)]
    public void AMaskIsFullOnlyWhenEveryTargetIsMarked(long mask, int targetCount, bool expected)
    {
        Assert.Equal(expected, RealmObjectivePolicy.IsFullMask(mask, targetCount));
    }

    #endregion

    #region RvR realm lockout

    private static bool Lockout(double albionHoursAgo, double midgardHoursAgo, double hiberniaHoursAgo, eRealm objectiveRealm, out eRealm lockingRealm, out TimeSpan remaining)
    {
        DateTime Stamp(double hoursAgo) => hoursAgo < 0 ? DateTime.MinValue : Now.AddHours(-hoursAgo);

        return RvrObjectiveRealmLockout.TryGetLockout(
            lastAlbion: Stamp(albionHoursAgo),
            lastMidgard: Stamp(midgardHoursAgo),
            lastHibernia: Stamp(hiberniaHoursAgo),
            objectiveRealm: objectiveRealm,
            now: Now,
            lockingRealm: out lockingRealm,
            remaining: out remaining);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RealmPointsForAnotherRealmTenHoursAgoLockOutTheObjectiveForTwoMore()
    {
        Assert.True(Lockout(albionHoursAgo: 0.5, midgardHoursAgo: 10, hiberniaHoursAgo: -1, objectiveRealm: eRealm.Albion, out eRealm lockingRealm, out TimeSpan remaining));

        Assert.Equal(eRealm.Midgard, lockingRealm);
        Assert.Equal(TimeSpan.FromHours(2), remaining);
    }

    [Theory]
    [Trait("Category", "Unit")]
    // Fighting for the objective's own realm never locks it out, and twelve hours clears the rest.
    [InlineData(0.1, -1, -1)]
    [InlineData(-1, 12, -1)]
    [InlineData(-1, 30, 13)]
    [InlineData(-1, -1, -1)]
    public void NothingLocksOutAnAccountThatHasNotFoughtElsewhereInTwelveHours(double albion, double midgard, double hibernia)
    {
        Assert.False(Lockout(albion, midgard, hibernia, eRealm.Albion, out _, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheRealmWhoseWindowEndsLastIsTheOneReported()
    {
        Assert.True(Lockout(albionHoursAgo: -1, midgardHoursAgo: 11, hiberniaHoursAgo: 3, objectiveRealm: eRealm.Albion, out eRealm lockingRealm, out TimeSpan remaining));

        Assert.Equal(eRealm.Hibernia, lockingRealm);
        Assert.Equal(TimeSpan.FromHours(9), remaining);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(2 * 60 + 59 + 50.0 / 60, "3h 0m")]
    [InlineData(3 * 60 + 12.5, "3h 13m")]
    [InlineData(0.2, "1m")]
    [InlineData(45, "45m")]
    public void TheTimeLeftReadsInHoursAndMinutes(double minutes, string expected)
    {
        Assert.Equal(expected, RvrObjectiveRealmLockout.DescribeRemaining(TimeSpan.FromMinutes(minutes)));
    }

    #endregion

    #region PvE reward items

    private static readonly RealmObjectiveItemPool Patterns = PveRewardPatterns.Pool;

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eRealm.Albion, "common_crossbow_acceleration_pattern", "common_composite_bow_acceleration_pattern")]
    [InlineData(eRealm.Midgard, "common_composite_bow_acceleration_pattern", "common_recurved_bow_acceleration_pattern")]
    [InlineData(eRealm.Hibernia, "common_recurved_bow_acceleration_pattern", "common_crossbow_acceleration_pattern")]
    public void ARealmsPoolHoldsTheSharedPatternsAndItsOwnButNoOtherRealms(eRealm realm, string own, string foreign)
    {
        IReadOnlyList<string> common = Patterns.GetPool(realm, rare: false);

        Assert.Contains("common_healing_amplification_pattern", common);
        Assert.Contains("common_shield_acceleration_pattern", common);
        Assert.Contains(own, common);
        Assert.DoesNotContain(foreign, common);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryPoolIsOnlyAmplificationAccelerationAndDecelerationPatternsOfItsRarity()
    {
        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            foreach (bool rare in new[] { false, true })
            {
                IReadOnlyList<string> pool = Patterns.GetPool(realm, rare);

                Assert.NotEmpty(pool);
                Assert.Equal(pool.Count, new HashSet<string>(pool).Count);

                foreach (string id in pool)
                {
                    Assert.StartsWith(rare ? "rare_" : "common_", id);
                    Assert.EndsWith("_pattern", id);
                    Assert.DoesNotContain("_skin_", id);
                    Assert.True(id.Contains("amplification") || id.Contains("acceleration") || id.Contains("deceleration"), id);
                }
            }
        }
    }

    [Theory]
    [Trait("Category", "Unit")]
    // 25% rare, 35% for an account sworn to the realm.
    [InlineData(0.20, false, true)]
    [InlineData(0.30, false, false)]
    [InlineData(0.30, true, true)]
    [InlineData(0.34, true, true)]
    [InlineData(0.36, true, false)]
    public void TheRareChanceIsAQuarterOrMoreWhenSworn(double rarityRoll, bool sworn, bool expectRare)
    {
        string item = Patterns.Pick(realm: eRealm.Albion, sworn: sworn, rarityRoll: rarityRoll, pickRoll: 0.5);

        Assert.StartsWith(expectRare ? "rare_" : "common_", item);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryItemInAPoolCanBePicked()
    {
        IReadOnlyList<string> pool = Patterns.GetPool(eRealm.Midgard, rare: true);

        Assert.Equal(pool[0], Patterns.Pick(eRealm.Midgard, sworn: false, rarityRoll: 0.0, pickRoll: 0.0));
        Assert.Equal(pool[^1], Patterns.Pick(eRealm.Midgard, sworn: false, rarityRoll: 0.0, pickRoll: 0.999999));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnItemTheDatabaseLacksIsLeftOutAndReportedOnce()
    {
        RealmObjectiveItemPool pool = new(
            sharedCommon: new[] { "common_a_pattern", "common_missing_pattern" },
            sharedRare: new[] { "rare_missing_pattern" },
            realmCommon: new Dictionary<eRealm, string[]>(),
            realmRare: new Dictionary<eRealm, string[]>());

        List<string> reported = new();
        RealmObjectiveItemPool resolved = pool.Resolve(exists: id => !id.Contains("missing"), onMissing: reported.Add);

        Assert.Equal(new[] { "common_a_pattern" }, resolved.GetPool(eRealm.Hibernia, rare: false));
        Assert.Equal(new[] { "common_missing_pattern", "rare_missing_pattern" }, reported);

        // A rare roll with no rare left falls back to the common pool rather than paying nothing.
        Assert.Equal("common_a_pattern", resolved.Pick(eRealm.Hibernia, sworn: true, rarityRoll: 0.0, pickRoll: 0.0));
    }

    #endregion

    #region PvE catalog

    private static PveObjective Pve(ERealmObjectiveKind kind, int targetId)
    {
        Assert.True(PveObjectiveCatalog.Instance.TryGetDefinition(new RealmObjectiveOption(kind, targetId), out IRealmObjectiveDefinition definition));
        return Assert.IsType<PveObjective>(definition);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EveryPveObjectiveHasAUsableRosterAndAKeyThatRoundTrips()
    {
        HashSet<string> keys = new();

        foreach (IRealmObjectiveDefinition definition in PveObjectiveCatalog.Instance.Definitions)
        {
            Assert.True(keys.Add(definition.Option.Key), $"{definition.Option.Key} is listed twice.");
            Assert.True(RealmObjectiveOption.TryParse(definition.Option.Key, out RealmObjectiveOption parsed));
            Assert.Equal(definition.Option, parsed);
            Assert.InRange(definition.TargetNames.Count, 1, 63);
            Assert.Equal(definition.TargetNames.Count, new HashSet<string>(definition.TargetNames, StringComparer.OrdinalIgnoreCase).Count);
            Assert.True(definition.IsPossible(eRealm.Albion));
        }
    }

    [Theory]
    [Trait("Category", "Unit")]
    // The roster sizes counted from NamedNPCs.csv.
    [InlineData(221, 221, 9, 17, eRealm.Hibernia)]
    [InlineData(223, 223, 5, 20, eRealm.Hibernia)]
    [InlineData(222, 222, 8, 23, eRealm.Hibernia)]
    [InlineData(224, 224, 11, 36, eRealm.Hibernia)]
    [InlineData(220, 220, 11, 39, eRealm.Hibernia)]
    [InlineData(21, 21, 5, 11, eRealm.Albion)]
    [InlineData(22, 22, 6, 19, eRealm.Albion)]
    [InlineData(24, 24, 8, 28, eRealm.Albion)]
    [InlineData(23, 23, 9, 29, eRealm.Albion)]
    [InlineData(19, 20, 11, 40, eRealm.Albion)]
    [InlineData(129, 129, 8, 15, eRealm.Midgard)]
    [InlineData(128, 128, 8, 19, eRealm.Midgard)]
    [InlineData(126, 126, 3, 24, eRealm.Midgard)]
    [InlineData(127, 127, 17, 37, eRealm.Midgard)]
    [InlineData(125, 125, 9, 40, eRealm.Midgard)]
    public void ALowLevelDungeonClearIsItsOwnRealmsAndHoldsItsLevel(int zoneId, int regionId, int namedCount, int level, eRealm realm)
    {
        PveObjective dungeon = Pve(ERealmObjectiveKind.ClearDungeon, zoneId);

        Assert.Equal(namedCount, dungeon.Targets.Length);
        Assert.Equal(level, dungeon.DownlevelLevel);
        Assert.Equal(regionId, dungeon.DungeonRegionId);
        Assert.Equal(ERealmObjectiveSettlement.AtExpiry, dungeon.Settlement);
        Assert.True(dungeon.IsAvailableTo(realm));

        foreach (eRealm other in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            if (other != realm)
                Assert.False(dungeon.IsAvailableTo(other));
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheFewestAndMostNamedDungeonsSetTheEndsOfTheValueScale()
    {
        Assert.Equal(0.33, Pve(ERealmObjectiveKind.ClearDungeon, 126).ValueFraction, precision: 6);
        Assert.Equal(0.66, Pve(ERealmObjectiveKind.ClearDungeon, 127).ValueFraction, precision: 6);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(7, eRealm.Albion, 6)]
    [InlineData(108, eRealm.Midgard, 7)]
    [InlineData(208, eRealm.Hibernia, 10)]
    public void AnEpicZoneClearIsItsOwnRealmsAndHoldsNobody(int zoneId, eRealm realm, int bossCount)
    {
        PveObjective epic = Pve(ERealmObjectiveKind.ClearEpicZone, zoneId);

        Assert.Equal(bossCount, epic.Targets.Length);
        Assert.Equal(0.50, epic.ValueFraction, precision: 6);
        Assert.Equal(0, epic.DownlevelLevel);
        Assert.True(epic.IsAvailableTo(realm));
        Assert.Equal(1, CountRealmsOffered(epic));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(246, 6)]
    [InlineData(277, 12)]
    [InlineData(276, 8)]
    public void ABossDungeonClearIsOfferedToEveryRealm(int zoneId, int namedCount)
    {
        PveObjective dungeon = Pve(ERealmObjectiveKind.ClearBossDungeon, zoneId);

        Assert.Equal(namedCount, dungeon.Targets.Length);
        Assert.Equal(0.50, dungeon.ValueFraction, precision: 6);
        Assert.Equal(3, CountRealmsOffered(dungeon));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(ERealmObjectiveKind.KillSummoners, 0, 4, 0.75)]
    [InlineData(ERealmObjectiveKind.KillHighLords, 0, 4, 0.75)]
    [InlineData(ERealmObjectiveKind.KillBeliathan, 0, 1, 0.50)]
    [InlineData(ERealmObjectiveKind.KillPrinces, 0, 4, 0.75)]
    [InlineData(ERealmObjectiveKind.KillLegion, 0, 1, 1.00)]
    public void ARealmKillIsWonTogetherAndOfferedToEveryRealm(ERealmObjectiveKind kind, int targetId, int targetCount, double value)
    {
        PveObjective kill = Pve(kind, targetId);

        Assert.Equal(targetCount, kill.Targets.Length);
        Assert.Equal(value, kill.ValueFraction, precision: 6);
        Assert.Equal(ERealmObjectiveSettlement.OnWin, kill.Settlement);
        Assert.Equal(3, CountRealmsOffered(kill));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TheSummonersIncludeGovannon()
    {
        Assert.Contains("Grand Summoner Govannon", Pve(ERealmObjectiveKind.KillSummoners, 0).TargetNames);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(eRealm.Albion, "Golestandt")]
    [InlineData(eRealm.Midgard, "Gjalpinulva")]
    [InlineData(eRealm.Hibernia, "Cuuldurach the Glimmer King")]
    public void EachRealmIsOfferedOnlyItsOwnDragon(eRealm realm, string dragon)
    {
        PveObjective kill = Pve(ERealmObjectiveKind.KillDragon, (int) realm);

        Assert.Equal(dragon, Assert.Single(kill.TargetNames));
        Assert.True(kill.IsAvailableTo(realm));
        Assert.Equal(1, CountRealmsOffered(kill));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AClearQualifiesOnTheWholeRosterAndARealmKillOnAnyShare()
    {
        PveObjective clear = Pve(ERealmObjectiveKind.ClearBossDungeon, 246);
        PveObjective kill = Pve(ERealmObjectiveKind.KillPrinces, 0);

        DOL.Database.DBRealmObjectiveParticipant partial = new() { ContributorCharacterId = "c", ProgressMask = 0b11111 };
        DOL.Database.DBRealmObjectiveParticipant whole = new() { ContributorCharacterId = "c", ProgressMask = 0b111111 };
        DOL.Database.DBRealmObjectiveParticipant sponsorOnly = new() { SponsorCharacterId = "s" };

        Assert.False(clear.IsQualified(partial));
        Assert.True(clear.IsQualified(whole));
        Assert.True(kill.IsQualified(partial));
        Assert.False(kill.IsQualified(sponsorOnly));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ATargetNameLeadsBackToEveryObjectiveThatCountsIt()
    {
        List<(PveObjective objective, int index)> entries = PveObjectiveCatalog.Instance.GetTargets("legion");

        Assert.NotNull(entries);
        Assert.Equal("Legion", entries[0].objective.TargetNames[entries[0].index]);
        Assert.Null(PveObjectiveCatalog.Instance.GetTargets("A rat nobody asked for"));
    }

    private static int CountRealmsOffered(IRealmObjectiveDefinition definition)
    {
        int count = 0;

        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
        {
            if (definition.IsAvailableTo(realm))
                count++;
        }

        return count;
    }

    #endregion

    #region Promotion

    [Fact]
    [Trait("Category", "Unit")]
    public void TheMostVotedPossibleObjectiveIsPromoted()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(2))
        });

        Assert.Equal(DarknessFalls, RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnObjectiveNoLongerPossibleIsPassedOverForTheNext()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(2))
        });

        Assert.Equal(Keep(50), RealmObjectivePolicy.PickPromotion(tallies, isPossible: option => option != DarknessFalls));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NothingIsPromotedWhenNothingVotedIsPossible()
    {
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[] { (Keep(50), Now) });

        Assert.Null(RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => false));
        Assert.Null(RealmObjectivePolicy.PickPromotion(new List<RealmObjectiveVoteTally>(), isPossible: static _ => true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ATieGoesToTheObjectiveThatReachedItsCountFirst()
    {
        // The keep's second vote lands at +5, Darkness Falls' second at +3, so Darkness Falls got
        // to two votes first even though the keep was voted for earliest.
        List<RealmObjectiveVoteTally> tallies = RealmObjectivePolicy.Tally(new[]
        {
            (Keep(50), Now),
            (DarknessFalls, Now.AddMinutes(1)),
            (DarknessFalls, Now.AddMinutes(3)),
            (Keep(50), Now.AddMinutes(5))
        });

        Assert.Equal(DarknessFalls, RealmObjectivePolicy.PickPromotion(tallies, isPossible: static _ => true));
    }

    #endregion

    #region Options

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData("TakeKeep:50", ERealmObjectiveKind.TakeKeep, 50)]
    [InlineData("takedarknessfalls", ERealmObjectiveKind.TakeDarknessFalls, 0)]
    [InlineData(" CaptureEnemyRelic ", ERealmObjectiveKind.CaptureEnemyRelic, 0)]
    public void AnOptionKeyParses(string key, ERealmObjectiveKind kind, int targetId)
    {
        Assert.True(RealmObjectiveOption.TryParse(key, out RealmObjectiveOption option));
        Assert.Equal(new RealmObjectiveOption(kind, targetId), option);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("None")]
    [InlineData("TakeKeep:abc")]
    [InlineData("NotAnObjective")]
    [InlineData("99")]
    public void AnInvalidOptionKeyIsRejected(string key)
    {
        Assert.False(RealmObjectiveOption.TryParse(key, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AnOptionKeyRoundTrips()
    {
        foreach (RealmObjectiveOption option in new[] { Keep(101), DarknessFalls })
        {
            Assert.True(RealmObjectiveOption.TryParse(option.Key, out RealmObjectiveOption parsed));
            Assert.Equal(option, parsed);
        }
    }

    #endregion
}
