using Blackthorn.GS.Experience;
using DOL.Events;
using DOL.GS;
using System.Collections.Generic;

namespace Blackthorn.UnitTests;

[CollectionDefinition("XP charges", DisableParallelization = true)]
public sealed class XpChargesTestCollection { }

[Collection("XP charges")]
public sealed class XpChargesTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void EarlyRewardAndExamineCallsDoNotInitializeCamps()
    {
        bool wasEnabled = DOL.GS.ServerProperties.Properties.XP_CHARGES_ENABLED;
        try
        {
            DOL.GS.ServerProperties.Properties.XP_CHARGES_ENABLED = true;
            XpChargeService service = new();
            GameNPC npc = new();

            Assert.False(service.TryConsumeCharge(npc));
            Assert.Equal("XP charges: waiting for world initialization.", service.GetExamineDiagnostic(npc));
            Assert.Equal("XP charges: waiting for world initialization.", service.GetExamineDiagnostic(npc));
        }
        finally
        {
            DOL.GS.ServerProperties.Properties.XP_CHARGES_ENABLED = wasEnabled;
        }
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CampClusteringRequiresMinimumSizeAndNearbyMember()
    {
        List<XpCampSpawn> spawns =
        [
            new("a", 1, 0, 0, 0, 30),
            new("b", 1, 500, 0, 0, 31),
            new("c", 1, 900, 0, 0, 32),
            new("isolated", 1, 5000, 0, 0, 30)
        ];

        List<List<int>> camps = XpCampClusterer.BuildCamps(spawns, 1500, 3, 3);

        Assert.Single(camps);
        Assert.Equal(3, camps[0].Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CampClusteringMergesAProximityChain()
    {
        List<XpCampSpawn> spawns =
        [
            new("a", 1, 0, 0, 0, 30),
            new("b", 1, 1000, 0, 0, 30),
            new("c", 1, 2000, 0, 0, 30)
        ];

        List<List<int>> camps = XpCampClusterer.BuildCamps(spawns, 1500, 3, 2);

        Assert.Single(camps);
        Assert.Equal(3, camps[0].Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void BridgeJoinsTwoPreviouslySeparateCamps()
    {
        List<XpCampSpawn> spawns =
        [
            new("a", 1, 0, 0, 0, 30),
            new("b", 1, 2800, 0, 0, 30),
            new("bridge", 1, 1400, 0, 0, 30)
        ];

        List<List<int>> camps = XpCampClusterer.BuildCamps(spawns, 1500, 3, 3);

        Assert.Single(camps);
        Assert.Equal(3, camps[0].Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NearbySpawnsInOtherZonesOrOutsideLevelToleranceStaySeparate()
    {
        List<XpCampSpawn> spawns =
        [
            new("a", 1, 0, 0, 0, 30),
            new("other-zone", 2, 100, 0, 0, 30),
            new("other-level", 1, 200, 0, 0, 35)
        ];

        Assert.Empty(XpCampClusterer.BuildCamps(spawns, 1500, 3, 2));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CampClusteringIsStableAcrossInputOrder()
    {
        List<XpCampSpawn> ordered =
        [
            new("a", 1, 0, 0, 0, 30),
            new("b", 1, 500, 0, 0, 31),
            new("c", 1, 900, 0, 0, 32)
        ];
        List<XpCampSpawn> reversed = [ordered[2], ordered[1], ordered[0]];

        List<List<int>> orderedCamps = XpCampClusterer.BuildCamps(ordered, 1500, 3, 3);
        List<List<int>> reversedCamps = XpCampClusterer.BuildCamps(reversed, 1500, 3, 3);

        Assert.Single(orderedCamps);
        Assert.Single(reversedCamps);
        Assert.Equal(3, orderedCamps[0].Count);
        Assert.Equal(3, reversedCamps[0].Count);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void EmptyCampDoesNotRegenerate()
    {
        XpChargeState state = DepletedState(memberCount: 10);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        Assert.Equal(0, state.Advance(300, aliveMembers: 0, settings));
        Assert.Equal(0, state.Charges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FullyRespawnedCampContinuesRegeneratingToMaximum()
    {
        XpChargeState state = DepletedState(memberCount: 10);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        Assert.Equal(0, state.Advance(15, aliveMembers: 9, settings));
        Assert.Equal(1, state.Advance(15, aliveMembers: 10, settings));
        Assert.Equal(4, state.Advance(120, aliveMembers: 10, settings));
        Assert.Equal(5, state.Charges);
        Assert.Equal(0, state.Advance(300, aliveMembers: 10, settings));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void HealthyCampRegeneratesOneChargeAfterThirtySeconds()
    {
        XpChargeState state = DepletedState(memberCount: 10);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        Assert.Equal(0, state.Advance(29, aliveMembers: 9, settings));
        Assert.Equal(1, state.Advance(1, aliveMembers: 9, settings));
        Assert.Equal(1, state.Charges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExactlyEightyPercentAliveUsesTheSixtySecondBand()
    {
        XpChargeState state = DepletedState(memberCount: 5);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        Assert.Equal(0, state.Advance(59, aliveMembers: 4, settings));
        Assert.Equal(1, state.Advance(1, aliveMembers: 4, settings));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void FractionalRegenerationProgressSurvivesAliveBandChanges()
    {
        XpChargeState state = DepletedState(memberCount: 10);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        state.Advance(15, aliveMembers: 9, settings);
        Assert.Equal(1, state.Advance(30, aliveMembers: 7, settings));
        Assert.Equal(1, state.Charges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RegenerationStopsAtMaximumAndDoesNotBankProgress()
    {
        XpChargeState state = new(memberCount: 10, maximumCharges: 5);
        XpChargeRegenerationSettings settings = new(30, 60, 120, 300);

        state.Advance(300, aliveMembers: 9, settings);
        Assert.True(state.TryConsume());
        Assert.Equal(0, state.Advance(29, aliveMembers: 9, settings));
        Assert.Equal(4, state.Charges);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void YellowChargeIsSharedAcrossRecipients()
    {
        long solo = XpChargeRewardCalculator.Calculate(1000, 1, 1, 2000, 0, 0, 1, null);
        long duoPerPlayer = XpChargeRewardCalculator.Calculate(1000, 2, 1, 2000, 0, 0, 1, null);

        Assert.Equal(1000, solo);
        Assert.Equal(410, duoPerPlayer);
        Assert.Equal(820, duoPerPlayer * 2);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ChargeRewardHonorsContributionCapPenaltyBonusAndRate()
    {
        long reward = XpChargeRewardCalculator.Calculate(
            yellowExperience: 1000,
            recipientCount: 1,
            contributionPercent: 0.5,
            perPlayerCap: 800,
            downlevelPenaltyPercent: 25,
            xpPointsBonusPercent: 20,
            xpRate: 0.8,
            configuredGroupFactors: null);

        Assert.Equal(288, reward);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ExperienceArgumentsTrackChargeSeparatelyFromTheLegacyCampBonus()
    {
        GainedExperienceEventArgs arguments = new(
            source: null,
            expBase: 100,
            expCampBonus: 50,
            expGroupBonus: 0,
            expGuildBonus: 0,
            expBafBonus: 0,
            expOutpostBonus: 0,
            sendMessage: false,
            allowMultiply: false,
            xpSource: eXPSource.NPC,
            expXpChargeBonus: 75);

        Assert.Equal(75, arguments.ExpXpChargeBonus);
        Assert.Equal(225, arguments.ExpTotal);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void TimeXLevelAttributesChargeExperienceToItsOwnSource()
    {
        (long npcExperience, long xpChargeExperience) = XpChargeExperienceSource.Split(
            totalExperience: 1_500,
            appliedXpChargeExperience: 500);

        Assert.Equal("xpCharge", XpChargeExperienceSource.Name);
        Assert.Equal(1_000, npcExperience);
        Assert.Equal(500, xpChargeExperience);
    }

    private static XpChargeState DepletedState(int memberCount)
    {
        XpChargeState state = new(memberCount, maximumCharges: 5);

        for (int i = 0; i < 5; i++)
            Assert.True(state.TryConsume());

        return state;
    }
}
