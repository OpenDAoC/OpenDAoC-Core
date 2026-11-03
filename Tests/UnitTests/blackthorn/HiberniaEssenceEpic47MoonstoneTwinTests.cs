using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceEpic47MoonstoneTwinTests
{
    [Fact]
    public void MoonstoneTwinThreeMatchesArchiveRouteAndPlayerFacingContract()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string questPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-47-the-moonstone-twin-iii.quest.xml");
        string nextQuestPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-50-the-moonstone-twin-iv.quest.xml");
        string queenPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-faerie-queen.npc.xml");
        XElement xml = XDocument.Load(questPath).Root!;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(nextQuestPath);
        NpcDirectorDefinition queen = NpcDirectorXmlLoader.LoadFile(queenPath);

        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(xml),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.Equal("hibernia-essence-epic-47-the-moonstone-twin-iii", definition.Id);
        Assert.Equal(4, definition.Version);
        Assert.Equal(47, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("epic-hibernia-brigit", definition.StartNpcId);
        Assert.Equal("hibernia-essence-epic-50-the-moonstone-twin-iv", definition.NextQuestId);
        Assert.Equal("100030790", queen.Id);
        Assert.Equal("Faerie Queen", queen.Name);
        Assert.Equal(57, queen.Level);
        Assert.Equal(387, queen.Model);
        Assert.Equal(-1, queen.RespawnInterval);
        Assert.Null(queen.Spawn);
        Assert.Single(definition.OfferNpcs, npc => npc.NpcId == "epic-hibernia-brigit" && npc.ClassName.Length == 0);

        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Hibernia");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "48, 45, 41, 49");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "hibernia-essence-epic-45-the-moonstone-twin-ii");
        Assert.Equal(
            new[] { "01-robena", "02-rioldna", "03-ceri", "04-maids", "04-queen", "05-ceri-return" },
            definition.Steps.Select(step => step.Id));

        Assert.Contains(definition.Steps[0].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-hibernia-brigit");
        Assert.Contains(definition.Steps[1].Objectives, objective => objective.Type == "kill" && objective.Target == "596a422f-57d4-4290-9c23-8cb24dbcae0f");
        Assert.Contains(definition.Steps[2].Objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "apparition");
        Assert.Contains(definition.Steps[2].Objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "Faerie Queen");
        Assert.Equal(2, definition.Steps[2].RequiredObjectives);
        Assert.Contains(definition.Steps[3].Objectives, objective => objective.Type == "kill" && objective.Target == "Queen's Maid" && objective.Match == "name" && objective.Count == 3);
        QuestDirectorAction spawnQueen = Assert.Single(definition.Steps[3].OnComplete, action => action.Type == "spawn-npc-director" && action.Target == "100030790");
        Assert.NotNull(spawnQueen.Spawn);
        Assert.Equal((ushort)241, spawnQueen.Spawn.RegionId);
        Assert.Equal(503560, spawnQueen.Spawn.X);
        Assert.Equal(508922, spawnQueen.Spawn.Y);
        Assert.Equal(4759, spawnQueen.Spawn.Z);
        Assert.Equal((ushort)3634, spawnQueen.Spawn.Heading);
        Assert.Equal(0, spawnQueen.SpawnRadius);
        Assert.Contains(definition.Steps[4].Objectives, objective => objective.Type == "kill" && objective.Target == "100030790");
        Assert.Equal(2, definition.Steps[5].RequiredObjectives);
        Assert.Contains(definition.Steps[5].Objectives, objective => objective.Type == "deliver-item" && objective.Target == "4178cef0-0559-4820-b3e2-022c5b4f2a4a" && objective.ItemId == "e47rioldna");
        Assert.Contains(definition.Steps[5].Objectives, objective => objective.Type == "deliver-item" && objective.Target == "4178cef0-0559-4820-b3e2-022c5b4f2a4a" && objective.ItemId == "e47queen");
        Assert.Contains(definition.Steps[5].OnComplete, action => action.Type == "complete-quest");

        XElement[] nonDialogue = xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest" or "notes").ToArray();
        foreach (XElement element in nonDialogue)
        {
            Assert.DoesNotContain("[", element.Value);
            Assert.DoesNotContain("]", element.Value);
            Assert.DoesNotContain("whisper-npc", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("on-whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("44.2k", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("52.4k", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        foreach (XElement dialogue in xml.Descendants("say-to-player"))
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue is only {dialogue.Value.Length} characters: {dialogue.Value}");

        foreach (XElement objective in xml.Descendants("whisper-npc"))
        {
            string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
            string prompt = (string?)objective.Attribute("prompt") ?? string.Empty;
            Assert.True(prompt.Length >= 400, $"Whisper prompt is only {prompt.Length} characters: {prompt}");
            Assert.Contains($"[{phrase}]", prompt, StringComparison.Ordinal);
        }

        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Empty(definition.Rewards.Items);
        Assert.Equal(6, nextQuest.Version);
        Assert.DoesNotContain(nextQuest.Eligibility, condition => condition.Type == "has-item" && condition.Value is "e47rioldna" or "e47queen");
        Assert.Equal(2, nextQuest.Steps[3].Objectives.Count);
        Assert.DoesNotContain(nextQuest.Steps[3].Objectives, objective => objective.ItemId is "e47rioldna" or "e47queen");

        Dictionary<string, string> itemDescriptions = xml.Element("items")!.Elements("item")
            .ToDictionary(item => (string?)item.Attribute("id") ?? string.Empty, item => (string?)item.Attribute("description") ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        Assert.All(itemDescriptions.Values, Assert.NotEmpty);
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        return directory ?? throw new DirectoryNotFoundException("Could not find the epic quest directory.");
    }
}
