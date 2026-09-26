using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFocusEpic50UnnaturalPowersTests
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
                "hibernia-focus-epic-50-unnatural-powers-iv.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void KeepsTheVerifiedFinalTrainerRouteAndPrerequisite()
    {
        XElement quest = Quest;

        Assert.Equal("7fd7c7ec-0a2a-441a-8b9f-b87ee6674016", (string?)quest.Attribute("startNpcId"));
        Assert.Null((string?)quest.Attribute("nextQuestId"));
        Assert.Equal("50", (string?)quest.Attribute("minLevel"));
        Assert.Equal("50", (string?)quest.Attribute("maxLevel"));
        Assert.Equal("hibernia-focus-epic-47-unnatural-powers-iii",
            (string?)quest.Element("eligibility")?.Element("quest-completed")?.Attribute("questId"));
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
    }

    [Fact]
    public void MatchesTheArchiveFinalRouteAndVerifiedTargets()
    {
        XElement[] steps = Quest.Element("steps")!.Elements("step").ToArray();

        Assert.Equal(new[] { "01-green-maw", "02-ainrebh" },
            steps.Select(step => (string?)step.Attribute("id")));
        Assert.Equal("af431e97-b8e6-4863-9714-d55f2627cb73", (string?)steps[0].Descendants("kill").Single().Attribute("mobId"));
        Assert.Contains("Defeat Green Maw", (string?)steps[0].Element("goal"));
        Assert.Equal("7a12324f-6ea6-42ac-80e6-a403be684b90", (string?)steps[1].Descendants("deliver-item").Single().Attribute("npcId"));
        Assert.Equal("focus50key", (string?)steps[1].Descendants("deliver-item").Single().Attribute("itemId"));
        Assert.DoesNotContain("Luriquay", Quest.Value);
        Assert.DoesNotContain("Flame", Quest.Value);
        Assert.DoesNotContain("Ainrebh's Token", Quest.Value);
        Assert.Contains("Cursed Forest", Quest.Value);
        Assert.Contains("Caille", Quest.Value);
        Assert.Contains("Granny Fort", Quest.Value);
    }

    [Fact]
    public void PreservesQuestItemLifecycleAndSubstantialAinrebhDialogue()
    {
        XElement quest = Quest;
        string[] questItems = quest.Element("items")!.Elements("item")
            .Where(item => (string?)item.Attribute("id") == "focus50key")
            .Select(item => (string)item.Attribute("id")!)
            .ToArray();

        Assert.Equal(new[] { "focus50key" }, questItems);
        foreach (string itemId in questItems)
        {
            Assert.Single(quest.Descendants("give-item").Where(action => (string?)action.Attribute("itemId") == itemId));
            Assert.Single(quest.Descendants("deliver-item").Where(action => (string?)action.Attribute("itemId") == itemId));
            Assert.Single(quest.Element("steps")!.Elements("step").Where(step =>
                step.Elements("on-complete").Elements("remove-item")
                    .Any(action => (string?)action.Attribute("itemId") == itemId)));
            Assert.Single(quest.Element("on-abandon")!.Elements("remove-item")
                .Where(action => (string?)action.Attribute("itemId") == itemId));
        }

        XElement[] dialogue = quest.Descendants("say-to-player").ToArray();
        Assert.Single(dialogue);
        Assert.All(dialogue, line => Assert.True(line.Value.Trim().Length >= 400,
            $"Dialogue is too short: {line.Value}"));
        Assert.Empty(quest.Descendants("whisper-npc"));
    }

    [Fact]
    public void MapsSixArchiveRewardsToTheCorrectClassesAndOverridesKnownStats()
    {
        XElement quest = Quest;
        XElement[] rewardItems = quest.Element("rewards")!.Elements("item").ToArray();
        Dictionary<string, string[]> expected = new()
        {
            ["40"] = new[] { "EldritchEpicHelm", "EldritchEpicVest", "EldritchEpicArms", "EldritchEpicGloves", "EldritchEpicLegs", "EldritchEpicBoots", "focus50robe" },
            ["44"] = new[] { "HeroEpicHelm", "HeroEpicVest", "HeroEpicArms", "HeroEpicGloves", "HeroEpicLegs", "HeroEpicBoots" },
            ["46"] = new[] { "WardenEpicHelm", "WardenEpicVest", "WardenEpicArms", "WardenEpicGloves", "WardenEpicLegs", "WardenEpicBoots" },
            ["50"] = new[] { "RangerEpicHelm", "RangerEpicVest", "RangerEpicArms", "RangerEpicGloves", "RangerEpicLegs", "RangerEpicBoots" }
        };

        Assert.Equal(25, rewardItems.Length);
        foreach (KeyValuePair<string, string[]> pair in expected)
        {
            string[] actual = rewardItems.Where(item => (string?)item.Attribute("class") == pair.Key)
                .Select(item => (string)item.Attribute("itemId")!)
                .ToArray();
            Assert.Equal(pair.Value, actual);
        }

        HashSet<string> authoredIds = new(quest.Element("items")!.Elements("item")
            .Select(item => (string)item.Attribute("id")!), StringComparer.OrdinalIgnoreCase);
        Assert.All(rewardItems, reward => Assert.Contains((string)reward.Attribute("itemId")!, authoredIds));
        Assert.Contains(rewardItems, reward => (string?)reward.Attribute("itemId") == "focus50robe");

        XElement rangerHelm = AuthoredItem(quest, "RangerEpicHelm");
        Assert.Equal("59.40", (string?)rangerHelm.Element("stats")?.Attribute("utility"));
        Assert.Equal("83", (string?)AuthoredItem(quest, "RangerEpicGloves").Element("stats")?.Attribute("bonus1Type"));
        Assert.Equal("55448", (string?)AuthoredItem(quest, "HeroEpicVest").Element("stats")?.Attribute("spellId"));
        Assert.Equal("50", (string?)AuthoredItem(quest, "focus50robe").Element("stats")?.Attribute("dpsAf"));
        Assert.Equal("43.50", (string?)AuthoredItem(quest, "focus50robe").Element("stats")?.Attribute("utility"));
        Assert.Equal("35", (string?)AuthoredItem(quest, "WardenEpicLegs").Element("stats")?.Attribute("speedAbs"));
        Assert.Equal("37", (string?)AuthoredItem(quest, "WardenEpicBoots").Element("stats")?.Attribute("objectType"));
    }

    [Fact]
    public void LoadsThroughQuestDirectorParser()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(QuestPath);

        Assert.Equal("hibernia-focus-epic-50-unnatural-powers-iv", definition.Id);
        Assert.Equal(2, definition.Steps.Count);
        Assert.Equal(1, definition.Steps[0].RequiredObjectives);
        Assert.Equal("focus50robe", definition.Rewards.Items.Single(item => item.ItemId == "focus50robe").ItemId);
        Assert.Equal(24, definition.Items.Count(item => item.Id.EndsWith("EpicHelm", StringComparison.Ordinal) ||
            item.Id.EndsWith("EpicVest", StringComparison.Ordinal) ||
            item.Id.EndsWith("EpicArms", StringComparison.Ordinal) ||
            item.Id.EndsWith("EpicGloves", StringComparison.Ordinal) ||
            item.Id.EndsWith("EpicLegs", StringComparison.Ordinal) ||
            item.Id.EndsWith("EpicBoots", StringComparison.Ordinal)));
    }

    private static XElement AuthoredItem(XElement quest, string id) =>
        quest.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == id);
}
