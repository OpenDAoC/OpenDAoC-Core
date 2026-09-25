using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HiberniaEssenceEpic40IlisasTradeTests
{
    [Fact]
    public void IlisasTradeUsesVerifiedClassOffersAlternativesAndPlayerSafeText()
    {
        DirectoryInfo root = FindRepositoryRoot();
        string questPath = Path.Combine(root.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-40-ilisas-trade.quest.xml");
        XElement xml = XDocument.Load(questPath).Root!;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.Equal("hibernia-essence-epic-40-ilisas-trade", definition.Id);
        Assert.Equal(4, definition.Version);
        Assert.Equal("e2396a2e-7841-4f39-9b5a-13d5d93af84f", definition.StartNpcId);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("hibernia-essence-epic-43-the-moonstone-twin-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Hibernia");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "48, 45, 41, 49");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "hibernia-essence-epic-30-seek-the-moonstone-iv");

        Assert.Equal(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["e3ddfd06-df60-49d7-89db-aed059867903"] = "48",
            ["8691201a-2941-4afe-a4a5-b391ba6a3870"] = "45",
            ["70a2771e-e66a-4b49-b6e9-bc96c0fc93bb"] = "41",
            ["24738032-094b-409d-aa75-d4b965c31b99"] = "49"
        }, definition.OfferNpcs.ToDictionary(npc => npc.NpcId, npc => npc.ClassName, StringComparer.OrdinalIgnoreCase));

        foreach (string stepId in new[] { "02-enchanter-first", "04-enchanter-silver", "06-enchanter-text", "08-enchanter-moss", "11-enchanter-bean", "06-champion-hewer", "06-bard-trammer", "02-nightshade-boar" })
            Assert.Equal(1, definition.Steps.Single(step => step.Id == stepId).RequiredObjectives);

        AssertTargets(definition, "02-enchanter-first", "boogie man", "phaeghoul");
        AssertTargets(definition, "04-enchanter-silver", "enthralled silvier", "silvermine knocker");
        AssertTargets(definition, "06-enchanter-text", "irewood greenbark", "lesser banshee");
        AssertTargets(definition, "08-enchanter-moss", "moss monster");
        AssertTargets(definition, "11-enchanter-bean", "bean sidhe");
        AssertTargets(definition, "06-champion-hewer", "geas-bound hewer");
        AssertTargets(definition, "02-nightshade-boar", "white boar");
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-champion-rock").Objectives, objective => objective.Type == "kill" && objective.Target == "rock golem");
        Assert.Contains(definition.Steps.Single(step => step.Id == "06-bard-trammer").Objectives, objective => objective.Type == "kill" && objective.Target == "trammer");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "4460e2e9-051e-43d4-9d16-8bd6e6223698" && objective.ItemId == "e40rock");

        Assert.Equal(1233857122, definition.Rewards.Experience);
        Assert.Equal(17800, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "e40staff" && reward.ClassName == "41");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "e40great" && reward.ClassName == "45");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "e40dagger" && reward.ClassName == "49");

        foreach (string itemId in new[] { "e40hand", "e40silver", "e40globe", "e40tusk", "e40rock", "e40translation", "e40poison" })
        {
            Assert.Contains(definition.Items, item => item.Id == itemId);
            Assert.Contains(xml.Descendants("give-item"), action => (string?)action.Attribute("itemId") == itemId);
            Assert.Contains(xml.Descendants("deliver-item"), action => (string?)action.Attribute("itemId") == itemId);
            Assert.Contains(xml.Descendants("remove-item"), action => (string?)action.Attribute("itemId") == itemId);
        }

        Assert.Equal(20, definition.Items.Single(item => item.Id == "e40staff").Stats!.Bonus4);
        Assert.Equal(18, definition.Items.Single(item => item.Id == "e40staff").Stats.Bonus4Type);
        Assert.Equal(0, definition.Items.Single(item => item.Id == "e40staff").Stats.Bonus5);
        Assert.Equal(0, definition.Items.Single(item => item.Id == "e40staff").Stats.Bonus6);
        Assert.Equal(4, definition.Items.Single(item => item.Id == "e40great").Stats!.Bonus1);
        Assert.Equal(75, definition.Items.Single(item => item.Id == "e40great").Stats.Bonus1Type);

        string[] nonDialogue = ["title", "description", "goal", "summary", "story", "message", "complete-quest"];
        foreach (XElement element in xml.Descendants().Where(element => nonDialogue.Contains(element.Name.LocalName, StringComparer.Ordinal)))
        {
            Assert.DoesNotContain("[", element.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("]", element.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("objective", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("Geasbound Hewer", string.Join(" ", xml.Descendants().Where(element => nonDialogue.Contains(element.Name.LocalName, StringComparer.Ordinal)).Select(element => element.Value)), StringComparison.OrdinalIgnoreCase);
        Assert.All(xml.Descendants("say-to-player"), dialogue => Assert.True(dialogue.Value.Length >= 400, $"Dialogue is only {dialogue.Value.Length} characters."));
    }

    private static void AssertTargets(QuestDirectorDefinition definition, string stepId, params string[] targets)
    {
        QuestDirectorStep step = definition.Steps.Single(candidate => candidate.Id == stepId);
        Assert.Equal(targets.OrderBy(target => target), step.Objectives.Where(objective => objective.Type == "kill").Select(objective => objective.Target).OrderBy(target => target));
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        return directory ?? throw new DirectoryNotFoundException("Could not find the epic quest directory.");
    }
}
