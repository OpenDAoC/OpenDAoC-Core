using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class NamedKillGoalTests
{
    private const ushort AlbionFrontierRegion = 239;
    private const ushort HiberniaFrontierRegion = 241;

    [Fact]
    [Trait("Category", "Unit")]
    public void KillNamedGoalType_HasTheExpectedStoredValue()
    {
        Assert.Equal(8, (byte)DQRQuestGoal.GoalType.KillNamed);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void UnnamedMob_NeverQualifies()
    {
        Assert.False(Qualifies(isNamed: false, level: 60, regionId: AlbionFrontierRegion, inFrontier: true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NamedMob_QualifiesWhenNoConstraintsAreSet()
    {
        Assert.True(NamedKillGoalRule.Qualifies(
            isNamed: true,
            targetLevel: 10,
            targetRegionId: 1,
            targetInFrontier: false,
            minLevel: 0,
            requireFrontier: false,
            requiredRegionId: 0));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(44, false)]
    [InlineData(45, true)]
    [InlineData(60, true)]
    public void MinLevel_ExcludesLowerLevelNamedMobs(int level, bool expected)
    {
        Assert.Equal(expected, Qualifies(isNamed: true, level: level, regionId: AlbionFrontierRegion, inFrontier: true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Frontier_ExcludesNamedMobsKilledOutsideTheFrontier()
    {
        Assert.False(Qualifies(isNamed: true, level: 60, regionId: AlbionFrontierRegion, inFrontier: false));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Region_ExcludesNamedMobsKilledInAnotherFrontier()
    {
        Assert.False(Qualifies(isNamed: true, level: 60, regionId: HiberniaFrontierRegion, inFrontier: true));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Region_IsIgnoredWhenTheStepDoesNotPinOne()
    {
        Assert.True(NamedKillGoalRule.Qualifies(
            isNamed: true,
            targetLevel: 60,
            targetRegionId: HiberniaFrontierRegion,
            targetInFrontier: true,
            minLevel: 45,
            requireFrontier: true,
            requiredRegionId: 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Goal_ExposesTheRegionStoredOnTheQuestStep()
    {
        var goal = new DQRQuestGoal(
            player: null,
            new DBRewardQuestStep
            {
                ID = 992_001,
                StepType = (byte)DQRQuestGoal.GoalType.KillNamed,
                TargetRegionID = AlbionFrontierRegion,
                RepeatNo = 5,
            },
            quest: null);

        Assert.Equal(DQRQuestGoal.GoalType.KillNamed, goal.Type);
        Assert.Equal(AlbionFrontierRegion, goal.TargetRegionID);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Trigger_TakesLevelAndFrontierFromMetadataAndRegionFromTheStep()
    {
        var trigger = new Trigger(
            new DBTrigger
            {
                ObjectId = "named-kill-trigger",
                OwnerType = "quest_step",
                OwnerID = "992002",
                Type = EPlayerAction.KillMob.GetStringValue(),
                Target = string.Empty,
                Metadata = """{"killNamed":true,"minLevel":45,"isFrontier":true}""",
            },
            new List<DBTriggerResult>());
        trigger.Load();

        Assert.Equal(45, trigger.NamedKillMinLevel);
        Assert.True(trigger.NamedKillRequiresFrontier);
        Assert.False(trigger.RequiresNamedTarget);

        trigger.ApplyQuestStepConstraints(new DQRQuestGoal(
            player: null,
            new DBRewardQuestStep
            {
                ID = 992_002,
                StepType = (byte)DQRQuestGoal.GoalType.KillNamed,
                TargetRegionID = AlbionFrontierRegion,
            },
            quest: null));

        Assert.True(trigger.RequiresNamedTarget);
        Assert.Equal(AlbionFrontierRegion, trigger.NamedKillRegionID);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Trigger_OnAPlainKillStep_KeepsNoNamedConstraint()
    {
        var trigger = new Trigger(
            new DBTrigger
            {
                ObjectId = "plain-kill-trigger",
                OwnerType = "quest_step",
                OwnerID = "992003",
                Type = EPlayerAction.KillMob.GetStringValue(),
                Target = "spectral hound",
            },
            new List<DBTriggerResult>());
        trigger.Load();

        trigger.ApplyQuestStepConstraints(new DQRQuestGoal(
            player: null,
            new DBRewardQuestStep
            {
                ID = 992_003,
                StepType = (byte)DQRQuestGoal.GoalType.Kill,
                TargetRegionID = AlbionFrontierRegion,
            },
            quest: null));

        Assert.False(trigger.RequiresNamedTarget);
        Assert.Equal(0, trigger.NamedKillMinLevel);
        Assert.False(trigger.NamedKillRequiresFrontier);
    }

    private static bool Qualifies(bool isNamed, int level, ushort regionId, bool inFrontier)
    {
        return NamedKillGoalRule.Qualifies(
            isNamed: isNamed,
            targetLevel: level,
            targetRegionId: regionId,
            targetInFrontier: inFrontier,
            minLevel: 45,
            requireFrontier: true,
            requiredRegionId: AlbionFrontierRegion);
    }
}
