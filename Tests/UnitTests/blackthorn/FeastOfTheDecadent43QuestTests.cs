using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class FeastOfTheDecadent43QuestTests
{
    private const string QuestFile = "albion-defenders-epic-43-feast-of-the-decadent-i.quest.xml";
    private const string NextQuestFile = "albion-defenders-epic-45-feast-of-the-decadent-ii.quest.xml";
    private const string Alphin = "72e7471e-7230-4822-a39d-b03310062461";
    private const string Ethelbald = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string Kaherdin = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string Cear = "8ab29ec3-03a4-4618-ae33-d2ad0b20ba5f";
    private const string Arly = "726ede61-70ed-4b55-b0a2-1de11fe9867f";
    private const string Caelin = "7cfdce19-7740-45a9-abc8-679fc4b8b273";
    private const string Elvinia = "b489f1cd-ee47-4409-84ad-edf70e0c1cd0";
    private const string Hide = "albion_defenders_epic_43_bwca_hide";
    private const string Brew = "albion_defenders_epic_43_elven_brew";

    [Fact]
    public void DefinitionMatchesArchiveIdentityEligibilityAndQuestChain()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-defenders-epic-43-feast-of-the-decadent-i", definition.Id);
        Assert.Equal("Epic - Feast of the Decadent (Level 43)", definition.Name);
        Assert.Equal(3, definition.Version);
        Assert.Equal(43, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Alphin, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-45-feast-of-the-decadent-ii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-defenders-epic-40-the-craft-of-retribution");
        Assert.Equal(2_956_179_840, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);

        Assert.Equal(
            new[] { Alphin, Ethelbald, Kaherdin, Cear },
            definition.OfferNpcs.Select(offer => offer.NpcId));
        Assert.Equal(
            new[] { "2", "10", "3", "5" },
            definition.OfferNpcs.Select(offer => offer.ClassName));
        Assert.Equal(
            new[]
            {
                "00-class-trainer-armsman", "00-class-trainer-friar", "00-class-trainer-scout", "00-class-trainer-theurgist",
                "01-arly", "02-bwca", "03-caelin", "04-elvinia", "05-ranger", "06-vision"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(Path.Combine(Path.GetDirectoryName(QuestPath())!, NextQuestFile));
        Assert.Equal(Elvinia, next.StartNpcId);
        Assert.Equal(45, next.MinLevel);
        Assert.Contains(next.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == definition.Id);
    }

    [Theory]
    [InlineData("2", "00-class-trainer-armsman", Alphin, "Speak with Captain Alphin, your Armsman trainer, in the City of Camelot.")]
    [InlineData("10", "00-class-trainer-friar", Ethelbald, "Speak with Brother Ethelbald, your Friar trainer, in the City of Camelot.")]
    [InlineData("3", "00-class-trainer-scout", Kaherdin, "Speak with Lieutenant Kaherdin, your Scout trainer, in the City of Camelot.")]
    [InlineData("5", "00-class-trainer-theurgist", Cear, "Speak with Master Cear, your Theurgist trainer, in the City of Camelot.")]
    public void RuntimeSelectsOnlyTheMatchingClassTrainerAndContinuesToSharedRoute(
        string classId, string trainerStepId, string trainerNpcId, string trainerGoal)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Equal(trainerGoal, runtime.CurrentStep.Goal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId == Alphin ? Ethelbald : Alphin)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).StepCompleted);
        Assert.Equal("01-arly", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Arly)).StepCompleted);
        Assert.Equal("02-bwca", runtime.CurrentStepId);
    }

    [Fact]
    public void UsesSingleNameMatchedObjectivesForBothNormalMobRoutes()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorObjective bwca = Assert.Single(definition.Steps.Single(step => step.Id == "02-bwca").Objectives);
        QuestDirectorObjective ranger = Assert.Single(definition.Steps.Single(step => step.Id == "05-ranger").Objectives);

        Assert.Equal("kill", bwca.Type);
        Assert.Equal("angry bwca", bwca.Target);
        Assert.Equal("name", bwca.Match);
        Assert.Equal("kill", ranger.Type);
        Assert.Equal("tylwyth teg ranger", ranger.Target);
        Assert.Equal("name", ranger.Match);
        Assert.Contains("Defeat", definition.Steps.Single(step => step.Id == "02-bwca").Goal, StringComparison.Ordinal);
        Assert.Contains("Defeat", definition.Steps.Single(step => step.Id == "05-ranger").Goal, StringComparison.Ordinal);

        QuestDirectorRuntimeState runtime = NewRuntime("2");
        runtime.ApplyObjectiveSignal(new("interact-npc", Alphin));
        runtime.ApplyObjectiveSignal(new("interact-npc", Arly));
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "ordinary-bwca", TargetName: "bwca")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "pennine-angry-bwca", TargetName: "angry bwca")).StepCompleted);
        Assert.Equal("03-caelin", runtime.CurrentStepId);
    }

    [Fact]
    public void FollowsItemHandoffsAndConsumesOnlyQuestOwnedItems()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime("2");

        runtime.ApplyObjectiveSignal(new("interact-npc", Alphin));
        runtime.ApplyObjectiveSignal(new("interact-npc", Arly));
        QuestDirectorProgressResult hide = runtime.ApplyObjectiveSignal(new("kill", "angry-bwca", TargetName: "angry bwca"));
        Assert.Contains(hide.Actions, action => action.Type == "give-item" && action.Value == Hide && action.Amount == 1);
        Assert.Equal("03-caelin", runtime.CurrentStepId);

        QuestDirectorProgressResult caelin = runtime.ApplyObjectiveSignal(new("deliver-item", Caelin, ItemId: Hide));
        Assert.True(caelin.StepCompleted);
        Assert.Contains(caelin.Actions, action => action.Type == "remove-item" && action.Value == Hide && action.Amount == 1);
        Assert.Contains(caelin.Actions, action => action.Type == "give-item" && action.Value == Hide && action.Amount == 1);
        Assert.Equal("04-elvinia", runtime.CurrentStepId);

        QuestDirectorProgressResult elviniaHide = runtime.ApplyObjectiveSignal(new("deliver-item", Elvinia, ItemId: Hide));
        Assert.True(elviniaHide.StepCompleted);
        Assert.Contains(elviniaHide.Actions, action => action.Type == "remove-item" && action.Value == Hide && action.Amount == 1);
        Assert.Equal("05-ranger", runtime.CurrentStepId);

        QuestDirectorProgressResult brew = runtime.ApplyObjectiveSignal(new("kill", "snowdonia-ranger", TargetName: "Tylwyth Teg ranger"));
        Assert.True(brew.StepCompleted);
        Assert.Contains(brew.Actions, action => action.Type == "give-item" && action.Value == Brew && action.Amount == 1);
        Assert.Equal("06-vision", runtime.CurrentStepId);

        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("deliver-item", Elvinia, ItemId: Brew));
        Assert.True(final.StepCompleted);
        Assert.Contains(final.Actions, action => action.Type == "remove-item" && action.Value == Brew && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        Assert.Equal(2, definition.OnAbandon.Count(action => action.Type == "remove-item"));
        Assert.All(definition.OnAbandon, action => Assert.Contains(action.Value, new[] { Hide, Brew }));
        Assert.DoesNotContain(definition.OnCompleteActionsForTests(), action => action.Type == "remove-item" && action.Value.Contains("ring", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RewardsPreserveArchiveClassMappingAndStats()
    {
        QuestDirectorDefinition definition = Load();
        var expected = new Dictionary<string, (string ClassId, double Utility)>(StringComparer.OrdinalIgnoreCase)
        {
            ["albion_defenders_epic_43_ring_stalwart"] = ("2", 44.00),
            ["albion_defenders_epic_43_ring_prayers"] = ("10", 49.00),
            ["albion_defenders_epic_43_ring_vigilant"] = ("3", 44.00),
            ["albion_defenders_epic_43_ring_shielding"] = ("5", 57.00)
        };

        foreach (QuestDirectorRewardItem reward in definition.Rewards.Items)
        {
            Assert.True(expected.TryGetValue(reward.ItemId, out var expectedReward));
            Assert.Equal(expectedReward.ClassId, reward.ClassName);
            QuestDirectorItemDefinition item = definition.Items.Single(candidate => candidate.Id == reward.ItemId);
            Assert.Equal("ringofarawn", item.TemplateId);
            Assert.Equal(45, item.Stats!.Level);
            Assert.Equal(100, item.Stats.Quality);
            Assert.Equal(41, item.Stats.ObjectType);
            Assert.Equal(35, item.Stats.ItemType);
            Assert.Equal(2, item.Stats.Weight);
            Assert.Equal(1, item.Stats.Realm);
            Assert.Equal(expectedReward.Utility, item.Stats.Utility);
            Assert.Equal(27, item.Stats.BonusLevel);
            Assert.Equal(43, item.Stats.LevelRequirement);
        }
    }

    [Fact]
    public void PlayerFacingTextAndStructureMeetQuestDirectorContracts()
    {
        XElement root = XDocument.Load(QuestPath()).Root!;
        XElement[] dialogue = root.Descendants("say-to-player").ToArray();

        Assert.Equal(8, dialogue.Length);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400, $"Dialogue was {line.Value.Length} characters."));
        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.DoesNotContain("Corrigan Wood", root.Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fires", root.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(root.Descendants("dialog_choice_to_npc"));

        string nonPopupText = string.Join(" ", root.DescendantsAndSelf()
            .Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest")
            .Select(element => element.Value));
        Assert.DoesNotContain('[', nonPopupText);
        Assert.DoesNotContain(']', nonPopupText);
        Assert.DoesNotContain("npcId", nonPopupText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("whisper", nonPopupText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", nonPopupText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Give the Bottle of Elven Brew to Elvinia Dareal at Caer Witrin in Avalon Marsh.",
            root.Descendants("step").Single(step => (string?)step.Attribute("id") == "06-vision").Element("goal")!.Value);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath());

    private static string QuestPath()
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

file static class FeastOfTheDecadent43TestExtensions
{
    public static IEnumerable<QuestDirectorAction> OnCompleteActionsForTests(this QuestDirectorDefinition definition) =>
        definition.Steps.SelectMany(step => step.OnComplete);
}
