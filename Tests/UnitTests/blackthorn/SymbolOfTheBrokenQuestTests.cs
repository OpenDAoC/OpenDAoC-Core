using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SymbolOfTheBrokenQuestTests
{
    private const string QuestFile = "albion-academy-epic-50-symbol-of-the-broken-iv.quest.xml";
    private const string Esmond = "7a42bedb-fbcc-4b81-8a65-2ff2991be2e7";
    private const string Bechard = "Bechard";
    private const string Silcharde = "Silcharde";
    private const string Ferowl = "epic-albion-master-ferowl";
    private const string MinstrelTrainer = "9fb00784-644e-4773-924d-be327e04bdb7";
    private const string SorcererTrainer = "e0a4ea3f-d279-47ee-becf-d4e0db87256a";
    private const string WizardTrainer = "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b";
    private const string TowerArea = "7547efd5-83c9-41a5-8cc6-d69e85cd9f74";
    private const string Dagger = "albion_academy_epic_48_jeweled_ritual_dagger";

    [Fact]
    public void PreservesArchiveIdentityEligibilityAndOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-academy-epic-50-symbol-of-the-broken-iv", definition.Id);
        Assert.Equal(7, definition.Version);
        Assert.Equal("Epic - Symbol of the Broken (Level 50)", definition.Name);
        Assert.Equal(50, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Esmond, definition.StartNpcId);
        Assert.Equal(string.Empty, definition.NextQuestId);
        Assert.Equal(new[] { Esmond }, definition.OfferNpcs.Select(offer => offer.NpcId));
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" &&
            condition.Value == "albion-academy-epic-48-symbol-of-the-broken-iii");
        Assert.Equal(
            new[] { "01-esmond-return-dagger", "02-twins", "03-tower", "04-cleansing", "05-ferowl", "06-trainer-minstrel", "06-trainer-sorcerer", "06-trainer-wizard" },
            definition.Steps.Select(step => step.Id));
    }

    [Fact]
    public void EsmondReturnsTheDaggerAfterTheLevel48Handoff()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep returnsDagger = definition.Steps.Single(step => step.Id == "01-esmond-return-dagger");

        Assert.Single(returnsDagger.Conditions, condition => condition.Type == "has-item" &&
            condition.Value == Dagger && condition.Negate);
        Assert.DoesNotContain(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Dagger);

        QuestDirectorRuntimeState runtime = NewRuntime("4");
        Assert.Equal("01-esmond-return-dagger", runtime.CurrentStepId);
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", Esmond));
        Assert.True(result.StepCompleted);
        Assert.Contains(result.Actions, action => action.Type == "give-item" && action.Value == Dagger && action.Amount == 1);
        Assert.Equal("02-twins", runtime.CurrentStepId);
    }

    [Fact]
    public void SkipsEsmondWhenThePlayerStillHasTheDagger()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("has-item", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("02-twins", runtime.CurrentStepId);
    }

    [Fact]
    public void UsesRuntimeBossNamesAndVerifiedTowerTarget()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep twins = definition.Steps.Single(step => step.Id == "02-twins");
        QuestDirectorObjective tower = definition.Steps.Single(step => step.Id == "03-tower").Objectives.Single();
        QuestDirectorObjective timer = definition.Steps.Single(step => step.Id == "04-cleansing").Objectives.Single();

        Assert.Equal(new[] { Bechard, Silcharde }, twins.Objectives.Select(objective => objective.Target));
        Assert.All(twins.Objectives, objective => Assert.Equal("name", objective.Match));
        Assert.Equal("enter-area", tower.Type);
        Assert.Equal(TowerArea, tower.AreaId);
        Assert.Equal("timer", timer.Type);
        Assert.Equal("tower-cleansing", timer.Target);
        Assert.Equal(5000, timer.DurationMs);
    }

    [Theory]
    [InlineData("4", "06-trainer-minstrel", MinstrelTrainer, "Master Dubri")]
    [InlineData("8", "06-trainer-sorcerer", SorcererTrainer, "Magess Cormac")]
    [InlineData("7", "06-trainer-wizard", WizardTrainer, "Master Grundelth")]
    public void RoutesFromFerowlToTheCorrectClassTrainer(
        string classId, string trainerStepId, string trainerNpcId, string trainerName)
    {
        QuestDirectorRuntimeState runtime = AdvanceToFerowl(classId);
        QuestDirectorProgressResult ferowl = runtime.ApplyObjectiveSignal(new("interact-npc", Ferowl));

        Assert.True(ferowl.StepCompleted);
        Assert.Contains(ferowl.Actions, action => action.Type == "grant-experience" && action.Amount == 1937768448);
        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(completion.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void FollowsTheTwoWaveCleansingLifecycleAndExactCalmMessage()
    {
        QuestDirectorRuntimeState runtime = NewRuntime("4");
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Esmond)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Bechard, TargetName: Bechard)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Silcharde, TargetName: Silcharde)).StepCompleted);
        Assert.Equal("03-tower", runtime.CurrentStepId);

        QuestDirectorProgressResult area = runtime.ApplyObjectiveSignal(new("enter-area", AreaId: TowerArea));
        Assert.True(area.StepCompleted);
        Assert.Equal("04-cleansing", runtime.CurrentStepId);
        Assert.Contains(area.Actions, action => action.Type == "start-timer" && action.Target == "tower-cleansing");

        QuestDirectorProgressResult cleansing = runtime.ApplyObjectiveSignal(new("timer", "tower-cleansing", Amount: 5000));
        Assert.True(cleansing.StepCompleted);
        Assert.Equal("05-ferowl", runtime.CurrentStepId);
        Assert.Contains(cleansing.Actions, action => action.Type == "remove-item" && action.Value == Dagger && action.Amount == 1);

        XElement root = XDocument.Load(FindQuestPath()).Root!;
        Assert.Contains(root.Descendants("message"), message => message.Value == "A sense of calm settles about you!");
    }

    [Fact]
    public void RewardsRemainArmorOnlyAfterFerowlExperienceGrant()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(18, definition.Rewards.Items.Count);
        Assert.Equal(6, definition.Rewards.Items.Count(reward => reward.ClassName == "4"));
        Assert.Equal(6, definition.Rewards.Items.Count(reward => reward.ClassName == "8"));
        Assert.Equal(6, definition.Rewards.Items.Count(reward => reward.ClassName == "7"));
        Assert.Contains(definition.Items, item => item.Id == Dagger && item.Name == "Jeweled Ritual Dagger");
        Assert.Contains(definition.Items, item => item.Name == "Robe of Mental Acuity" && item.TemplateId == "SorcerorEpicVest");
        Assert.Contains(definition.Items, item => item.Name == "Bernor's Numinous Robes" && item.TemplateId == "WizardEpicVest");
    }

    [Fact]
    public void PlayerFacingTextContainsNoTechnicalMarkupAndDialogueIsSubstantial()
    {
        XElement root = XDocument.Load(FindQuestPath()).Root!;
        XElement[] dialogue = root.Descendants("say-to-player").ToArray();

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.Equal(5, dialogue.Length);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400, $"Short dialogue: {line.Value}"));
        string[] playerFacingNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };
        string playerText = string.Join(" ", root.DescendantsAndSelf()
            .Where(element => playerFacingNames.Contains(element.Name.LocalName))
            .Select(element => element.Value));
        Assert.DoesNotContain('[', playerText);
        Assert.DoesNotContain(']', playerText);
        Assert.DoesNotMatch(new Regex(@"\b(uuid|database|xml|whisper-npc|on-whisper|trigger|coordinate|region id|template id)\b", RegexOptions.IgnoreCase), playerText);
        Assert.DoesNotMatch(new Regex(@"\b\d{2,6}\s*[,/]\s*\d{2,6}\b"), playerText);
    }

    private static QuestDirectorRuntimeState AdvanceToFerowl(string classId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Esmond)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Bechard, TargetName: Bechard)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Silcharde, TargetName: Silcharde)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("enter-area", AreaId: TowerArea)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("timer", "tower-cleansing", Amount: 5000)).StepCompleted);
        Assert.Equal("05-ferowl", runtime.CurrentStepId);
        return runtime;
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
        {
            if (condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase)) return condition.Value == classId;
            return false;
        });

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
