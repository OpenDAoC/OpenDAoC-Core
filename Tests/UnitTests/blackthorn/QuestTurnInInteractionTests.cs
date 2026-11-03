using Blackthorn.GS;
using DOL.GS;
using DOL.GS.Quests;
using QuestIndicatorBenchmark;

namespace Blackthorn.UnitTests;

public sealed class QuestTurnInInteractionTests
{
    [Fact]
    public void CompletedTaskmasterAssignment_DoesNotReplaceDailyRewardWindow()
    {
        var npc = QuestIndicatorFixture.Npc("daily-giver");
        var daily = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
        daily.CurrentGoal = QuestIndicatorFixture.Goal(daily, 1, 0, completed: true);
        daily.FinisherInternalIDs.Add(npc.InternalID);
        var task = QuestIndicatorFixture.Quest<TaskmasterQuest>();
        task.CurrentGoal = QuestIndicatorFixture.Goal(task, 1, 0, completed: true);
        var player = QuestIndicatorFixture.Player(daily, task);

        // This aggregate check used to allow both quests to open a window at this NPC.
        Assert.True(npc.CanFinishOneQuest(player));
        Assert.True(task.GoalsCompleted());
        Assert.True(daily.CanShowRewardWindowAt(npc, player));
        Assert.False(task.CanShowRewardWindowAt(npc, player));
    }

    [Fact]
    public void CompletedQuests_OnlyShowRewardsAtTheirOwnFinisher()
    {
        var first = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
        first.CurrentGoal = QuestIndicatorFixture.Goal(first, 1, 0, completed: true);
        first.FinisherInternalIDs.Add("first-giver");
        var second = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
        second.CurrentGoal = QuestIndicatorFixture.Goal(second, 2, 0, completed: true);
        second.FinisherInternalIDs.Add("second-giver");
        var player = QuestIndicatorFixture.Player(first, second);

        Assert.True(first.CanShowRewardWindowAt(QuestIndicatorFixture.Npc("first-giver"), player));
        Assert.False(second.CanShowRewardWindowAt(QuestIndicatorFixture.Npc("first-giver"), player));
        Assert.True(second.CanShowRewardWindowAt(QuestIndicatorFixture.Npc("second-giver"), player));
        Assert.False(first.CanShowRewardWindowAt(QuestIndicatorFixture.Npc("second-giver"), player));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void ScriptedFinisher_RequiresCompletedGoalsAndQuestEligibility(bool completed, bool eligible, bool expected)
    {
        var quest = QuestIndicatorFixture.Quest<ScriptedQuest>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0, completed: completed);
        quest.Eligible = eligible;
        var player = QuestIndicatorFixture.Player(quest);

        Assert.Equal(expected, quest.CanShowRewardWindowAt(QuestIndicatorFixture.Npc("scripted-giver"), player));
    }

    private sealed class ScriptedQuest : PlayerRewardQuestProgress
    {
        public bool Eligible;

        private ScriptedQuest() : base(null!, null!, null!) { }

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player) => Eligible;
    }
}
