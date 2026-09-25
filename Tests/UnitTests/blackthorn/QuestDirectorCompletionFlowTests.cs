using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorCompletionFlowTests
{
    [Fact]
    public void EpicWithOnlyFixedRewardsWaitsForTheFinishAction()
    {
        const string xml = """
            <quest id="epic-fixed" version="1" name="Fixed Epic" startNpcId="giver" minLevel="5" maxLevel="50">
              <steps>
            <step id="finish"><title>Finish</title><description>Speak with the giver.</description><objectives><interact-npc npcId="giver" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step>
              </steps>
              <rewards experience="100"><item itemId="fixed-reward" count="1" class="45" /></rewards>
            </quest>
            """;

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            xml,
            "/opt/blackthorn-srv/quest-director/epic/prologue/midgard/epic-fixed.quest.xml");
        QuestDirectorRuntimeState runtime = new(definition);

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", "giver"));

        Assert.True(result.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(runtime.GetRewardChoices());
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.True(runtime.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
    }

    [Fact]
    public void CompletedStepProgressUsesTheCompletedStepDescription()
    {
        const string xml = """
            <quest id="progress-flow" version="1" name="Progress Flow" startNpcId="giver" minLevel="5" maxLevel="50">
              <steps>
                <step id="kill"><title>Kill</title><goal>Kill the boar</goal><objectives><kill target="boar" count="1" /></objectives></step>
                <step id="talk"><title>Talk</title><goal>Speak with the giver</goal><objectives><interact-npc npcId="giver" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step>
              </steps>
              <rewards experience="100"><item itemId="fixed-reward" count="1" /></rewards>
            </quest>
            """;

        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("kill", "boar"));

        Assert.True(result.StepCompleted);
        Assert.Equal("kill", result.PreviousStepId);
        Assert.Equal("Kill the boar (1/1)", QuestDirectorJournalService.BuildGoalDescription(runtime, result.PreviousStepId));
        Assert.Equal("Speak with the giver (0/1)", QuestDirectorJournalService.BuildGoalDescription(runtime));
    }
}
