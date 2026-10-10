using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class FeastOfTheDecadent48QuestTests
{
    private const string QuestFile = "albion-defenders-epic-48-feast-of-the-decadent-iii.quest.xml";
    private const string QuestId = "albion-defenders-epic-48-feast-of-the-decadent-iii";
    private const string PreviousQuestId = "albion-defenders-epic-45-feast-of-the-decadent-ii";
    private const string NextQuestId = "albion-defenders-epic-50-feast-of-the-decadent-iv";
    private const string Arly = "726ede61-70ed-4b55-b0a2-1de11fe9867f";
    private const string Vera = "987f46fc-30aa-417d-81fb-7b447cf1e0c6";
    private const string Soulfear = "9e8072c6-469a-4e8c-9874-268403aef058";
    private const string Lidmann = "38f2eb44-bd21-4760-ab03-cfb084423172";
    private const string ArmsmanTrainer = "72e7471e-7230-4822-a39d-b03310062461";
    private const string FriarTrainer = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string ScoutTrainer = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string TheurgistTrainer = "8ab29ec3-03a4-4618-ae33-d2ad0b20ba5f";
    private const string Hide = "albion_defenders_epic_48_enraged_hide";
    private const string Scrolls = "albion_defenders_epic_48_scrolls_fate";

    [Fact]
    public void PreservesIdentityEligibilityOfferAndNextChapter()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Feast of the Decadent (Level 48)", definition.Name);
        Assert.Equal(48, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Arly, definition.StartNpcId);
        Assert.Equal(NextQuestId, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == PreviousQuestId);
        Assert.Equal(new[] { (NpcId: Arly, ClassName: "") }, definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
    }

    [Fact]
    public void KeepsTheArchiveOrderAndUsesOneNameMatchedEnragedBwcaObjective()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal(
            new[] { "01-arly", "02-bwca", "03-hide", "04-vera", "05-soulfear", "06-armsman", "06-friar", "06-scout", "06-theurgist", "07-lidmann" },
            definition.Steps.Select(step => step.Id));

        QuestDirectorObjective bwca = Assert.Single(definition.Steps.Single(step => step.Id == "02-bwca").Objectives);
        Assert.Equal("kill", bwca.Type);
        Assert.Equal("enraged bwca", bwca.Target);
        Assert.Equal("name", bwca.Match);
        Assert.Equal(1, bwca.Count);
        QuestDirectorObjective soulfear = Assert.Single(
            definition.Steps.SelectMany(step => step.Objectives),
            objective => objective.Type == "kill" && objective.Target == Soulfear);
        Assert.Equal("id", soulfear.Match);
    }

    [Theory]
    [InlineData("2", "06-armsman", ArmsmanTrainer, "Captain Alphin", "Armsman")]
    [InlineData("10", "06-friar", FriarTrainer, "Brother Ethelbald", "Friar")]
    [InlineData("3", "06-scout", ScoutTrainer, "Lieutenant Kaherdin", "Scout")]
    [InlineData("5", "06-theurgist", TheurgistTrainer, "Master Cear", "Theurgist")]
    public void RuntimeSelectsOnlyTheMatchingTrainerBranch(string classId, string trainerStepId, string trainerNpcId, string trainerName, string className)
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);

        Assert.Equal("01-arly", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Arly)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "spawn", TargetName: "enraged bwca")).StepCompleted);
        Assert.Contains(runtime.ApplyObjectiveSignal(new("deliver-item", Arly, ItemId: Hide)).Actions, action => action.Type == "remove-item" && action.Value == Hide);
        Assert.Equal("04-vera", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Vera)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Soulfear)).StepCompleted);
        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        Assert.Contains(className, runtime.CurrentStep.Goal, StringComparison.Ordinal);

        foreach (string otherTrainer in new[] { ArmsmanTrainer, FriarTrainer, ScoutTrainer, TheurgistTrainer }.Where(id => id != trainerNpcId))
            Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", otherTrainer, ItemId: Scrolls)).Matched);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("deliver-item", trainerNpcId, ItemId: Scrolls));
        Assert.True(trainer.StepCompleted);
        Assert.Contains(trainer.Actions, action => action.Type == "remove-item" && action.Value == Scrolls);
        Assert.Contains(trainer.Actions, action => action.Type == "give-item" && action.Value == Scrolls);
        Assert.Equal("07-lidmann", runtime.CurrentStepId);
        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("deliver-item", Lidmann, ItemId: Scrolls));
        Assert.True(final.StepCompleted);
        Assert.False(final.QuestCompleted);
        Assert.Contains(final.Actions, action => action.Type == "complete-quest");
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(runtime.GetRewardChoices());
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.True(runtime.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
    }

    [Fact]
    public void QuestItemsHaveReachableAcquisitionDeliveryReturnAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        foreach (string itemId in new[] { Hide, Scrolls })
        {
            Assert.Contains(definition.Items, item => item.Id == itemId);
            Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1);
        }

        Assert.Single(definition.Steps.Single(step => step.Id == "02-bwca").OnComplete, action => action.Type == "give-item" && action.Value == Hide);
        Assert.Contains(definition.Steps.Single(step => step.Id == "03-hide").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Arly && objective.ItemId == Hide);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-hide").OnComplete, action => action.Type == "remove-item" && action.Value == Hide);
        Assert.Single(definition.Steps.Single(step => step.Id == "05-soulfear").OnComplete, action => action.Type == "give-item" && action.Value == Scrolls);

        foreach (string trainer in new[] { ArmsmanTrainer, FriarTrainer, ScoutTrainer, TheurgistTrainer })
        {
            QuestDirectorStep step = definition.Steps.Single(candidate => candidate.Objectives.Any(objective => objective.Type == "deliver-item" && objective.Target == trainer));
            Assert.Contains(step.OnComplete, action => action.Type == "remove-item" && action.Value == Scrolls);
            Assert.Contains(step.OnComplete, action => action.Type == "give-item" && action.Value == Scrolls);
        }

        Assert.Contains(definition.Steps.Single(step => step.Id == "07-lidmann").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Lidmann && objective.ItemId == Scrolls);
        Assert.Contains(definition.Steps.Single(step => step.Id == "07-lidmann").OnComplete, action => action.Type == "remove-item" && action.Value == Scrolls);
        Assert.Empty(definition.Rewards.Items);
        Assert.Equal(2906652672, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Fact]
    public void HasNoEpicStructureErrorsTechnicalPlayerTextOrShortDialogue()
    {
        string path = FindQuestPath();
        XDocument xml = XDocument.Load(path, LoadOptions.SetLineInfo);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        string[] playerFacingNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };
        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => playerFacingNames.Contains(element.Name.LocalName)))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\b(uuid|database|xml|whisper-npc|on-whisper|trigger|coordinate|region id|template id|Gwarwyn's Exile|Alderley Edge North|tower)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase), text.Value);
        }

        Assert.NotEmpty(xml.Descendants("say-to-player"));
        Assert.All(xml.Descendants("say-to-player"), dialogue => Assert.True(dialogue.Value.Length >= 400, $"Short dialogue at line {((System.Xml.IXmlLineInfo)dialogue).LineNumber}: {dialogue.Value.Length} characters."));
    }

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId ||
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "48");

    private static QuestDirectorDefinition LoadDefinition() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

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
