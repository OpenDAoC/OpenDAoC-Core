using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LegendOfTheLakeQuestTests
{
    private const string Nimue = "99992215";
    private const string Aslis = "5eeb884c-4237-4f1f-8f69-a1c9b0ed0321";
    private const string Collar = "dbe_483289";
    private const string Verin = "6e89201e-efe8-4d86-91b3-5cdbd67ddd2d";
    private const string Islia = "8a0815d6-51a2-4320-b2df-a6b5670720a8";
    private const string Erstal = "868b7a51-f91f-4602-8798-6f886e464f05";
    private const string Archibald = "90d43f9e-a9b0-43bb-92a4-bd0ec354f46a";
    private const string Trainer = "72e7471e-7230-4822-a39d-b03310062461";
    private const string WizardLost = "albion-defenders-epic-15-wizard-lost";
    private const string BarbaricTales = "albion-defenders-epic-15-barbaric-tales";
    private const string LisreensPlight = "albion-defenders-epic-15-lisreens-plight";
    private const string ForgedExcellence = "albion-defenders-epic-15-forged-excellence";

    [Fact]
    public void LadyNimueOffersAllFourChildrenButEachChildIsWhisperStartedOnly()
    {
        QuestDirectorDefinition parent = LoadParent();
        QuestDirectorStep firstChoice = parent.Steps.Single(step => step.Id == "choose-first-tale");

        Assert.Equal(1, firstChoice.RequiredObjectives);
        Assert.Equal(new[] { "Merlin", "barbarians", "Lisreen", "Sequence" },
            firstChoice.Objectives.Select(objective => objective.Phrase));
        Assert.Equal(new[] { WizardLost, BarbaricTales, LisreensPlight, ForgedExcellence },
            firstChoice.NpcBehaviors
                .Single()
                .Events
                .Where(eventDefinition => eventDefinition.Type == NpcDirectorEventType.Whisper)
                .SelectMany(eventDefinition => eventDefinition.Actions)
                .Where(action => action.Type == NpcDirectorActionType.StartQuest)
                .Select(action => action.Value));

        foreach (string questId in new[] { WizardLost, BarbaricTales, LisreensPlight, ForgedExcellence })
        {
            QuestDirectorDefinition child = LoadChild(questId);
            Assert.Equal(Nimue, child.StartNpcId);
            Assert.False(child.NativeOffer);
            Assert.Empty(child.OfferNpcs);
            if (questId == BarbaricTales)
                Assert.Contains(child.Steps[0].Objectives,
                    objective => objective.Type == "whisper-npc" && objective.Target == Verin);
            else if (questId == ForgedExcellence)
                Assert.Contains(child.Steps[0].Objectives,
                    objective => objective.Type == "whisper-npc" && objective.Target == Erstal && objective.Phrase == "shards of Sequence");
            else if (questId == LisreensPlight)
                Assert.Contains(child.Steps[0].Objectives,
                    objective => objective.Type == "whisper-npc" && objective.Target == Archibald && objective.Phrase == "Lisreen");
            else
                Assert.Contains(child.Steps[0].Objectives,
                    objective => objective.Type == "whisper-npc" && objective.Target == Nimue);
        }

        QuestDirectorStep completionGate = parent.Steps.Single(step => step.Id == "complete-two-tales");
        Assert.Equal(4, completionGate.Objectives.Count);
        Assert.Equal(2, completionGate.RequiredObjectives);
        Assert.Empty(completionGate.NpcBehaviors);
    }

    [Fact]
    public void ParentAllowsOneFinishedChildThenOneMoreAndNeverAThirdChoice()
    {
        QuestDirectorDefinition parent = LoadParent();
        HashSet<string> active = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> completed = new(StringComparer.OrdinalIgnoreCase);
        QuestDirectorRuntimeState runtime = new(parent, conditionEvaluator: condition => condition.Type switch
        {
            "class" => condition.Value == "2",
            "quest-active" => active.Contains(condition.Value),
            "quest-completed" => completed.Contains(condition.Value),
            _ => false
        });

        Assert.Equal("answer-your-trainer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Trainer, Phrase: "ready to assist")).StepCompleted);
        Assert.Equal("find-lady-nimue", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Nimue)).StepCompleted);
        Assert.Equal("choose-first-tale", runtime.CurrentStepId);

        active.Add(WizardLost);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Nimue, Phrase: "Merlin")).StepCompleted);
        Assert.Equal("wait-first-wizard", runtime.CurrentStepId);

        active.Add(BarbaricTales);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Nimue, Phrase: "barbarians")).StepCompleted);
        Assert.Equal("complete-two-tales", runtime.CurrentStepId);

        active.Remove(WizardLost);
        completed.Add(WizardLost);
        QuestDirectorProgressResult firstCompletion = runtime.ApplyObjectiveSignal(new("quest-completed", WizardLost));
        Assert.True(firstCompletion.Matched);
        Assert.False(firstCompletion.StepCompleted);
        Assert.Equal("complete-two-tales", runtime.CurrentStepId);

        active.Remove(BarbaricTales);
        completed.Add(BarbaricTales);
        Assert.True(runtime.ApplyObjectiveSignal(new("quest-completed", BarbaricTales)).StepCompleted);
        Assert.Equal("return-to-lady-nimue", runtime.CurrentStepId);

        completed.Add(LisreensPlight);
        QuestDirectorProgressResult thirdChoice = runtime.ApplyObjectiveSignal(new("quest-completed", LisreensPlight));
        Assert.False(thirdChoice.Matched);
        Assert.Equal("return-to-lady-nimue", runtime.CurrentStepId);
    }

    [Fact]
    public void LevelTwentyChapterFollowsTheVerifiedArchiveRouteAndPreservesTheCollarHandoff()
    {
        QuestDirectorDefinition definition = LoadLevelTwenty();

        Assert.Equal("albion-defenders-epic-20-legend-of-the-lake-ii", definition.Id);
        Assert.Equal("Epic - Legend of the Lake II", definition.Name);
        Assert.Equal(9, definition.Version);
        Assert.Equal(Nimue, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-25-legend-of-the-lake-iii", definition.NextQuestId);
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(new[]
        {
            "ask-about-those-long-dead", "ask-about-ways-to-speak", "accept-fates-road",
            "challenge-shaman-aslis", "slay-shaman-aslis", "return-to-lady-nimue"
        }, definition.Steps.Select(step => step.Id));

        QuestDirectorObjective aslisWhisper = Assert.Single(definition.Steps[3].Objectives);
        Assert.Equal("whisper-npc", aslisWhisper.Type);
        Assert.Equal(Aslis, aslisWhisper.Target);
        Assert.Equal("collar", aslisWhisper.Phrase);
        QuestDirectorObjective aslisKill = Assert.Single(definition.Steps[4].Objectives);
        Assert.Equal("kill", aslisKill.Type);
        Assert.Equal(Aslis, aslisKill.Target);
        Assert.Equal("id", aslisKill.Match);
        Assert.Contains(definition.Steps[4].OnComplete, action => action.Type == "give-item" && action.Value == Collar);
        Assert.Equal(new[] { Collar }, definition.OnAbandon.Where(action => action.Type == "remove-item").Select(action => action.Value));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item");
    }

    [Fact]
    public void LevelTwentyChapterCanCompleteThroughThePublishedObjectiveSequence()
    {
        QuestDirectorRuntimeState runtime = new(LoadLevelTwenty());

        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Nimue, Phrase: "those long dead")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Nimue, Phrase: "ways to speak")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Nimue, Phrase: "fate")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Aslis, Phrase: "collar")).StepCompleted);
        Assert.Equal("slay-shaman-aslis", runtime.CurrentStepId);

        QuestDirectorProgressResult defeated = runtime.ApplyObjectiveSignal(new("kill", Aslis));
        Assert.True(defeated.StepCompleted);
        Assert.Contains(defeated.Actions, action => action.Type == "give-item" && action.Value == Collar);
        Assert.Equal("return-to-lady-nimue", runtime.CurrentStepId);

        QuestDirectorProgressResult returned = runtime.ApplyObjectiveSignal(new("interact-npc", Nimue));
        Assert.True(returned.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(returned.Actions, action => action.Type == "complete-quest");
    }

    [Fact]
    public void LevelTwentyFiveChapterUsesTheArchiveOrderAndPreservesRelicsOnCompletion()
    {
        QuestDirectorDefinition definition = LoadLevelTwentyFive();
        QuestDirectorRuntimeState runtime = new(definition);

        Assert.Equal("follow-fates-path", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Nimue)).StepCompleted);
        Assert.Equal("recover-tome-of-the-dead", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Verin)).StepCompleted);
        Assert.Equal("recover-scrolls-of-fate", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Islia)).StepCompleted);
        Assert.Equal("return-the-three-relics", runtime.CurrentStepId);

        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("interact-npc", Nimue));
        Assert.True(final.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(final.Actions, action => action.Type == "complete-quest");
        Assert.DoesNotContain(final.Actions, action => action.Type == "remove-item");
    }

    [Fact]
    public void LevelTwentyFiveChapterOnlyCleansUpItsOwnWrittenRelicsOnAbandon()
    {
        QuestDirectorDefinition definition = LoadLevelTwentyFive();

        Assert.Equal(new[]
        {
            "albion_defenders_epic_25_scrolls_of_fate",
            "albion_defenders_epic_25_tome_of_the_dead"
        }, definition.OnAbandon.Select(action => action.Value));
        Assert.DoesNotContain(definition.OnAbandon, action => action.Value == "dbe_483289");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item");
    }

    private static QuestDirectorDefinition LoadParent() => QuestDirectorXmlLoader.LoadFile(PathFor(
        "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
        "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml"));

    private static QuestDirectorDefinition LoadLevelTwenty() => QuestDirectorXmlLoader.LoadFile(PathFor(
        "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
        "albion-defenders-epic-20-legend-of-the-lake-ii.quest.xml"));

    private static QuestDirectorDefinition LoadLevelTwentyFive() => QuestDirectorXmlLoader.LoadFile(PathFor(
        "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
        "albion-defenders-epic-25-legend-of-the-lake-iii.quest.xml"));

    private static QuestDirectorDefinition LoadChild(string questId)
    {
        string fileName = questId switch
        {
            WizardLost => "albion-defenders-epic-15-wizard-lost.quest.xml",
            BarbaricTales => "albion-defenders-epic-15-barbaric-tales.quest.xml",
            LisreensPlight => "albion-defenders-epic-15-lisreens-plight.quest.xml",
            ForgedExcellence => "albion-defenders-epic-15-forged-excellence.quest.xml",
            _ => throw new ArgumentOutOfRangeException(nameof(questId))
        };
        return QuestDirectorXmlLoader.LoadFile(PathFor(
            "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", fileName));
    }

    private static string PathFor(params string[] parts)
    {
        DirectoryInfo directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, Path.Combine(parts))))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, Path.Combine(parts));
    }
}
