using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class AWarOfOldIIIQuestTests
{
    [Fact]
    public void NpcSpeechUsesTheSpeakingNpcVoice()
    {
        string questPath = FindQuestPath();
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        XDocument document = XDocument.Load(questPath);
        XElement[] spoken = document.Descendants("say-to-player").ToArray();

        Assert.Equal("midgard-rogue-epic-25-a-war-of-old-iii", definition.Id);
        Assert.Equal(5, spoken.Length);
        Assert.Empty(document.Descendants("whisper-npc"));
        Assert.Empty(document.Descendants("on-whisper"));
        Assert.Equal(new[]
        {
            "Speak with Morlin Caan in Jordheim about who controls the undead.",
            "Speak with Keapi in Nalliten about who commands the returning undead.",
            "Defeat the Witch in Skona Ravine.",
            "Give Merlin's Treatise on Undead Control to Keapi in Nalliten.",
            "Speak with Masrim in Fort Atla about Merlin's Treatise."
        }, definition.Steps.Select(step => step.Goal));
        Assert.DoesNotContain(definition.Steps, step => step.Id == "name-the-witch");
        XElement showTreatise = document.Descendants("step").Single(step => (string?)step.Attribute("id") == "show-keapi-the-treatise");
        Assert.Single(showTreatise.Descendants("deliver-item"), item =>
            (string?)item.Attribute("npcId") == "epic-midgard-keapi" &&
            (string?)item.Attribute("itemId") == "midgard_rogue_epic_25_merlins_treatise");
        Assert.Single(showTreatise.Descendants("remove-item"), item =>
            (string?)item.Attribute("itemId") == "midgard_rogue_epic_25_merlins_treatise" &&
            (string?)item.Attribute("count") == "1");
        Assert.All(spoken, line => Assert.True(line.Value.Trim().Length >= 400,
            $"NPC dialogue is only {line.Value.Trim().Length} characters."));
        Assert.DoesNotContain(spoken, line => line.Value.Contains("Morlin says", StringComparison.Ordinal));
        Assert.DoesNotContain(spoken, line => line.Value.Contains("Keapi says", StringComparison.Ordinal));
        Assert.DoesNotContain(spoken, line => line.Value.Contains("Keapi names", StringComparison.Ordinal));
        Assert.DoesNotContain(spoken, line => line.Value.Contains("Her power", StringComparison.Ordinal));

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "327cdd73-38a3-41f4-a2ba-15216ad235a1")).StepCompleted);
        Assert.Equal("ask-keapi-what-returned", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "epic-midgard-keapi")).StepCompleted);
        Assert.Equal("defeat-the-witch", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "3d1303a8-28e8-4637-a9c6-e519525baa45")).StepCompleted);
        Assert.Equal("show-keapi-the-treatise", runtime.CurrentStepId);
        QuestDirectorProgressResult handoff = runtime.ApplyObjectiveSignal(new("deliver-item", "epic-midgard-keapi", ItemId: "midgard_rogue_epic_25_merlins_treatise"));
        Assert.True(handoff.StepCompleted);
        Assert.Contains(handoff.Actions, action =>
            action.Type == "remove-item" && action.Value == "midgard_rogue_epic_25_merlins_treatise");
        Assert.Equal("deliver-the-treatise", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "epic-midgard-masrim")).StepCompleted);
    }

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
                   "midgard-rogue-epic-25-a-war-of-old-iii.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName,
            "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard",
            "midgard-rogue-epic-25-a-war-of-old-iii.quest.xml");
    }
}
