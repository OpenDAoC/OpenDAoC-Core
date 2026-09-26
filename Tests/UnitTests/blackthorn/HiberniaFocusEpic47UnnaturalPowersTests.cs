using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFocusEpic47UnnaturalPowersTests
{
    private static string QuestPath
    {
        get
        {
            DirectoryInfo? root = new(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "GameServer", "blackthorn", "director")))
                root = root.Parent;

            return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
                "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia",
                "hibernia-focus-epic-47-unnatural-powers-iii.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void KeepsTheLevel47ChainBoundaryAndExactRoute()
    {
        XElement quest = Quest;

        Assert.Equal("7a12324f-6ea6-42ac-80e6-a403be684b90", (string?)quest.Attribute("startNpcId"));
        Assert.Equal("hibernia-focus-epic-50-unnatural-powers-iv", (string?)quest.Attribute("nextQuestId"));
        Assert.Equal("47", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("hibernia-focus-epic-45-unnatural-powers-ii",
            (string?)quest.Element("eligibility")?.Element("quest-completed")?.Attribute("questId"));

        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();
        Assert.Equal(new[] { "01-hag", "02-cronicorn", "03-hag" },
            steps.Select(step => (string?)step.Attribute("id")));
        Assert.Equal("4aa7c3b1-1ce2-4094-bcc9-449c5c883ca6",
            (string?)steps[0].Descendants("whisper-npc").Single().Attribute("npcId"));
        Assert.Equal("100030788", (string?)steps[1].Descendants("kill").Single().Attribute("mobId"));
        Assert.Equal("4aa7c3b1-1ce2-4094-bcc9-449c5c883ca6",
            (string?)steps[2].Descendants("deliver-item").Single().Attribute("npcId"));
    }

    [Fact]
    public void PreservesTheNeedAidDialogueAndPlayerFacingTextRules()
    {
        XElement quest = Quest;
        XElement firstStep = quest.Element("steps")!.Elements("step").First();
        XElement objective = firstStep.Descendants("whisper-npc").Single();

        Assert.Equal("need aid", (string?)objective.Attribute("phrase"));
        Assert.Equal("need aid", (string?)firstStep.Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("[need aid]", (string?)objective.Attribute("prompt"));
        Assert.Contains("Defeat", (string?)quest.Element("steps")!.Elements("step").ElementAt(1).Element("goal"));

        XElement[] nonDialogText = quest.Elements()
            .Where(element => element.Name.LocalName is "summary" or "story")
            .Concat(quest.Descendants("description"))
            .Concat(quest.Descendants("goal"))
            .ToArray();
        Assert.DoesNotContain(nonDialogText, element => element.Value.Contains("[", StringComparison.Ordinal));
        Assert.DoesNotContain(nonDialogText, element => element.Value.Contains("]", StringComparison.Ordinal));

        foreach (XElement dialogue in quest.Descendants("say-to-player").Concat(quest.Descendants("say")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");
        foreach (XElement prompt in quest.Descendants("whisper-npc"))
            Assert.True(((string?)prompt.Attribute("prompt") ?? string.Empty).Length >= 400, "Whisper prompt is too short.");

        string[] playerFacingText = quest.Elements()
            .Where(element => element.Name.LocalName is "summary" or "story" or "description" or "goal")
            .Select(element => element.Value)
            .Concat(quest.Descendants("say-to-player").Select(element => element.Value))
            .Concat(quest.Descendants("say").Select(element => element.Value))
            .Concat(quest.Descendants("whisper-npc").Select(element => (string?)element.Attribute("prompt") ?? string.Empty))
            .ToArray();
        Assert.DoesNotContain(playerFacingText, text => Regex.IsMatch(text, @"\b\d{2,3}[,.]\d{3}\b"));
        Assert.DoesNotContain("Luriquay", quest.Value);
        Assert.DoesNotContain("Flame", quest.Value);
        Assert.DoesNotContain("Ainrebh's Token", quest.Value);
    }

    [Fact]
    public void KeepsHornLifecycleRewardMappingAndParserIntegrity()
    {
        XElement quest = Quest;
        Assert.Single(quest.Element("items")!.Elements("item")
            .Where(item => (string?)item.Attribute("id") == "focus47horn"));
        Assert.Single(quest.Descendants("give-item")
            .Where(action => (string?)action.Attribute("itemId") == "focus47horn"));
        Assert.Single(quest.Descendants("deliver-item")
            .Where(action => (string?)action.Attribute("itemId") == "focus47horn"));
        Assert.Single(quest.Element("steps")!.Elements("step")
            .Where(step => step.Elements("on-complete").Elements("remove-item")
                .Any(action => (string?)action.Attribute("itemId") == "focus47horn")));
        Assert.Single(quest.Element("on-abandon")!.Elements("remove-item")
            .Where(action => (string?)action.Attribute("itemId") == "focus47horn"));

        XElement reward = quest.Element("rewards")!.Elements("item").Single();
        Assert.Equal("focus47jewel", (string?)reward.Attribute("itemId"));
        Assert.Equal("50", (string?)reward.Attribute("class"));

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);
        Assert.Equal("hibernia-focus-epic-47-unnatural-powers-iii", definition.Id);
        Assert.Equal(3, definition.Steps.Count);
        Assert.Equal("need aid", definition.Steps[0].Objectives.Single().Phrase);
    }
}
