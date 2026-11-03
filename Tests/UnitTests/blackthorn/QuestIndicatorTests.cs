using System;
using System.Linq;
using Blackthorn.GS;
using DOL.GS;
using DOL.GS.Quests;
using QuestIndicatorBenchmark;

namespace Blackthorn.UnitTests;

public sealed class QuestIndicatorTests
{
    [Fact]
    public void LastGoalCheckMatchesStableSortForRandomUnsortedAndDuplicateGoals()
    {
        var random = new Random(9173);
        var npc = QuestIndicatorFixture.Npc("finisher");
        for (int trial = 0; trial < 2_000; trial++)
        {
            var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
            int count = random.Next(0, 20);
            for (int i = 0; i < count; i++)
                QuestIndicatorFixture.Goal(quest, random.Next(0, 10), random.Next(-3, 4));
            // A detached goal verifies lookup by ID, not object identity; sometimes absent entirely.
            quest.CurrentGoal = new DQRQuestGoal(null, null, "detached", DQRQuestGoal.GoalType.Kill, 0, 1, null, null)
                { ID = random.Next(0, 12) };
            quest.Eligible = trial % 2 == 0;
            var sorted = quest.Goals.OrderBy(g => g.GoalIndex).ToList();
            int index = sorted.FindIndex(g => g.ID == quest.CurrentGoal.ID);
            bool shouldCall = index >= 0 && index == sorted.Count - 1;

            bool result = QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(npc);

            Assert.Equal(shouldCall && quest.Eligible, result);
            Assert.Equal(shouldCall ? 1 : 0, quest.Calls);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void EqualIndexesUseLastListEntry(int currentId, bool expected)
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        QuestIndicatorFixture.Goal(quest, 3, int.MinValue);
        var first = QuestIndicatorFixture.Goal(quest, 1, int.MaxValue);
        var last = QuestIndicatorFixture.Goal(quest, 2, int.MaxValue);
        quest.CurrentGoal = currentId == 1 ? first : currentId == 2 ? last : quest.Goals[0];
        quest.Eligible = true;
        Assert.Equal(expected, QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("npc")));
        Assert.Equal(expected ? 1 : 0, quest.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DuplicateCurrentIdNeverPassesLastGoalCheck(int earlierIndex)
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        QuestIndicatorFixture.Goal(quest, 7, earlierIndex);
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 7, 1);
        quest.Eligible = true;
        Assert.False(QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("npc")));
        Assert.Equal(0, quest.Calls);
    }

    [Fact]
    public void CompletedFinisherPrecedesLastGoalAndVirtualEligibility()
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0, completed: true);
        QuestIndicatorFixture.Goal(quest, 2, 1, completed: true);
        quest.FinisherInternalIDs.Add("finisher");
        Assert.True(QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("finisher")));
        Assert.Equal(0, quest.Calls);
    }

    [Fact]
    public void CompletedQuestWithDifferentFinisherStillCallsVirtualEligibility()
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0, completed: true);
        quest.FinisherInternalIDs.Add("another-npc");
        quest.Eligible = true;
        Assert.True(QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("npc")));
        Assert.Equal(1, quest.Calls);
    }

    [Fact]
    public void AreaAndMissingCurrentGoalsAreSkippedEvenIfCompleted()
    {
        var missing = QuestIndicatorFixture.Quest<TrackingQuest>();
        missing.FinisherInternalIDs.Add("finisher");
        var area = QuestIndicatorFixture.Quest<AreaQuest>();
        area.CurrentGoal = QuestIndicatorFixture.Goal(area, 1, 0, completed: true);
        area.FinisherInternalIDs.Add("finisher");
        Assert.False(QuestIndicatorFixture.Player(missing, area).HasQuestToFinishAt(QuestIndicatorFixture.Npc("finisher")));
        Assert.Equal(0, missing.Calls);
    }

    [Fact]
    public void VirtualEligibilityRetainsQuestOrderAndShortCircuit()
    {
        var first = QuestIndicatorFixture.Quest<TrackingQuest>();
        var second = QuestIndicatorFixture.Quest<TrackingQuest>();
        var third = QuestIndicatorFixture.Quest<TrackingQuest>();
        foreach (var quest in new[] { first, second, third })
            quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0);
        second.Eligible = true;
        var npc = QuestIndicatorFixture.Npc("npc");
        var player = QuestIndicatorFixture.Player(new OrdinaryQuest(), first, second, third);
        first.OnCall = () => second.Eligible = true;
        second.Eligible = false;
        Assert.True(player.HasQuestToFinishAt(npc));
        Assert.Equal(1, first.Calls);
        Assert.Equal(1, second.Calls);
        Assert.Equal(0, third.Calls);
        Assert.Same(player, second.LastPlayer);
        Assert.Same(npc, second.LastNpc);
    }

    [Fact]
    public void InteractFinishKeepsExistingCompletionShortcutBeforeLaterIncompleteGoals()
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0,
            type: DQRQuestGoal.GoalType.InteractFinish);
        QuestIndicatorFixture.Goal(quest, 2, 1);
        quest.FinisherInternalIDs.Add("finisher");
        Assert.True(QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("finisher")));
        Assert.Equal(0, quest.Calls);
    }

    [Fact]
    public void RealTriggerEligibilityWorksForUnsortedGoals()
    {
        var quest = QuestIndicatorFixture.Quest<PlayerRewardQuestProgress>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 5);
        QuestIndicatorFixture.Goal(quest, 2, 0);
        QuestIndicatorFixture.EnableBaseEligibility(quest.CurrentGoal, quest);
        Assert.True(QuestIndicatorFixture.Player(quest).HasQuestToFinishAt(QuestIndicatorFixture.Npc("npc")));
    }

    [Fact]
    public void GoalChangesAreObservedOnNextCall()
    {
        var quest = QuestIndicatorFixture.Quest<TrackingQuest>();
        quest.CurrentGoal = QuestIndicatorFixture.Goal(quest, 1, 0);
        quest.Eligible = true;
        var player = QuestIndicatorFixture.Player(quest);
        var npc = QuestIndicatorFixture.Npc("npc");
        Assert.True(player.HasQuestToFinishAt(npc));
        var later = QuestIndicatorFixture.Goal(quest, 2, 1);
        Assert.False(player.HasQuestToFinishAt(npc));
        later.GoalIndex = -1;
        Assert.True(player.HasQuestToFinishAt(npc));
    }

    private sealed class OrdinaryQuest : AbstractQuest
    {
        public override bool CheckQuestQualification(GameObject obj, GamePlayer player) => false;
        public override void Notify(DOL.Events.DOLEvent e, object sender, EventArgs args) { }
    }

    private sealed class TrackingQuest : PlayerRewardQuestProgress
    {
        public bool Eligible;
        public int Calls;
        public GameNPC? LastNpc;
        public GamePlayer? LastPlayer;
        public Action? OnCall;

        public override bool CanFinishQuestAtNPC(GameNPC npc, GamePlayer player)
        {
            Calls++;
            LastNpc = npc;
            LastPlayer = player;
            OnCall?.Invoke();
            return Eligible;
        }
    }
}
