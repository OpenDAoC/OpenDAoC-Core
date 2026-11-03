using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceEpic11RoaneSkinTests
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
                "hibernia-essence-epic-11-roane-skin.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void MatchesVerifiedArchiveProgressionAndWorldIds()
    {
        XElement quest = Quest;
        XElement[] steps = quest.Element("steps")!.Elements("step").ToArray();

        Assert.Equal("24738032-094b-409d-aa75-d4b965c31b99", (string?)quest.Attribute("startNpcId"));
        Assert.Equal("hibernia-essence-epic-15-seek-the-moonstone-i", (string?)quest.Attribute("nextQuestId"));
        Assert.Equal("11", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("45, 41, 48, 49", (string?)quest.Element("eligibility")?.Element("class-any")?.Attribute("value"));
        Assert.Equal(new[] { "question-kiara", "question-slevin", "find-resa", "defeat-hazard", "return-the-roane-skin" },
            steps.Select(step => (string?)step.Attribute("id")));

        Assert.Equal("b9dce98c-aac9-45e6-abc8-907fc39c5a1f", (string?)steps[0].Descendants("whisper-npc").Single().Attribute("npcId"));
        Assert.Equal("Resa", (string?)steps[0].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("8e1085bb-9b14-4bb4-986f-ee349cd75df4", (string?)steps[1].Descendants("whisper-npc").Single().Attribute("npcId"));
        Assert.Equal("Resa", (string?)steps[1].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("epic-hibernia-essence-resa", (string?)steps[2].Descendants("whisper-npc").Single().Attribute("npcId"));
        Assert.Equal("Hazard", (string?)steps[2].Descendants("whisper-npc").Single().Attribute("phrase"));
        Assert.Equal("50b2af4f-0f97-4316-a490-62426cbab072", (string?)steps[3].Descendants("kill").Single().Attribute("mobId"));
        Assert.Contains("Defeat Hazard", (string?)steps[3].Element("goal"));
        Assert.Equal("epic-hibernia-essence-resa", (string?)steps[4].Descendants("deliver-item").Single().Attribute("npcId"));
        Assert.Equal("hibernia_essence_epic_11_roane_skin", (string?)steps[4].Descendants("deliver-item").Single().Attribute("itemId"));
    }

    [Fact]
    public void KeepsExactPhraseLinksAndSubstantialDialogue()
    {
        XElement quest = Quest;

        foreach (XElement dialogue in quest.Descendants("dialogue").Concat(quest.Descendants("say-to-player")).Concat(quest.Descendants("say")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");

        foreach (XElement objective in quest.Descendants("whisper-npc"))
        {
            string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
            Assert.True(((string?)objective.Attribute("prompt") ?? string.Empty).Length >= 400, "Whisper prompt is too short.");
            Assert.Contains($"[{phrase}]", (string?)objective.Attribute("prompt"));
            Assert.Contains(quest.Descendants("on-whisper"), handler =>
                string.Equals((string?)handler.Attribute("phrase"), phrase, StringComparison.Ordinal) &&
                string.Equals((string?)handler.Ancestors("npc").FirstOrDefault()?.Attribute("npcId"), (string?)objective.Attribute("npcId"), StringComparison.Ordinal));
        }
    }

    [Fact]
    public void KeepsQuestItemLifecycleExactlyOnce()
    {
        XElement quest = Quest;
        const string itemId = "hibernia_essence_epic_11_roane_skin";

        Assert.Single(quest.Element("items")!.Elements("item"), item => (string?)item.Attribute("id") == itemId);
        Assert.Single(quest.Descendants("give-item"), action => (string?)action.Attribute("itemId") == itemId);
        Assert.Single(quest.Descendants("deliver-item"), action => (string?)action.Attribute("itemId") == itemId);
        Assert.Single(quest.Element("steps")!.Elements("step").Last().Descendants("remove-item"),
            action => (string?)action.Attribute("itemId") == itemId);
        Assert.Single(quest.Element("on-abandon")!.Elements("remove-item"),
            action => (string?)action.Attribute("itemId") == itemId);
    }

    [Fact]
    public void MapsBothArchiveRewardsToEachEligibleClass()
    {
        XElement quest = Quest;
        Dictionary<string, string[]> expected = new()
        {
            ["48"] = ["hibernia_essence_epic_11_roane_skin_reward_bard_ring", "hibernia_essence_epic_11_roane_skin_reward_bard_charm"],
            ["45"] = ["hibernia_essence_epic_11_roane_skin_reward_champion_bracer", "hibernia_essence_epic_11_roane_skin_reward_champion_charm"],
            ["41"] = ["hibernia_essence_epic_11_roane_skin_reward_enchanter_charm", "hibernia_essence_epic_11_roane_skin_reward_enchanter_ring"],
            ["49"] = ["hibernia_essence_epic_11_roane_skin_reward_nightshade_boots", "hibernia_essence_epic_11_roane_skin_reward_nightshade_charm"]
        };

        foreach ((string classId, string[] itemIds) in expected)
        {
            string[] actual = quest.Element("rewards")!.Elements("item")
                .Where(item => (string?)item.Attribute("class") == classId)
                .Select(item => (string)item.Attribute("itemId")!)
                .ToArray();
            Assert.Equal(itemIds, actual);
        }
    }

    [Fact]
    public void PreservesArchiveRewardNamesTemplatesAndKnownStats()
    {
        XElement quest = Quest;
        XElement item(string id) => quest.Element("items")!.Elements("item").Single(element => (string?)element.Attribute("id") == id);

        Assert.Equal("Ring of Song", (string?)item("hibernia_essence_epic_11_roane_skin_reward_bard_ring").Attribute("name"));
        Assert.Equal("ld_mystical_metal_band", (string?)item("hibernia_essence_epic_11_roane_skin_reward_bard_ring").Attribute("templateId"));
        Assert.Equal("80", (string?)item("hibernia_essence_epic_11_roane_skin_reward_bard_ring").Element("stats")?.Attribute("bonus1Type"));
        Assert.Equal("dbe_489953", (string?)item("hibernia_essence_epic_11_roane_skin_reward_nightshade_boots").Attribute("templateId"));
        Assert.Equal("10", (string?)item("hibernia_essence_epic_11_roane_skin_reward_nightshade_boots").Element("stats")?.Attribute("speedAbs"));
        Assert.Equal("Woven_Grass_Bracer", (string?)item("hibernia_essence_epic_11_roane_skin_reward_champion_bracer").Attribute("templateId"));
        Assert.Equal("40", (string?)item("hibernia_essence_epic_11_roane_skin_reward_champion_bracer").Element("stats")?.Attribute("bonus1Type"));
        Assert.Equal("196", (string?)item("hibernia_essence_epic_11_roane_skin_reward_enchanter_charm").Element("stats")?.Attribute("bonus4Type"));
    }

    [Fact]
    public void LoadsThroughQuestDirectorParser()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(QuestPath), QuestPath);

        Assert.Equal("hibernia-essence-epic-11-roane-skin", definition.Id);
        Assert.Equal(5, definition.Steps.Count);
        Assert.Equal("Hazard", definition.Steps[2].Objectives.Single().Phrase);
        Assert.Equal(8, definition.Rewards.Items.Count);
    }

    [Fact]
    public void HasNoEpicStructureErrors()
    {
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(Quest),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }
}
