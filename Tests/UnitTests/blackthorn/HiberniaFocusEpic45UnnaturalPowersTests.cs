using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFocusEpic45UnnaturalPowersTests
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
                "hibernia-focus-epic-45-unnatural-powers-ii.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void KeepsTheLevel45ChainBoundaryAndExactRoute()
    {
        XElement quest = Quest;

        Assert.Equal("6eed4b68-a4fb-4903-930c-8ff39c985a77", (string?)quest.Attribute("startNpcId"));
        Assert.Equal("hibernia-focus-epic-47-unnatural-powers-iii", (string?)quest.Attribute("nextQuestId"));
        Assert.Equal("45", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("hibernia-focus-epic-43-unnatural-powers-i",
            (string?)quest.Element("eligibility")?.Element("quest-completed")?.Attribute("questId"));

        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();
        Assert.Equal(new[]
        {
            "01-torrance", "02-asthore", "03-lirla", "04-madawg",
            "05-lovernios", "06-brigit", "07-ilisa", "08-ainrebh", "09-ainrebh-message"
        }, steps.Select(step => (string?)step.Attribute("id")));
        Assert.Equal("7a32d990-9e58-49c1-a062-00002fe8497c",
            (string?)steps[3].Descendants("kill").Single().Attribute("mobId"));
        Assert.Equal("7b71879b-6117-468a-b772-d98ab5d00b96",
            (string?)steps[4].Descendants("deliver-item").Single().Attribute("npcId"));
        Assert.Equal("e2396a2e-7841-4f39-9b5a-13d5d93af84f",
            (string?)steps[6].Descendants("deliver-item").Single().Attribute("npcId"));
        Assert.Equal("7a12324f-6ea6-42ac-80e6-a403be684b90",
            (string?)steps[7].Descendants("deliver-item").Single().Attribute("npcId"));
    }

    [Fact]
    public void PreservesArchiveClickablePhrasesAndPlayerFacingTextRules()
    {
        XElement quest = Quest;
        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();

        Assert.Equal("crystal", (string?)steps[1].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("crystal", (string?)steps[1].Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("[crystal]", (string?)steps[1].Descendants("whisper-npc").Single().Attribute("prompt"));
        Assert.Equal("Ysberin", (string?)steps[2].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("Ysberin", (string?)steps[2].Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("[Ysberin]", (string?)steps[2].Descendants("whisper-npc").Single().Attribute("prompt"));
        Assert.Equal("Ilisa", (string?)steps[5].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("Ilisa", (string?)steps[5].Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("[Ilisa]", (string?)steps[5].Descendants("whisper-npc").Single().Attribute("prompt"));
        Assert.Equal("Ilisa sent you", (string?)steps[8].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("Ilisa sent you", (string?)steps[8].Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("[Ilisa sent you]", (string?)steps[8].Descendants("whisper-npc").Single().Attribute("prompt"));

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
        Assert.DoesNotContain("Cronicorn", quest.Value);
    }

    [Fact]
    public void KeepsQuestItemLifecycleAndParserIntegrity()
    {
        XElement quest = Quest;
        string[] itemIds = { "focus45staff", "focus45letter", "focus45gift" };

        foreach (string itemId in itemIds)
        {
            Assert.Single(quest.Element("items")!.Elements("item").Where(item => (string?)item.Attribute("id") == itemId));
            Assert.Single(quest.Descendants("give-item").Where(action => (string?)action.Attribute("itemId") == itemId));
            Assert.Single(quest.Descendants("deliver-item").Where(action => (string?)action.Attribute("itemId") == itemId));
            Assert.Single(quest.Element("steps")!.Elements("step")
                .Where(step => step.Elements("on-complete").Elements("remove-item")
                    .Any(action => (string?)action.Attribute("itemId") == itemId)));
            Assert.Single(quest.Element("on-abandon")!.Elements("remove-item")
                .Where(action => (string?)action.Attribute("itemId") == itemId));
        }

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);
        Assert.Equal("hibernia-focus-epic-45-unnatural-powers-ii", definition.Id);
        Assert.Equal(9, definition.Steps.Count);
        Assert.Equal(new[] { "crystal", "Ysberin", "Ilisa", "Ilisa sent you" },
            definition.Steps.Where(step => step.Objectives.Count > 0 && step.Objectives[0].Type == "whisper-npc")
                .Select(step => step.Objectives[0].Phrase));
    }
}
