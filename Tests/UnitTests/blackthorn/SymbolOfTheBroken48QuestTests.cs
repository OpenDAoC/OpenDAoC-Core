using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SymbolOfTheBroken48QuestTests
{
    private const string QuestFile = "albion-academy-epic-48-symbol-of-the-broken-iii.quest.xml";
    private const string Minstrel = "9fb00784-644e-4773-924d-be327e04bdb7";
    private const string Sorcerer = "e0a4ea3f-d279-47ee-becf-d4e0db87256a";
    private const string Wizard = "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b";
    private const string Axton = "f0cb399d-06dc-4c83-93a4-e9fee8b4574b";
    private const string Cirfans = "b83a22a5-1164-4692-b538-93751144fc5b";
    private const string KingsWight = "3fd86c4d-0297-4161-a30f-210b63d37cdf";
    private const string Halsey = "38f2eb44-bd21-4760-ab03-cfb084423172";
    private const string Esmond = "7a42bedb-fbcc-4b81-8a65-2ff2991be2e7";
    private const string Heart = "albion_academy_epic_48_cirfans_heart";
    private const string Skull = "albion_academy_epic_48_kings_wight_skull";
    private const string UnawakenedDagger = "albion_academy_epic_48_unawakened_ritual_dagger";
    private const string Dagger = "albion_academy_epic_48_jeweled_ritual_dagger";

    [Fact]
    public void PreservesIdentityEligibilityClassOffersAndNextQuest()
    {
        QuestDirectorDefinition definition = LoadDefinition();

        Assert.Equal("albion-academy-epic-48-symbol-of-the-broken-iii", definition.Id);
        Assert.Equal("Epic - Symbol of the Broken (Level 48)", definition.Name);
        Assert.Equal(48, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Minstrel, definition.StartNpcId);
        Assert.Equal("albion-academy-epic-50-symbol-of-the-broken-iv", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-45-symbol-of-the-broken-ii");
        Assert.Equal(
            new[] { (NpcId: Minstrel, ClassName: "4"), (NpcId: Sorcerer, ClassName: "8"), (NpcId: Wizard, ClassName: "7") },
            definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
    }

    [Theory]
    [InlineData("4", "01-minstrel-trainer", Minstrel, "Master Dubri")]
    [InlineData("8", "02-sorcerer-trainer", Sorcerer, "Magess Cormac")]
    [InlineData("7", "03-wizard-trainer", Wizard, "Master Grundelth")]
    public void RuntimeSelectsOnlyTheMatchingTrainerBranch(string classId, string expectedStepId, string trainerId, string trainerName)
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorRuntimeState runtime = NewRuntime(classId, 49);

        Assert.Equal(expectedStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, runtime.CurrentStep.Goal, StringComparison.Ordinal);

        foreach (string otherTrainer in new[] { Minstrel, Sorcerer, Wizard }.Where(id => id != trainerId))
            Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", otherTrainer)).Matched);

        QuestDirectorProgressResult trainerResult = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(trainerResult.StepCompleted);
        Assert.Equal("04-axton", runtime.CurrentStepId);
        Assert.Equal(Axton, runtime.CurrentStep.Objectives.Single().Target);
    }

    [Fact]
    public void UsesUniqueNamedMobIdsAndCompletesTheArchiveRouteInOrder()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        QuestDirectorObjective cirfansObjective = definition.Steps.Single(step => step.Id == "05-cirfans").Objectives.Single();
        QuestDirectorObjective wightObjective = definition.Steps.Single(step => step.Id == "07-wight").Objectives.Single();

        Assert.Equal("kill", cirfansObjective.Type);
        Assert.Equal(Cirfans, cirfansObjective.Target);
        Assert.Equal("id", cirfansObjective.Match);
        Assert.Equal("kill", wightObjective.Type);
        Assert.Equal(KingsWight, wightObjective.Target);
        Assert.Equal("id", wightObjective.Match);

        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "4" ||
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "50");
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Minstrel)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Axton)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Cirfans)).StepCompleted);
        Assert.Equal("06-heart", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", Axton, ItemId: Heart)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", KingsWight)).StepCompleted);
        Assert.Equal("08-skull", runtime.CurrentStepId);

        QuestDirectorProgressResult skull = runtime.ApplyObjectiveSignal(new("deliver-item", Axton, ItemId: Skull));
        Assert.True(skull.StepCompleted);
        Assert.Contains(skull.Actions, action => action.Type == "grant-experience" && action.Amount == 800000000);
        Assert.Equal("09-halsey", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", Halsey, ItemId: UnawakenedDagger)).StepCompleted);
        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("deliver-item", Esmond, ItemId: Dagger));
        Assert.True(final.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(runtime.GetRewardChoices());
        Assert.Equal(1335048960, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Empty(definition.Rewards.Items);
    }

    [Fact]
    public void QuestItemsHaveReachableAcquisitionDeliveryAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = LoadDefinition();
        string[] itemIds = { Heart, Skull, UnawakenedDagger, Dagger };

        foreach (string itemId in itemIds)
        {
            Assert.Contains(definition.Items, item => item.Id == itemId);
            Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1);
        }

        Assert.Contains(definition.Steps.Single(step => step.Id == "05-cirfans").OnComplete, action => action.Type == "give-item" && action.Value == Heart);
        Assert.Contains(definition.Steps.Single(step => step.Id == "06-heart").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Axton && objective.ItemId == Heart);
        Assert.Contains(definition.Steps.Single(step => step.Id == "07-wight").OnComplete, action => action.Type == "give-item" && action.Value == Skull);
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-skull").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Axton && objective.ItemId == Skull);
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-skull").OnComplete, action => action.Type == "give-item" && action.Value == UnawakenedDagger);
        Assert.Contains(definition.Steps.Single(step => step.Id == "09-halsey").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Halsey && objective.ItemId == UnawakenedDagger);
        Assert.Contains(definition.Steps.Single(step => step.Id == "09-halsey").OnComplete, action => action.Type == "give-item" && action.Value == Dagger);
        Assert.Contains(definition.Steps.Single(step => step.Id == "10-esmond-handoff").Objectives, objective => objective.Type == "deliver-item" && objective.Target == Esmond && objective.ItemId == Dagger);
    }

    [Fact]
    public void PlayerFacingTextAndDialogueMeetTheEpicContract()
    {
        string path = FindQuestPath();
        XElement root = XDocument.Load(path).Root!;
        XElement[] dialogue = root.Descendants("say-to-player").ToArray();

        Assert.NotEmpty(dialogue);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400, $"Short dialogue at line {((IXmlLineInfo)line).LineNumber}."));

        string[] playerFacingNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };
        string playerText = string.Join(" ", root.DescendantsAndSelf().Where(element => playerFacingNames.Contains(element.Name.LocalName)).Select(element => element.Value));
        Assert.DoesNotContain('[', playerText);
        Assert.DoesNotContain(']', playerText);
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\b(uuid|database|xml|whisper-npc|on-whisper|trigger|coordinate|region id|template id)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase), playerText);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId, int level)
    {
        QuestDirectorDefinition definition = LoadDefinition();
        return new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId ||
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == level.ToString());
    }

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
