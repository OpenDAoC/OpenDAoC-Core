using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceEpic45MoonstoneTwinTests
{
    [Fact]
    public void MoonstoneTwinTwoMatchesArchiveRouteAndUsesPlayerSafeText()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string questPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-45-the-moonstone-twin-ii.quest.xml");
        XElement xml = XDocument.Load(questPath).Root!;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);

        Assert.Equal("hibernia-essence-epic-45-the-moonstone-twin-ii", definition.Id);
        Assert.Equal(5, definition.Version);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("epic-hibernia-brigit", definition.StartNpcId);
        Assert.Equal("hibernia-essence-epic-47-the-moonstone-twin-iii", definition.NextQuestId);
        Assert.Single(definition.OfferNpcs, npc => npc.NpcId == "epic-hibernia-brigit" && npc.ClassName.Length == 0);

        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Hibernia");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "48, 45, 41, 49");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "hibernia-essence-epic-43-the-moonstone-twin-i");
        Assert.Equal(
            new[] { "01-maudalin", "02-faerie", "03-darkmare", "04-brigit" },
            definition.Steps.Select(step => step.Id));

        Assert.Contains(definition.Steps[0].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "c0c5523c-edb4-4731-8a61-61c4b8a52179");
        Assert.Contains(definition.Steps[1].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-hibernia-tree-faerie");
        Assert.Contains(definition.Steps[2].Objectives, objective => objective.Type == "kill" && objective.Target == "100030839");
        Assert.Contains(definition.Steps[3].Objectives, objective => objective.Type == "deliver-item" && objective.Target == "epic-hibernia-brigit" && objective.ItemId == "e45half" && objective.Count == 1);
        Assert.DoesNotContain("Cadoc", xml.Value, StringComparison.OrdinalIgnoreCase);

        XElement halfStone = xml.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("id") == "e45half");
        Assert.Equal("Half Stone", (string?)halfStone.Attribute("name"));
        XElement darkmareCompletion = xml.Element("steps")!.Elements("step").Single(step => (string?)step.Attribute("id") == "03-darkmare").Element("on-complete")!;
        XElement brigitCompletion = xml.Element("steps")!.Elements("step").Single(step => (string?)step.Attribute("id") == "04-brigit").Element("on-complete")!;
        Assert.Single(darkmareCompletion.Elements("give-item"), action => (string?)action.Attribute("itemId") == "e45half" && (string?)action.Attribute("count") == "1");
        Assert.Single(brigitCompletion.Elements("remove-item"), action => (string?)action.Attribute("itemId") == "e45half" && (string?)action.Attribute("count") == "1");
        Assert.Single(xml.Element("on-abandon")!.Elements("remove-item"), action => (string?)action.Attribute("itemId") == "e45half" && (string?)action.Attribute("count") == "1");
        Assert.Equal(1, xml.Descendants("give-item").Count(action => (string?)action.Attribute("itemId") == "e45half"));
        Assert.Equal(2, xml.Descendants("remove-item").Count(action => (string?)action.Attribute("itemId") == "e45half"));

        Dictionary<string, string> rewardClasses = definition.Rewards.Items.ToDictionary(item => item.ItemId, item => item.ClassName, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["e45bard"] = "48",
            ["e45champ"] = "45",
            ["e45ench"] = "41",
            ["e45shade"] = "49"
        }, rewardClasses);

        foreach (QuestDirectorItemDefinition item in definition.Items.Where(item => item.Id is "e45bard" or "e45champ" or "e45ench" or "e45shade"))
        {
            Assert.Equal(114, item.Model);
            Assert.Equal(47, item.Stats!.Level);
            Assert.Equal(41, item.Stats!.ObjectType);
            Assert.Equal(24, item.Stats.ItemType);
            Assert.Equal(3, item.Stats.Realm);
            Assert.NotNull(item.Stats.Utility);
        }

        string[] nonDialogueElements = ["title", "description", "goal", "summary", "story", "message", "complete-quest", "notes"];
        foreach (XElement element in xml.Descendants().Where(element => nonDialogueElements.Contains(element.Name.LocalName, StringComparer.Ordinal)))
        {
            Assert.DoesNotContain("[", element.Value);
            Assert.DoesNotContain("]", element.Value);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("objective", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        foreach (XElement dialogue in xml.Descendants("say-to-player"))
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue is only {dialogue.Value.Length} characters: {dialogue.Value}");

        string playerFacingText = string.Join(" ", xml.Descendants()
            .Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest" or "say-to-player")
            .Select(element => element.Value));
        Assert.DoesNotContain("the stones", playerFacingText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tower", playerFacingText, StringComparison.OrdinalIgnoreCase);
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        return directory ?? throw new DirectoryNotFoundException("Could not find the epic quest directory.");
    }
}
