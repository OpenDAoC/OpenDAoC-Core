using System;
using System.IO;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class AWarOfOldIIQuestTests
{
    private const string QuestId = "midgard-rogue-epic-20-a-war-of-old-ii";
    private const string Morlin = "327cdd73-38a3-41f4-a2ba-15216ad235a1";
    private const string Masrim = "epic-midgard-masrim";

    [Fact]
    public void StartsWithMorlinAndThenSendsThePlayerToMasrim()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal(Morlin, definition.StartNpcId);
        Assert.Equal(20, definition.MinLevel);
        Assert.Equal("speak-with-morlin", definition.Steps[0].Id);
        Assert.Equal("Speak with Morlin Caan in Jordheim.", definition.Steps[0].Goal);
        Assert.Contains(definition.Steps[0].Objectives, objective =>
            objective.Type == "interact-npc" && objective.Target == Morlin);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Morlin)).StepCompleted);
        Assert.Equal("answer-masrims-summons", runtime.CurrentStepId);
    }

    [Fact]
    public void MasrimReceivesMorlinHandoffAndSendsPlayerToKeapi()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep masrimStep = definition.Steps.Single(step => step.Id == "answer-masrims-summons");

        Assert.Equal("Speak with Masrim in Fort Atla.", masrimStep.Goal);
        Assert.Contains(masrimStep.Objectives, objective =>
            objective.Type == "interact-npc" && objective.Target == Masrim);
        Assert.Contains(masrimStep.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions), action =>
            action.Text.Contains("more Albion undead", StringComparison.Ordinal) &&
            action.Text.Contains("Keapi", StringComparison.Ordinal));
    }

    [Fact]
    public void KeapiCombinesTheUndeadQuestionAndSalurnDirection()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep keapiStep = definition.Steps.Single(step => step.Id == "ask-keapi-about-the-undead");

        Assert.DoesNotContain(definition.Steps, step => step.Id == "ask-where-salurn-hunts");
        Assert.Single(keapiStep.Objectives);
        Assert.Equal("whisper-npc", keapiStep.Objectives[0].Type);
        Assert.Equal("Albion undead", keapiStep.Objectives[0].Phrase);
        Assert.Contains(keapiStep.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions), action =>
            action.Text.Contains("high ridge southeast of Nalliten", StringComparison.Ordinal) &&
            action.Text.Contains("defeat Salurn", StringComparison.Ordinal));
        Assert.Contains(keapiStep.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .Where(@event => @event.Type == NpcDirectorEventType.Interact)
            .SelectMany(@event => @event.Actions), action =>
            action.Text.Contains("[Albion undead]", StringComparison.Ordinal));
        Assert.DoesNotContain(keapiStep.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions), action =>
            action.Text.Contains("Keapi", StringComparison.Ordinal));
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
                   "midgard-rogue-epic-20-a-war-of-old-ii.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName,
            "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
            "midgard-rogue-epic-20-a-war-of-old-ii.quest.xml");
    }
}
