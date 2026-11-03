using DOL.Database;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class AlternativeGoalTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void GoalGroupZero_IsSatisfiedOnlyByItsOwnProgress()
    {
        var keep = BuildGoal(id: 1, target: 1, goalGroup: 0, current: 0);
        var kills = BuildGoal(id: 2, target: 10, goalGroup: 0, current: 10);
        var goals = new List<DQRQuestGoal> { keep, kills };

        Assert.False(AlternativeGoalRule.IsSatisfied(goals, keep));
        Assert.True(AlternativeGoalRule.IsSatisfied(goals, kills));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AlternativeGroup_IsSatisfiedForEveryMemberWhenOneMemberCompletes()
    {
        var keep = BuildGoal(id: 1, target: 1, goalGroup: 1, current: 0);
        var kills = BuildGoal(id: 2, target: 10, goalGroup: 1, current: 10);
        var goals = new List<DQRQuestGoal> { keep, kills };

        Assert.True(AlternativeGoalRule.IsSatisfied(goals, keep));
        Assert.True(AlternativeGoalRule.IsSatisfied(goals, kills));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void AlternativeGroup_IsNotSatisfiedWhileEveryMemberIsStillInProgress()
    {
        var keep = BuildGoal(id: 1, target: 1, goalGroup: 1, current: 0);
        var kills = BuildGoal(id: 2, target: 10, goalGroup: 1, current: 9);
        var goals = new List<DQRQuestGoal> { keep, kills };

        Assert.False(AlternativeGoalRule.IsSatisfied(goals, keep));
        Assert.False(AlternativeGoalRule.IsSatisfied(goals, kills));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void DifferentGroups_DoNotSatisfyEachOther()
    {
        var groupOne = BuildGoal(id: 1, target: 1, goalGroup: 1, current: 0);
        var groupTwo = BuildGoal(id: 2, target: 10, goalGroup: 2, current: 10);
        var goals = new List<DQRQuestGoal> { groupOne, groupTwo };

        Assert.False(AlternativeGoalRule.IsSatisfied(goals, groupOne));
        Assert.True(AlternativeGoalRule.IsSatisfied(goals, groupTwo));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RequiredGoalOutsideTheGroup_IsUnaffectedByASatisfiedGroup()
    {
        var keep = BuildGoal(id: 1, target: 1, goalGroup: 1, current: 1);
        var kills = BuildGoal(id: 2, target: 10, goalGroup: 1, current: 0);
        var deliver = BuildGoal(id: 3, target: 1, goalGroup: 0, current: 0);
        var goals = new List<DQRQuestGoal> { keep, kills, deliver };

        Assert.True(AlternativeGoalRule.IsSatisfied(goals, keep));
        Assert.True(AlternativeGoalRule.IsSatisfied(goals, kills));
        Assert.False(AlternativeGoalRule.IsSatisfied(goals, deliver));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void OvershootingTheTarget_StillSatisfiesTheGroup()
    {
        var keep = BuildGoal(id: 1, target: 1, goalGroup: 1, current: 0);
        var kills = BuildGoal(id: 2, target: 10, goalGroup: 1, current: 12);
        var goals = new List<DQRQuestGoal> { keep, kills };

        Assert.True(AlternativeGoalRule.IsSatisfied(goals, keep));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void NullGoal_IsNeverSatisfied()
    {
        Assert.False(AlternativeGoalRule.IsSatisfied(new List<DQRQuestGoal>(), goal: null));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void GoalGroup_RoundTripsFromTheDatabaseRow()
    {
        var goal = BuildGoal(id: 7, target: 3, goalGroup: 4, current: 0);

        Assert.Equal(4, goal.GoalGroup);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RebuildingAQuest_DoesNotWalkBackToTheUnfinishedAlternative()
    {
        // The login path rebuilds a quest and re-picks the current goal. Selecting on raw progress
        // sends a player who already cleared one half of an either/or pair back to the other half,
        // stranding them: the goal they were actually on stops being current and its trigger, an
        // NPC interact, no longer fires.
        var killGuards = BuildGoal(id: 56868, target: 10, goalGroup: 1, current: 10);
        var killNamed = BuildGoal(id: 56809, target: 8, goalGroup: 1, current: 0);
        var scoutCamps = BuildGoal(id: 56859, target: 2, goalGroup: 0, current: 2);
        var returnToGiver = BuildGoal(id: 56860, target: 1, goalGroup: 0, current: 0);

        killGuards.GoalIndex = 1;
        killNamed.GoalIndex = 1;
        scoutCamps.GoalIndex = 2;
        returnToGiver.GoalIndex = 3;

        var goals = new List<DQRQuestGoal> { killGuards, killNamed, scoutCamps, returnToGiver };

        DQRQuestGoal selected = SelectCurrentGoal(goals);

        Assert.Same(returnToGiver, selected);
        Assert.NotSame(killNamed, selected);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RebuildingAQuest_StillStopsAtAGenuinelyUnfinishedGoal()
    {
        var killGuards = BuildGoal(id: 1, target: 10, goalGroup: 1, current: 10);
        var killNamed = BuildGoal(id: 2, target: 8, goalGroup: 1, current: 0);
        var scoutCamps = BuildGoal(id: 3, target: 2, goalGroup: 0, current: 1);
        var returnToGiver = BuildGoal(id: 4, target: 1, goalGroup: 0, current: 0);

        killGuards.GoalIndex = 1;
        killNamed.GoalIndex = 1;
        scoutCamps.GoalIndex = 2;
        returnToGiver.GoalIndex = 3;

        var goals = new List<DQRQuestGoal> { killGuards, killNamed, scoutCamps, returnToGiver };

        Assert.Same(scoutCamps, SelectCurrentGoal(goals));
    }

    /// <summary>
    /// Mirrors the goal selection the quest constructor performs when rebuilding a player's quest.
    /// </summary>
    private static DQRQuestGoal SelectCurrentGoal(List<DQRQuestGoal> goals)
    {
        return goals
            .OrderBy(g => g.GoalIndex)
            .FirstOrDefault(g => !AlternativeGoalRule.IsSatisfied(goals, g));
    }

    private static DQRQuestGoal BuildGoal(int id, int target, int goalGroup, int current)
    {
        var goal = new DQRQuestGoal(
            player: null,
            new DBRewardQuestStep
            {
                ID = id,
                RepeatNo = (ushort)target,
                GoalGroup = goalGroup,
            },
            quest: null);

        goal.Current = current;
        return goal;
    }
}
