using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class FeastOfTheDecadent45QuestTests
{
    private const string QuestFile = "albion-defenders-epic-45-feast-of-the-decadent-ii.quest.xml";
    private const string QuestId = "albion-defenders-epic-45-feast-of-the-decadent-ii";
    private const string Elvinia = "b489f1cd-ee47-4409-84ad-edf70e0c1cd0";
    private const string Dathmul = "60a6b1e0-1725-42fd-8ba4-9798972d1e0a";
    private const string Vera = "987f46fc-30aa-417d-81fb-7b447cf1e0c6";
    private const string Lichas = "ae85563d-683b-4a5d-a3c9-72e60fd39d72";
    private const string Arly = "726ede61-70ed-4b55-b0a2-1de11fe9867f";
    private const string Scroll = "albion_defenders_epic_45_vera_scroll";

    [Fact]
    public void PreservesIdentityEligibilityOfferAndNextChapter()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal(4, definition.Version);
        Assert.Equal("Epic - Feast of the Decadent (Level 45)", definition.Name);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Elvinia, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-48-feast-of-the-decadent-iii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-defenders-epic-43-feast-of-the-decadent-i");
        Assert.Equal(new[] { (NpcId: Elvinia, ClassName: "") }, definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
    }

    [Fact]
    public void KeepsTheVerifiedRouteAndUniqueUuidObjectivesInOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(new[] { "00-elvinia", "01-dathmul", "02-vera", "03-lichas", "04-arly" }, definition.Steps.Select(step => step.Id));

        QuestDirectorObjective elvinia = Assert.Single(definition.Steps.Single(step => step.Id == "00-elvinia").Objectives);
        Assert.Equal("interact-npc", elvinia.Type);
        Assert.Equal(Elvinia, elvinia.Target);

        QuestDirectorObjective dathmul = Assert.Single(definition.Steps.Single(step => step.Id == "01-dathmul").Objectives);
        Assert.Equal("kill", dathmul.Type);
        Assert.Equal(Dathmul, dathmul.Target);
        Assert.Equal("id", dathmul.Match);

        QuestDirectorObjective vera = Assert.Single(definition.Steps.Single(step => step.Id == "02-vera").Objectives);
        Assert.Equal("deliver-item", vera.Type);
        Assert.Equal(Vera, vera.Target);
        Assert.Equal(Scroll, vera.ItemId);
        Assert.Equal(1, vera.Count);

        QuestDirectorObjective lichas = Assert.Single(definition.Steps.Single(step => step.Id == "03-lichas").Objectives);
        Assert.Equal("kill", lichas.Type);
        Assert.Equal(Lichas, lichas.Target);
        Assert.Equal("id", lichas.Match);

        QuestDirectorObjective arly = Assert.Single(definition.Steps.Single(step => step.Id == "04-arly").Objectives);
        Assert.Equal("interact-npc", arly.Type);
        Assert.Equal(Arly, arly.Target);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Match == "name");
        Assert.Contains("Snowdonia", definition.Steps.Single(step => step.Id == "01-dathmul").Goal, StringComparison.Ordinal);
        Assert.Contains("Snowdonia", definition.Steps.Single(step => step.Id == "02-vera").Goal, StringComparison.Ordinal);
        Assert.Contains("Stonehenge Barrows", definition.Steps.Single(step => step.Id == "03-lichas").Goal, StringComparison.Ordinal);
        Assert.Contains("Castle Sauvage", definition.Steps.Single(step => step.Id == "04-arly").Goal, StringComparison.Ordinal);
        Assert.Contains("Forest Sauvage", definition.Steps.Single(step => step.Id == "04-arly").Goal, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeCompletesTheFourStepRouteAndConsumesTheScrollBeforeRewardChoice()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: _ => true);

        Assert.Equal("00-elvinia", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Elvinia)).StepCompleted);
        Assert.Equal("01-dathmul", runtime.CurrentStepId);
        QuestDirectorProgressResult dathmul = runtime.ApplyObjectiveSignal(new("kill", Dathmul));
        Assert.True(dathmul.StepCompleted);
        Assert.Contains(dathmul.Actions, action => action.Type == "give-item" && action.Value == Scroll && action.Amount == 1);
        Assert.Equal("02-vera", runtime.CurrentStepId);

        QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", Vera, ItemId: Scroll));
        Assert.True(delivery.StepCompleted);
        Assert.Contains(delivery.Actions, action => action.Type == "remove-item" && action.Value == Scroll && action.Amount == 1);
        Assert.Equal("03-lichas", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Lichas)).StepCompleted);
        Assert.Equal("04-arly", runtime.CurrentStepId);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", Arly));
        Assert.True(completion.StepCompleted);
        Assert.False(completion.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(runtime.GetRewardChoices());
    }

    [Fact]
    public void QuestItemLifecycleAndClassRewardsRemainReachable()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Items, item => item.Id == Scroll && item.Name == "Scroll for Vera Astyrian");
        Assert.Empty(definition.OnAccept);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Scroll && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "01-dathmul").OnComplete,
            action => action.Type == "give-item" && action.Value == Scroll && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "02-vera").OnComplete,
            action => action.Type == "remove-item" && action.Value == Scroll && action.Amount == 1);

        Assert.Equal(4706009088, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(new[] { "2", "10", "3", "5" }, definition.Rewards.Items.Select(item => item.ClassName));
        Assert.Equal(4, definition.Rewards.Items.Count);

        QuestDirectorItemDefinition[] rewardItems = definition.Rewards.Items
            .Select(reward => definition.Items.Single(item => item.Id == reward.ItemId))
            .ToArray();
        Assert.All(rewardItems, item =>
        {
            Assert.Equal("Glimmering_Mantle", item.TemplateId);
            Assert.Equal(57, item.Model);
            Assert.Equal(47, item.Stats!.Level);
            Assert.Equal(100, item.Stats.Quality);
            Assert.Equal(45, item.Stats.LevelRequirement);
        });
        Assert.Equal(27, rewardItems[0].Stats!.BonusLevel);
        Assert.Equal(27, rewardItems[1].Stats!.BonusLevel);
        Assert.Equal(27, rewardItems[2].Stats!.BonusLevel);
        Assert.Equal(28, rewardItems[3].Stats!.BonusLevel);
        Assert.Equal(196, rewardItems[3].Stats!.Bonus4Type);
    }

    [Fact]
    public void StructureAndPlayerFacingTextHaveNoTechnicalOrInventedObjectLanguage()
    {
        string path = FindQuestPath();
        XDocument xml = XDocument.Load(path, LoadOptions.SetLineInfo);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        string[] playerTextElements = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "say", "say-to-player", "prompt", "response" };
        IEnumerable<XElement> playerText = xml.Descendants().Where(element => playerTextElements.Contains(element.Name.LocalName));
        foreach (XElement element in playerText)
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotMatch(new Regex(@"\b(uuid|database|xml|quest director|whisper|coordinate|region id|template id)\b", RegexOptions.IgnoreCase), element.Value);
            Assert.DoesNotMatch(new Regex(@"\b(stone circle|boulder|phantom chamber|look for|inspect|follow|read)\b", RegexOptions.IgnoreCase), element.Value);
        }

        IEnumerable<XElement> spoken = xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response");
        Assert.NotEmpty(spoken);
        Assert.All(spoken, element => Assert.True(element.Value.Trim().Length >= 400,
            $"Short dialogue at line {((System.Xml.IXmlLineInfo)element).LineNumber}: {element.Value.Trim().Length} characters."));
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
