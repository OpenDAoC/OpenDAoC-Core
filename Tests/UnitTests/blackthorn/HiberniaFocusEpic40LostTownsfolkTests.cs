using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaFocusEpic40LostTownsfolkTests
{
    private const string QuestId = "hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr";
    private const string NextQuestId = "hibernia-focus-epic-43-unnatural-powers-i";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director")))
                directory = directory.Parent;
            return Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
                "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia",
                "hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr.quest.xml");
        }
    }

    private static XElement QuestXml => XDocument.Load(QuestPath).Root!;

    [Fact]
    public void ArchiveRouteHasVerifiedClassBranchesAndContinuation()
    {
        XElement xml = QuestXml;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(QuestPath), QuestPath);

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal(5, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("Hibernia", definition.Eligibility.Single(condition => condition.Type == "realm").Value);
        Assert.Equal(NextQuestId, definition.NextQuestId);
        Assert.Contains(NextQuestId, Directory.GetFiles(Path.GetDirectoryName(QuestPath)!, "*.quest.xml")
            .Select(path => (string?)XDocument.Load(path).Root?.Attribute("id")));
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "hibernia-focus-epic-30-secret-of-nuada-s-silver-ii");

        Assert.Equal(
            new[]
            {
                "01-bran", "02-sarff", "02-dalladva", "02-siobhan", "03-tiomoid", "03-clodagh", "03-enan",
                "04-puggards-tiomoid", "04-puggards-clodagh", "04-scrappers", "05-tiomoid", "05-clodagh",
                "05-enan", "06-proof", "07-bran", "08-kimba"
            },
            definition.Steps.Select(step => step.Id));

        Assert.Equal(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["40"] = "c4e71392-ed9a-4d21-84da-77051908bffb",
                ["44"] = "e5cd7e09-9475-4519-a8ae-55de0a390648",
                ["50"] = "7fd7c7ec-0a2a-441a-8b9f-b87ee6674016",
                ["46"] = "755b787d-73ce-4b38-86de-b2775642247e"
            },
            definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId, StringComparer.OrdinalIgnoreCase));

        var expectedNpcIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "f4834ecb-f43c-4a6f-b0c1-b39c64ac27e0",
            "813bea19-59f9-4581-b484-1adbb80b9087",
            "36e7fa47-ca0f-4666-9991-5fea2ad85386",
            "93103d72-a6a7-4923-846f-64a33b5cf0a9",
            "3e288b53-0b96-4f2f-b0e8-575a221d753f",
            "6cd0e50f-8b66-46a1-a116-03e63b47aad2",
            "63844cab-34b0-4d60-b409-a96600e4d064",
            "82f38771-e16d-48f5-8957-d2f11182e0bd"
        };
        Assert.All(expectedNpcIds, npcId => Assert.Contains(xml.Descendants("npc"), npc =>
            string.Equals((string?)npc.Attribute("npcId"), npcId, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ArchiveCombatAndWhisperObjectivesKeepVerifiedTargetsAndRoutes()
    {
        XElement xml = QuestXml;
        var kills = xml.Descendants("kill").ToArray();
        Assert.Equal(4, kills.Length);
        Assert.Equal(2, kills.Count(kill => (string?)kill.Attribute("mobId") == "curmudgeon puggard"));
        Assert.Contains(kills, kill => (string?)kill.Attribute("mobId") == "curmudgeon scrapper" && (string?)kill.Attribute("count") == "3");
        Assert.Contains(kills, kill => (string?)kill.Attribute("mobId") == "silvermine sentry" && (string?)kill.Attribute("count") == "1");
        Assert.All(kills, kill => Assert.Equal("name", (string?)kill.Attribute("match")));

        string puggardText = string.Join(" ", xml.Descendants("step")
            .Where(step => step.Attribute("id")?.Value.StartsWith("04-puggards", StringComparison.Ordinal) == true)
            .Select(step => (string?)step.Element("description")));
        Assert.Contains("Cruachan Gorge", puggardText, StringComparison.Ordinal);
        Assert.Contains("Mount Collory", puggardText, StringComparison.Ordinal);
        Assert.Contains("Coruscating Mine", (string?)xml.Descendants("step").Single(step => (string?)step.Attribute("id") == "06-proof")?.Element("description"), StringComparison.Ordinal);

        XElement whisperObjective = Assert.Single(xml.Descendants("whisper-npc"));
        Assert.Equal("sympathy", (string?)whisperObjective.Attribute("phrase"));
        Assert.Contains("[sympathy]", (string?)whisperObjective.Attribute("prompt"), StringComparison.Ordinal);
        Assert.Contains(xml.Descendants("npc")
            .Where(npc => npc.Attribute("npcId")?.Value == "93103d72-a6a7-4923-846f-64a33b5cf0a9")
            .SelectMany(npc => npc.Descendants("on-interact")),
            eventElement => eventElement.Value.Contains("[sympathy]", StringComparison.Ordinal));
        Assert.Contains(xml.Descendants("on-whisper"), eventElement =>
            (string?)eventElement.Attribute("phrase") == "sympathy" && eventElement.Value.Contains("Defeat", StringComparison.Ordinal));
    }

    [Fact]
    public void QuestItemsAreDefinedDeliveredAndRemovedExactlyOncePerRoute()
    {
        XElement xml = QuestXml;
        HashSet<string> defined = xml.Element("items")!.Elements("item")
            .Select(item => (string)item.Attribute("id")!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> referenced = xml.Descendants()
            .SelectMany(element => element.Attributes("itemId"))
            .Select(attribute => attribute.Value);
        Assert.All(referenced, itemId => Assert.Contains(itemId, defined));

        var deliveries = xml.Descendants("deliver-item")
            .Select(delivery => ((string)delivery.Attribute("npcId")!, (string)delivery.Attribute("itemId")!))
            .ToArray();
        Assert.Equal(4, deliveries.Length);
        Assert.Contains(deliveries, delivery => delivery.Item1 == "93103d72-a6a7-4923-846f-64a33b5cf0a9" && delivery.Item2 == "hibernia_focus_epic_40_three_puggard_noses");
        Assert.Contains(deliveries, delivery => delivery.Item1 == "6cd0e50f-8b66-46a1-a116-03e63b47aad2" && delivery.Item2 == "hibernia_focus_epic_40_three_puggard_noses");
        Assert.Contains(deliveries, delivery => delivery.Item1 == "3e288b53-0b96-4f2f-b0e8-575a221d753f" && delivery.Item2 == "hibernia_focus_epic_40_three_scrapper_heads");

        string[] deliveredItems = deliveries.Select(delivery => delivery.Item2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string itemId in deliveredItems)
            Assert.Equal(
                deliveries.Count(delivery => string.Equals(delivery.Item2, itemId, StringComparison.OrdinalIgnoreCase)),
                xml.Descendants("on-complete").Descendants("remove-item")
                    .Count(remove => (string?)remove.Attribute("itemId") == itemId));
        Assert.Equal(1, xml.Descendants("on-complete").Descendants("remove-item")
            .Count(remove => (string?)remove.Attribute("itemId") == "hibernia_focus_epic_40_silvermine_sentry_ear"));
        Assert.Equal(
            new[]
            {
                "hibernia_focus_epic_40_three_puggard_noses",
                "hibernia_focus_epic_40_three_scrapper_heads",
                "hibernia_focus_epic_40_silvermine_sentry_ear"
            },
            xml.Element("on-abandon")!.Elements("remove-item").Select(remove => (string)remove.Attribute("itemId")!));
        Assert.All(xml.Element("on-abandon")!.Elements("remove-item"), remove => Assert.Contains((string)remove.Attribute("itemId")!, defined));
    }

    [Fact]
    public void RewardChoicesMatchArchiveClassesAndPlayerTextIsSubstantial()
    {
        XElement xml = QuestXml;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(File.ReadAllText(QuestPath), QuestPath);
        var expectedClasses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hibernia_focus_epic_40_balors_gift"] = "40",
            ["hibernia_focus_epic_40_manganese_dagger"] = "44,50",
            ["hibernia_focus_epic_40_druidic_oaken_recurve_bow"] = "50",
            ["hibernia_focus_epic_40_druidic_oaken_spear"] = "44",
            ["hibernia_focus_epic_40_blade_ward"] = "44,46",
            ["hibernia_focus_epic_40_sol_protector"] = "44",
            ["hibernia_focus_epic_40_chieftains_blade"] = "44,46,50",
            ["hibernia_focus_epic_40_fomorians_betrayal"] = "44,46",
            ["hibernia_focus_epic_40_boned_greatsword"] = "44"
        };
        Assert.Equal(9, definition.Rewards.Items.Count);
        Assert.All(definition.Rewards.Items, reward =>
        {
            Assert.True(reward.Choice);
            Assert.Equal(expectedClasses[reward.ItemId], reward.ClassName);
        });

        var expectedModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hibernia_focus_epic_40_balors_gift"] = "468",
            ["hibernia_focus_epic_40_manganese_dagger"] = "455",
            ["hibernia_focus_epic_40_druidic_oaken_recurve_bow"] = "570",
            ["hibernia_focus_epic_40_druidic_oaken_spear"] = "475",
            ["hibernia_focus_epic_40_blade_ward"] = "60",
            ["hibernia_focus_epic_40_sol_protector"] = "61",
            ["hibernia_focus_epic_40_chieftains_blade"] = "900",
            ["hibernia_focus_epic_40_fomorians_betrayal"] = "14",
            ["hibernia_focus_epic_40_boned_greatsword"] = "922"
        };
        foreach (XElement item in xml.Element("items")!.Elements("item")
                     .Where(item => expectedModels.ContainsKey((string)item.Attribute("id")!)))
        {
            string itemId = (string)item.Attribute("id")!;
            Assert.Equal(expectedModels[itemId], (string)item.Attribute("model")!);
            Assert.Equal("3", (string)item.Element("stats")!.Attribute("realm")!);
        }
        Assert.Equal("53", (string)xml.Element("items")!.Elements("item")
            .Single(item => (string)item.Attribute("id")! == "hibernia_focus_epic_40_druidic_oaken_recurve_bow")
            .Element("stats")!.Attribute("speedAbs")!);

        var authoredLines = xml.Descendants("say-to-player").Select(line => line.Value.Trim()).ToArray();
        Assert.NotEmpty(authoredLines);
        Assert.All(authoredLines, line => Assert.True(line.Length >= 400, $"NPC dialogue is only {line.Length} characters: {line}"));
        Assert.DoesNotContain(authoredLines, line => line.Contains("UUID", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("database", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PlayerGoalsIncludeRoleplayContextAndKeepTheActionExplicit()
    {
        XElement xml = QuestXml;
        var goals = xml.Descendants("goal").Select(goal => goal.Value.Trim()).ToArray();

        Assert.Equal(16, goals.Length);
        Assert.All(goals, goal =>
        {
            Assert.True(goal.Length >= 60, $"Goal is too terse: {goal}");
            Assert.True(goal.Length <= 94, $"Goal exceeds the Quest Director limit: {goal}");
            Assert.True(goal.Contains(", ", StringComparison.Ordinal) || goal.Contains("; ", StringComparison.Ordinal) ||
                goal.Contains(". ", StringComparison.Ordinal),
                $"Goal lacks roleplay context: {goal}");
        });
        Assert.Contains(goals, goal => goal.StartsWith("Defeat", StringComparison.Ordinal));
        Assert.Contains(goals, goal => goal.StartsWith("Give", StringComparison.Ordinal));
        Assert.Contains(goals, goal => goal.StartsWith("Speak", StringComparison.Ordinal));
    }
}
