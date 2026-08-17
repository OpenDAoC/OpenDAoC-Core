using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class CaptureGoalTests
{
    private const ushort AlbionFrontierRegion = 239;
    private const ushort HiberniaFrontierRegion = 241;

    [Fact]
    [Trait("Category", "Unit")]
    public void CaptureGoalTypes_HaveTheExpectedStoredValues()
    {
        Assert.Equal(9, (byte)DQRQuestGoal.GoalType.CaptureScoutCamp);
        Assert.Equal(11, (byte)DQRQuestGoal.GoalType.CaptureKeep);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Capture_QualifiesWhenNoConstraintsAreSet()
    {
        Assert.True(CaptureGoalRule.Qualifies(
            capturedRegionId: 1,
            capturedInFrontier: false,
            capturedLevel: 0,
            requiredRegionId: 0,
            requireFrontier: false,
            minLevel: 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Region_ExcludesCapturesInAnotherFrontier()
    {
        Assert.False(CaptureGoalRule.Qualifies(
            capturedRegionId: HiberniaFrontierRegion,
            capturedInFrontier: true,
            capturedLevel: 8,
            requiredRegionId: AlbionFrontierRegion,
            requireFrontier: true,
            minLevel: 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Frontier_ExcludesBattlegroundCaptures()
    {
        Assert.False(CaptureGoalRule.Qualifies(
            capturedRegionId: AlbionFrontierRegion,
            capturedInFrontier: false,
            capturedLevel: 8,
            requiredRegionId: 0,
            requireFrontier: true,
            minLevel: 0));
    }

    [Theory]
    [Trait("Category", "Unit")]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(10, true)]
    public void MinKeepLevel_ExcludesLowerLevelKeeps(int keepLevel, bool expected)
    {
        Assert.Equal(expected, CaptureGoalRule.Qualifies(
            capturedRegionId: AlbionFrontierRegion,
            capturedInFrontier: true,
            capturedLevel: keepLevel,
            requiredRegionId: AlbionFrontierRegion,
            requireFrontier: true,
            minLevel: 4));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void MinKeepLevel_IsNotAppliedWhenTheStepDoesNotPinOne()
    {
        // Scouting posts report level 0, so a camp step must never set minKeepLevel.
        Assert.True(CaptureGoalRule.Qualifies(
            capturedRegionId: AlbionFrontierRegion,
            capturedInFrontier: true,
            capturedLevel: 0,
            requiredRegionId: AlbionFrontierRegion,
            requireFrontier: true,
            minLevel: 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NullCaptureArgs_NeverQualify()
    {
        Assert.False(CaptureGoalRule.Qualifies(
            captureArgs: null,
            requiredRegionId: 0,
            requireFrontier: false,
            minLevel: 0));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ScoutCampTrigger_TakesRegionFromTheStepAndKeepLevelFromMetadata()
    {
        var trigger = BuildCaptureTrigger(
            EPlayerAction.CaptureScoutCamp,
            """{"isFrontier":true}""");

        trigger.ApplyQuestStepConstraints(BuildGoal(DQRQuestGoal.GoalType.CaptureScoutCamp, AlbionFrontierRegion));

        Assert.True(trigger.AppliesCaptureGoalConstraints);
        Assert.True(trigger.NamedKillRequiresFrontier);
        Assert.Equal(AlbionFrontierRegion, trigger.NamedKillRegionID);
        Assert.Equal(0, trigger.CaptureMinKeepLevel);
        Assert.False(trigger.RequiresNamedTarget);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void KeepTrigger_ReadsTheMinKeepLevelMetadata()
    {
        var trigger = BuildCaptureTrigger(
            EPlayerAction.CaptureKeep,
            """{"minKeepLevel":5,"isFrontier":true}""");

        trigger.ApplyQuestStepConstraints(BuildGoal(DQRQuestGoal.GoalType.CaptureKeep, AlbionFrontierRegion));

        Assert.True(trigger.AppliesCaptureGoalConstraints);
        Assert.Equal(5, trigger.CaptureMinKeepLevel);
        Assert.True(trigger.NamedKillRequiresFrontier);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void KillTrigger_DoesNotPickUpCaptureConstraints()
    {
        var trigger = BuildCaptureTrigger(EPlayerAction.KillMob, metadata: null);

        trigger.ApplyQuestStepConstraints(BuildGoal(DQRQuestGoal.GoalType.Kill, AlbionFrontierRegion));

        Assert.False(trigger.AppliesCaptureGoalConstraints);
        Assert.Equal(0, trigger.CaptureMinKeepLevel);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ScoutCampNamePredicate_TakesTheStaticPath()
    {
        // Written as a Target.Name comparison by the loader so it never hits runtime compilation.
        var trigger = BuildCaptureTrigger(
            EPlayerAction.CaptureScoutCamp,
            metadata: null,
            actionPredicate: """args => args.Target.Name == "Bledmeer Outpost" """.Trim());
        trigger.LoadPredicate();

        Assert.True(trigger.UsesStaticActionPredicate);
        Assert.False(trigger.IsDisabled);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void KeepNamePredicate_CompilesAgainstTheCaptureEventArgs()
    {
        // Keeps are not GameObjects, so this predicate goes through runtime compilation. The
        // generated script only resolves if CaptureKeep is registered in TriggerManager.ACTIONxTYPE.
        var trigger = BuildCaptureTrigger(
            EPlayerAction.CaptureKeep,
            metadata: null,
            actionPredicate: "args => args.Keep != null && string.Equals(args.Keep.Name, \"Caer Benowyc\", StringComparison.OrdinalIgnoreCase)");
        trigger.LoadPredicate();

        Assert.False(trigger.IsDisabled);
        Assert.True(trigger.UsesDynamicActionPredicate);

        // A capture with no keep attached must not satisfy a keep-name predicate.
        Assert.False(trigger.ActionPredicate(new KeepCapturedEventArgs(keep: null, previousRealm: eRealm.Albion, capturingRealm: eRealm.Midgard)));
    }

    private static Trigger BuildCaptureTrigger(EPlayerAction action, string metadata, string actionPredicate = null)
    {
        var trigger = new Trigger(
            new DBTrigger
            {
                ObjectId = $"capture-trigger-{action.GetStringValue()}",
                OwnerType = "quest_step",
                OwnerID = "993001",
                Type = action.GetStringValue(),
                Target = string.Empty,
                CustomActionPredicate = actionPredicate,
                Metadata = metadata,
            },
            new List<DBTriggerResult>());
        trigger.Load();
        return trigger;
    }

    private static DQRQuestGoal BuildGoal(DQRQuestGoal.GoalType type, ushort regionId)
    {
        return new DQRQuestGoal(
            player: null,
            new DBRewardQuestStep
            {
                ID = 993_001,
                StepType = (byte)type,
                TargetRegionID = regionId,
            },
            quest: null);
    }
}
