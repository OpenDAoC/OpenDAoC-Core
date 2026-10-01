using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class BarbaricTalesQuestTests
{
    private const string QuestFile = "albion-defenders-epic-15-barbaric-tales.quest.xml";
    private const string Nimue = "99992215";
    private const string Verin = "6e89201e-efe8-4d86-91b3-5cdbd67ddd2d";
    private const string Ulfwag = "32b59208-a0c6-4be6-b1a3-ca9e6fc17461";
    private const string Grilk = "f78934ae-5fee-4a58-9679-143440c516be";
    private const string UlfwagTome = "albion_defenders_epic_15_ulfwag_tome";
    private const string GrilkTome = "albion_defenders_epic_15_grilk_tome";

    [Fact]
    public void PreservesArchiveIdentityEligibilityAndLiveOpeningRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-defenders-epic-15-barbaric-tales", definition.Id);
        Assert.Equal(8, definition.Version);
        Assert.Equal("Epic - Barbaric Tales", definition.Name);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Nimue, definition.StartNpcId);
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(string.Empty, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-active" &&
            condition.Value == "albion-defenders-epic-15-legend-of-the-lake-i");
        Assert.Equal(
            new[]
            {
                "ask-sir-verin", "recover-ulfwags-tome", "recover-grilks-tome",
                "return-tomes-to-verin", "return-to-lady-nimue"
            },
            definition.Steps.Select(step => step.Id));
        Assert.DoesNotContain(definition.Steps, step => step.Goal.Contains("trainer", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UsesExactLiveNpcIdsAndUniqueNamedMobObjectives()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorObjective whisper = definition.Steps[0].Objectives.Single();
        Assert.Equal("whisper-npc", whisper.Type);
        Assert.Equal(Verin, whisper.Target);
        Assert.Equal("barbarians", whisper.Phrase);

        QuestDirectorObjective ulfwagKill = definition.Steps.Single(step => step.Id == "recover-ulfwags-tome").Objectives.Single();
        QuestDirectorObjective grilkKill = definition.Steps.Single(step => step.Id == "recover-grilks-tome").Objectives.Single();
        Assert.Equal("kill", ulfwagKill.Type);
        Assert.Equal(Ulfwag, ulfwagKill.Target);
        Assert.Equal("id", ulfwagKill.Match);
        Assert.Equal("kill", grilkKill.Type);
        Assert.Equal(Grilk, grilkKill.Target);
        Assert.Equal("id", grilkKill.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Match == "name");

        QuestDirectorStep deliveryStep = definition.Steps.Single(step => step.Id == "return-tomes-to-verin");
        Assert.Equal(2, deliveryStep.RequiredObjectives);
        Assert.Equal(2, deliveryStep.Objectives.Count);
        Assert.All(deliveryStep.Objectives, objective =>
        {
            Assert.Equal("deliver-item", objective.Type);
            Assert.Equal(Verin, objective.Target);
        });
        Assert.Equal(Nimue, definition.Steps.Single(step => step.Id == "return-to-lady-nimue").Objectives.Single().Target);
    }

    [Fact]
    public void RuntimeFollowsLadyVerinTwoTomeAndReturnOrder()
    {
        QuestDirectorRuntimeState runtime = new(Load());

        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Verin, Phrase: "barbariens")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Verin, Phrase: "barbarians")).StepCompleted);
        Assert.Equal("recover-ulfwags-tome", runtime.CurrentStepId);

        QuestDirectorProgressResult ulfwag = runtime.ApplyObjectiveSignal(new("kill", Ulfwag));
        Assert.True(ulfwag.StepCompleted);
        Assert.Contains(ulfwag.Actions, action => action.Type == "give-item" && action.Value == UlfwagTome && action.Amount == 1);
        Assert.Equal("recover-grilks-tome", runtime.CurrentStepId);

        QuestDirectorProgressResult grilk = runtime.ApplyObjectiveSignal(new("kill", Grilk));
        Assert.True(grilk.StepCompleted);
        Assert.Contains(grilk.Actions, action => action.Type == "give-item" && action.Value == GrilkTome && action.Amount == 1);
        Assert.Equal("return-tomes-to-verin", runtime.CurrentStepId);

        QuestDirectorProgressResult firstDelivery = runtime.ApplyObjectiveSignal(new("deliver-item", Verin, ItemId: GrilkTome));
        Assert.True(firstDelivery.Matched);
        Assert.True(firstDelivery.ObjectiveCompleted);
        Assert.False(firstDelivery.StepCompleted);
        Assert.Equal("return-tomes-to-verin", runtime.CurrentStepId);

        QuestDirectorProgressResult secondDelivery = runtime.ApplyObjectiveSignal(new("deliver-item", Verin, ItemId: UlfwagTome));
        Assert.True(secondDelivery.StepCompleted);
        Assert.Contains(secondDelivery.Actions, action => action.Type == "remove-item" && action.Value == UlfwagTome && action.Amount == 1);
        Assert.Contains(secondDelivery.Actions, action => action.Type == "remove-item" && action.Value == GrilkTome && action.Amount == 1);
        Assert.Equal("return-to-lady-nimue", runtime.CurrentStepId);

        QuestDirectorProgressResult returnToNimue = runtime.ApplyObjectiveSignal(new("interact-npc", Nimue));
        Assert.True(returnToNimue.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void QuestItemsHaveReachableAcquisitionDeliveryAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Items, item => item.Id == UlfwagTome && item.Name == "Ulfwag's Goblin Tome" && item.Model == 499);
        Assert.Contains(definition.Items, item => item.Id == GrilkTome && item.Name == "Grilk's Goblin Tome" && item.Model == 499);
        Assert.Single(definition.Steps.Single(step => step.Id == "recover-ulfwags-tome").OnComplete,
            action => action.Type == "give-item" && action.Value == UlfwagTome);
        Assert.Single(definition.Steps.Single(step => step.Id == "recover-grilks-tome").OnComplete,
            action => action.Type == "give-item" && action.Value == GrilkTome);
        QuestDirectorStep deliveryStep = definition.Steps.Single(step => step.Id == "return-tomes-to-verin");
        Assert.Equal(2, deliveryStep.OnComplete.Count(action => action.Type == "remove-item"));
        Assert.Contains(deliveryStep.OnComplete, action => action.Type == "remove-item" && action.Value == UlfwagTome);
        Assert.Contains(deliveryStep.OnComplete, action => action.Type == "remove-item" && action.Value == GrilkTome);
        Assert.Equal(2, definition.OnAbandon.Count(action => action.Type == "remove-item"));
        Assert.Contains(definition.OnAbandon, action => action.Value == UlfwagTome && action.Amount == 1);
        Assert.Contains(definition.OnAbandon, action => action.Value == GrilkTome && action.Amount == 1);
        Assert.Empty(definition.Rewards.Items);
    }

    [Fact]
    public void HasNoClassRewardMappingBecauseArchiveListsParentRewardsOnly()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(91920, definition.Rewards.Experience);
        Assert.Equal(300, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Empty(definition.Rewards.Items);
        Assert.Contains("parent-quest rewards", definition.Notes, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndAllDialogueIsSubstantial()
    {
        XElement root = XDocument.Load(FindQuestPath()).Root!;
        string[] ordinaryTextElements = { "summary", "story", "title", "description", "goal", "message", "complete-quest" };
        string ordinaryText = string.Join(" ", root.DescendantsAndSelf()
            .Where(element => ordinaryTextElements.Contains(element.Name.LocalName))
            .Select(element => element.Value));

        Assert.DoesNotContain('[', ordinaryText);
        Assert.DoesNotContain(']', ordinaryText);
        Assert.DoesNotContain("QuestDirector", ordinaryText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("whisper-npc", ordinaryText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("template", ordinaryText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"\b\d{4,6}\s*,\s*\d{4,6}\b", ordinaryText);

        Assert.All(root.Descendants("say-to-player"), line =>
            Assert.True(line.Value.Trim().Length >= 400, $"Short NPC dialogue: {line.Value}"));
        Assert.All(root.Descendants("dialogue"), line =>
            Assert.True(line.Value.Trim().Length >= 400, $"Short dialogue: {line.Value}"));
        Assert.All(root.Descendants("whisper-npc"), objective =>
        {
            string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
            string prompt = (string?)objective.Attribute("prompt") ?? string.Empty;
            Assert.True(prompt.Length >= 400, $"Short whisper prompt: {prompt}");
            Assert.Contains($"[{phrase}]", prompt, StringComparison.Ordinal);
        });
        Assert.DoesNotContain(
            QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
