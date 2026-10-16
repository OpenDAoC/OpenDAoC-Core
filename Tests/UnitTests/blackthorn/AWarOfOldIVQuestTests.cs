using System;
using System.IO;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class AWarOfOldIVQuestTests
{
    private const string Morlin = "327cdd73-38a3-41f4-a2ba-15216ad235a1";

    [Fact]
    public void QuestUsesOnlyTheFiveRequiredStepsAndSimpleInteractions()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(FindQuestPath());
        Assert.Equal(5, definition.Steps.Count);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events), @event => @event.Type == NpcDirectorEventType.Whisper);

        QuestDirectorStep opening = definition.Steps[0];

        Assert.Equal("answer-morlins-discovery", opening.Id);
        Assert.Equal("Speak with Morlin Caan in Jordheim.", opening.Goal);
        Assert.Single(opening.Objectives);
        Assert.Equal("interact-npc", opening.Objectives[0].Type);
        Assert.Equal(Morlin, opening.Objectives[0].Target);
        Assert.DoesNotContain(opening.Objectives, objective => objective.Type == "whisper-npc");

        QuestDirectorNpcBehavior behavior = Assert.Single(opening.NpcBehaviors);
        Assert.Equal(Morlin, behavior.NpcId);
        NpcDirectorEventDefinition interaction = Assert.Single(behavior.Events);
        Assert.Equal(NpcDirectorEventType.Interact, interaction.Type);
        string dialogue = Assert.Single(interaction.Actions).Text;
        Assert.True(dialogue.Length >= 400, $"Opening dialogue is only {dialogue.Length} characters.");
        Assert.Contains("Masrim", dialogue, StringComparison.Ordinal);
        Assert.Contains("Fort Atla", dialogue, StringComparison.Ordinal);
        Assert.Contains("Pellinistra", dialogue, StringComparison.Ordinal);
        Assert.DoesNotContain('[', dialogue);
        Assert.DoesNotContain(']', dialogue);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Morlin, Phrase: "discovered something")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Morlin)).StepCompleted);
        Assert.Equal("ask-about-pellinistra", runtime.CurrentStepId);

        QuestDirectorStep masrimStep = definition.Steps[1];
        Assert.Equal("Speak with Masrim in Fort Atla.", masrimStep.Goal);
        Assert.Single(masrimStep.Objectives);
        Assert.Equal("interact-npc", masrimStep.Objectives[0].Type);
        Assert.Equal("epic-midgard-masrim", masrimStep.Objectives[0].Target);
        Assert.DoesNotContain(masrimStep.Objectives, objective => objective.Type == "whisper-npc");

        QuestDirectorNpcBehavior masrimBehavior = Assert.Single(masrimStep.NpcBehaviors);
        NpcDirectorEventDefinition masrimInteraction = Assert.Single(masrimBehavior.Events);
        Assert.Equal(NpcDirectorEventType.Interact, masrimInteraction.Type);
        string masrimDialogue = Assert.Single(masrimInteraction.Actions).Text;
        Assert.True(masrimDialogue.Length >= 400, $"Masrim dialogue is only {masrimDialogue.Length} characters.");
        Assert.Contains("Pellinistra", masrimDialogue, StringComparison.Ordinal);
        Assert.Contains("Skona Ravine", masrimDialogue, StringComparison.Ordinal);
        Assert.DoesNotContain('[', masrimDialogue);
        Assert.DoesNotContain(']', masrimDialogue);

        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-midgard-masrim", Phrase: "Pellinistra")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "epic-midgard-masrim")).StepCompleted);
        Assert.Equal("defeat-pellinistra", runtime.CurrentStepId);

        QuestDirectorProgressResult defeated = runtime.ApplyObjectiveSignal(new("kill", "61bfae72-2956-4732-9c9f-b50aedcdc9cf"));
        Assert.True(defeated.StepCompleted);
        Assert.Contains(defeated.Actions, action => action.Type == "give-item" && action.Value == "midgard_rogue_epic_30_pellinistras_wand");
        Assert.Equal("deliver-pellinistras-wand", runtime.CurrentStepId);

        QuestDirectorProgressResult delivered = runtime.ApplyObjectiveSignal(new(
            "deliver-item",
            "epic-midgard-masrim",
            ItemId: "midgard_rogue_epic_30_pellinistras_wand"));
        Assert.True(delivered.StepCompleted);
        Assert.Contains(delivered.Actions, action => action.Type == "remove-item" && action.Value == "midgard_rogue_epic_30_pellinistras_wand");
        Assert.Equal("report-to-morlin", runtime.CurrentStepId);

        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("interact-npc", Morlin));
        Assert.True(completed.StepCompleted);
        Assert.Contains(completed.Actions, action => action.Type == "complete-quest");
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
                   "midgard-rogue-epic-30-a-war-of-old-iv.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName,
            "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
            "midgard-rogue-epic-30-a-war-of-old-iv.quest.xml");
    }
}
