using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceEpic43MoonstoneTwinTests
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
                "hibernia-essence-epic-43-the-moonstone-twin-i.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void UsesVerifiedClassTrainerOffersAndTheCorrectContinuation()
    {
        XElement quest = Quest;

        Assert.Equal("hibernia-essence-epic-43-the-moonstone-twin-i", (string?)quest.Attribute("id"));
        Assert.Equal("e3ddfd06-df60-49d7-89db-aed059867903", (string?)quest.Attribute("startNpcId"));
        Assert.Equal("hibernia-essence-epic-45-the-moonstone-twin-ii", (string?)quest.Attribute("nextQuestId"));
        Assert.Equal("43", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("Hibernia", (string?)quest.Element("eligibility")?.Element("realm")?.Attribute("value"));
        Assert.Equal("48, 45, 41, 49", (string?)quest.Element("eligibility")?.Element("class-any")?.Attribute("value"));
        Assert.Equal("hibernia-essence-epic-40-ilisas-trade",
            (string?)quest.Element("eligibility")?.Element("quest-completed")?.Attribute("questId"));

        Assert.Equal(
            new[]
            {
                "e3ddfd06-df60-49d7-89db-aed059867903:48",
                "8691201a-2941-4afe-a4a5-b391ba6a3870:45",
                "70a2771e-e66a-4b49-b6e9-bc96c0fc93bb:41",
                "24738032-094b-409d-aa75-d4b965c31b99:49"
            },
            quest.Element("offer-npcs")!.Elements("npc")
                .Select(npc => $"{(string?)npc.Attribute("npcId")}:{(string?)npc.Attribute("class")}"));
    }

    [Fact]
    public void PreservesTheArchiveFlowWithTheFaerieCourtEncounter()
    {
        XElement[] steps = Quest.Element("steps")!.Elements("step").ToArray();

        Assert.Equal(new[] { "01-brigit", "02-robena", "03-seren", "04-court", "05-brigit" },
            steps.Select(step => (string?)step.Attribute("id")));
        Assert.Equal("epic-hibernia-brigit", (string?)steps[0].Descendants("interact-npc").Single().Attribute("npcId"));
        Assert.Equal("epic-hibernia-harper-robena", (string?)steps[1].Descendants("interact-npc").Single().Attribute("npcId"));
        Assert.Equal("4ee0b488-d562-49e2-ad5d-abd9b92a38c6", (string?)steps[2].Descendants("interact-npc").Single().Attribute("npcId"));

        Assert.Equal(
            new[]
            {
                "epic-hibernia-faerie-court-adviser",
                "epic-hibernia-faerie-court-jester",
                "epic-hibernia-faerie-court-maiden"
            },
            steps[3].Descendants("kill").Select(kill => (string?)kill.Attribute("mobId")));
        Assert.Contains("Defeat the Adviser, Jester, and Faerie Maiden in the Cursed Forest.",
            (string?)steps[3].Element("goal"));

        XElement delivery = steps[4].Descendants("deliver-item").Single();
        Assert.Equal("epic-hibernia-brigit", (string?)delivery.Attribute("npcId"));
        Assert.Equal("e43half", (string?)delivery.Attribute("itemId"));
        Assert.Single(steps[3].Descendants("give-item"), action => (string?)action.Attribute("itemId") == "e43half");
        Assert.Single(steps[4].Descendants("remove-item"), action => (string?)action.Attribute("itemId") == "e43half");
        Assert.Single(Quest.Element("on-abandon")!.Elements("remove-item"),
            action => (string?)action.Attribute("itemId") == "e43half");
    }

    [Fact]
    public void HasSubstantialDialogueAndNoClickableOrTechnicalJournalText()
    {
        XElement quest = Quest;
        foreach (XElement dialogue in quest.Descendants("say-to-player").Concat(quest.Descendants("say")).Concat(quest.Descendants("dialogue")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");

        foreach (XElement playerText in quest.Descendants().Where(element =>
                     element.Name.LocalName is "title" or "summary" or "story" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain("[", playerText.Value);
            Assert.DoesNotContain("]", playerText.Value);
            string lower = playerText.Value.ToLowerInvariant();
            Assert.DoesNotContain("whisper", lower);
            Assert.DoesNotContain("objective", lower);
            Assert.DoesNotContain("trigger", lower);
            Assert.DoesNotContain("uuid", lower);
            Assert.DoesNotContain("template", lower);
            Assert.DoesNotContain("coordinate", lower);
            Assert.DoesNotContain("region id", lower);
        }

        XElement seren = quest.Descendants("npc")
            .Single(npc => (string?)npc.Attribute("npcId") == "4ee0b488-d562-49e2-ad5d-abd9b92a38c6");
        Assert.Contains("defeat the Adviser, the Jester, and the Faerie Maiden", seren.Value);
    }

    [Fact]
    public void KeepsArchiveRewardClassesAndVerifiedOverrides()
    {
        XElement quest = Quest;
        Dictionary<string, string> rewards = quest.Element("rewards")!.Elements("item")
            .ToDictionary(item => (string)item.Attribute("class")!, item => (string)item.Attribute("itemId")!);

        Assert.Equal("e43bard", rewards["48"]);
        Assert.Equal("e43champ", rewards["45"]);
        Assert.Equal("e43ench", rewards["41"]);
        Assert.Equal("e43shade", rewards["49"]);

        XElement Item(string id) => quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == id);
        XElement Stats(string id) => Item(id).Element("stats")!;

        Assert.Equal("ringofarawn", (string?)Item("e43bard").Attribute("templateId"));
        Assert.Equal("45", (string?)Stats("e43bard").Attribute("level"));
        Assert.Equal("8", (string?)Stats("e43bard").Attribute("bonus3Type"));
        Assert.Equal("52", (string?)Stats("e43bard").Attribute("utility"));
        Assert.Equal("84", (string?)Stats("e43champ").Attribute("bonus1Type"));
        Assert.Equal("49", (string?)Stats("e43champ").Attribute("utility"));
        Assert.Equal("47.3", (string?)Stats("e43ench").Attribute("utility"));
        Assert.Equal("17", (string?)Stats("e43shade").Attribute("bonus4Type"));
        Assert.Equal("37", (string?)Stats("e43shade").Attribute("utility"));
        Assert.All(new[] { "e43bard", "e43champ", "e43ench", "e43shade" }, id =>
        {
            Assert.Equal("3", (string?)Stats(id).Attribute("realm"));
            Assert.Equal("43", (string?)Stats(id).Attribute("levelRequirement"));
        });
    }

    [Fact]
    public void LoadsThroughTheQuestDirectorParserWithoutStructureErrors()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(QuestPath), QuestPath);

        Assert.Equal("hibernia-essence-epic-43-the-moonstone-twin-i", definition.Id);
        Assert.Equal(5, definition.Steps.Count);
        Assert.Equal(
            new[]
            {
                "epic-hibernia-faerie-court-adviser",
                "epic-hibernia-faerie-court-jester",
                "epic-hibernia-faerie-court-maiden"
            },
            definition.Steps[3].Objectives.Select(objective => objective.Target));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(Quest),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }
}
