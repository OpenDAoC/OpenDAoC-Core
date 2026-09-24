using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFocusEpic43UnnaturalPowersTests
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
                "hibernia-focus-epic-43-unnatural-powers-i.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void KeepsTheVerifiedClassicTrainerAndRewardRouting()
    {
        XElement quest = Quest;

        Assert.Equal("7fd7c7ec-0a2a-441a-8b9f-b87ee6674016", (string?)quest.Attribute("startNpcId"));
        Assert.Equal("hibernia-focus-epic-45-unnatural-powers-ii", (string?)quest.Attribute("nextQuestId"));
        Assert.Equal("43", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr", (string?)quest.Element("eligibility")?.Element("quest-completed")?.Attribute("questId"));
        Assert.Equal("40, 44, 50, 46", (string?)quest.Element("eligibility")?.Element("class-any")?.Attribute("value"));

        Assert.Equal(
            new[]
            {
                "c4e71392-ed9a-4d21-84da-77051908bffb:40",
                "e5cd7e09-9475-4519-a8ae-55de0a390648:44",
                "7fd7c7ec-0a2a-441a-8b9f-b87ee6674016:50",
                "755b787d-73ce-4b38-86de-b2775642247e:46"
            },
            quest.Element("offer-npcs")!.Elements("npc")
                .Select(npc => $"{(string?)npc.Attribute("npcId")}:{(string?)npc.Attribute("class")}"));

        Assert.Equal(
            new[] { "40:focus43strand", "44:focus43belt", "50:focus43cloak", "46:focus43ring" },
            quest.Element("rewards")!.Elements("item")
                .Select(item => $"{(string?)item.Attribute("class")}:{(string?)item.Attribute("itemId")}"));
    }

    [Fact]
    public void MatchesTheArchiveFirstFourObjectivesAndExactWhisperPhrase()
    {
        XElement quest = Quest;
        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();

        Assert.Equal(new[] { "01-lovernios", "02-ide", "03-saemus", "04-lovernios" },
            steps.Select(step => (string?)step.Attribute("id")));
        Assert.Equal("interact-npc", steps[0].Element("objectives")!.Elements().Single().Name.LocalName);
        Assert.Equal("7b71879b-6117-468a-b772-d98ab5d00b96", (string?)steps[0].Descendants("interact-npc").Single().Attribute("npcId"));

        XElement ideObjective = steps[1].Element("objectives")!.Element("whisper-npc")!;
        Assert.Equal("efa434d8-aec0-4b1a-a356-6e30be9f74f7", (string?)ideObjective.Attribute("npcId"));
        Assert.Equal("dark magic", (string?)ideObjective.Attribute("phrase"));
        Assert.Contains("[dark magic]", (string?)ideObjective.Attribute("prompt"));
        Assert.Equal("dark magic", (string?)steps[1].Descendants("on-whisper").Single().Attribute("phrase"));
        Assert.Contains("Saemus", steps[1].Descendants("say-to-player").Last().Value);

        XElement kill = steps[2].Element("objectives")!.Element("kill")!;
        Assert.Equal("d5e0035d-8dd6-412c-b59b-d9ca3cabde10", (string?)kill.Attribute("mobId"));
        Assert.Contains("Defeat Saemus", (string?)steps[2].Element("goal"));

        XElement delivery = steps[3].Element("objectives")!.Element("deliver-item")!;
        Assert.Equal("7b71879b-6117-468a-b772-d98ab5d00b96", (string?)delivery.Attribute("npcId"));
        Assert.Equal("focus43crystal", (string?)delivery.Attribute("itemId"));
    }

    [Fact]
    public void LoadsThroughQuestDirectorParser()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(QuestPath), QuestPath);

        Assert.Equal("hibernia-focus-epic-43-unnatural-powers-i", definition.Id);
        Assert.Equal(4, definition.Steps.Count);
        Assert.Equal("dark magic", definition.Steps[1].Objectives.Single().Phrase);
    }

    [Fact]
    public void KeepsQuestItemLifecycleAndSubstantialPlayerFacingDialogue()
    {
        XElement quest = Quest;
        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();
        string[] authoredItems = quest.Element("items")!.Elements("item")
            .Select(item => (string)item.Attribute("id")!)
            .ToArray();

        Assert.Contains("focus43crystal", authoredItems);
        Assert.Single(steps[2].Descendants("give-item").Where(action => (string?)action.Attribute("itemId") == "focus43crystal"));
        Assert.Single(steps[3].Descendants("deliver-item").Where(action => (string?)action.Attribute("itemId") == "focus43crystal"));
        Assert.Single(steps[3].Descendants("remove-item").Where(action => (string?)action.Attribute("itemId") == "focus43crystal"));
        Assert.Single(quest.Element("on-abandon")!.Elements("remove-item")
            .Where(action => (string?)action.Attribute("itemId") == "focus43crystal"));

        foreach (XElement dialogue in quest.Descendants("say-to-player").Concat(quest.Descendants("say")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");
        foreach (XElement prompt in quest.Descendants("whisper-npc"))
            Assert.True(((string?)prompt.Attribute("prompt") ?? string.Empty).Length >= 400, "Whisper prompt is too short.");
    }

    [Fact]
    public void PreservesKnownArchiveRewardOverridesAndHibernianRealm()
    {
        XElement quest = Quest;
        XElement belt = quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == "focus43belt");
        XElement strand = quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == "focus43strand");
        XElement ring = quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == "focus43ring");
        XElement cloak = quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == "focus43cloak");

        Assert.Equal("dbe_664506", (string?)belt.Attribute("templateId"));
        Assert.Equal("dbe_878650", (string?)strand.Attribute("templateId"));
        Assert.Equal("Emerald-Beaded Strand", (string?)strand.Attribute("name"));
        Assert.Equal("Ring_of_Lost_Valor", (string?)ring.Attribute("templateId"));
        Assert.Equal("dbe_747674", (string?)cloak.Attribute("templateId"));
        Assert.All(new[] { belt, strand, ring, cloak }, item => Assert.Equal("3", (string?)item.Element("stats")?.Attribute("realm")));
        Assert.Equal("3", (string?)belt.Element("stats")?.Attribute("bonus1"));
        Assert.Equal("18", (string?)belt.Element("stats")?.Attribute("bonus2"));
        Assert.Equal("4", (string?)ring.Element("stats")?.Attribute("bonus1"));
        Assert.Equal("18", (string?)cloak.Element("stats")?.Attribute("bonus1"));
    }
}
