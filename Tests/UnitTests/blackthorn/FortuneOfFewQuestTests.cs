using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class FortuneOfFewQuestTests
{
    private const string CaptainAlphin = "72e7471e-7230-4822-a39d-b03310062461";
    private const string BrotherEthelbald = "1b1b6822-448f-4ee2-ba48-af83b46ba5fd";
    private const string LieutenantKaherdin = "accb6cb9-44a2-480d-a01a-fdcbda3a2706";
    private const string MistressWelss = "f0c93477-a419-43da-8df3-ff391db29f72";
    private const string MasterGraent = "deecddf1-2306-4194-a3e8-bab803d450fa";
    private const string SergeantGrum = "ccc5bd7f-b596-4a15-92b3-c7b5f720911a";
    private const string Mattock = "bronze_war_mattock";
    private const string FoodShipment = "albion_defenders_epic_11_food_shipment";

    [Theory]
    [InlineData("2", "speak-with-captain-alphin", CaptainAlphin, "Captain Alphin")]
    [InlineData("10", "speak-with-brother-ethelbald", BrotherEthelbald, "Brother Ethelbald")]
    [InlineData("3", "speak-with-lieutenant-kaherdin", LieutenantKaherdin, "Lieutenant Kaherdin")]
    [InlineData("5", "speak-with-mistress-welss", MistressWelss, "Mistress Welss")]
    public void RoutesEachClassThroughItsVerifiedTrainerAndTheSharedFieldRoute(string classId, string trainerStepId, string trainerNpcId, string trainerName)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, definition.Steps.Single(step => step.Id == trainerStepId).Goal, StringComparison.Ordinal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId == CaptainAlphin ? BrotherEthelbald : CaptainAlphin)).Matched);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(trainer.StepCompleted);
        Assert.Contains(trainer.Actions, action => action.Type == "grant-money" && action.Amount == 1100);
        Assert.Equal("speak-with-master-graent", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", MasterGraent)).StepCompleted);
        Assert.Equal("collect-five-war-mattocks", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("collect-item", ItemId: $"{Mattock}#crafted-weapon", Amount: 5)).StepCompleted);
        Assert.Equal("deliver-five-war-mattocks", runtime.CurrentStepId);

        QuestDirectorProgressResult mattocks = default!;
        for (int index = 0; index < 5; index++)
            mattocks = runtime.ApplyObjectiveSignal(new("deliver-item", MasterGraent, ItemId: $"{Mattock}#crafted-{index}"));

        Assert.True(mattocks.StepCompleted);
        Assert.Contains(mattocks.Actions, action => action.Type == "give-item" && action.Value == FoodShipment && action.Amount == 1);
        Assert.Equal("deliver-food-shipment", runtime.CurrentStepId);

        QuestDirectorProgressResult food = runtime.ApplyObjectiveSignal(new("deliver-item", SergeantGrum, ItemId: FoodShipment));
        Assert.True(food.StepCompleted);
        Assert.Equal("return-to-master-graent", runtime.CurrentStepId);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", MasterGraent));
        Assert.True(completion.StepCompleted);
        Assert.True(runtime.Status is QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending);
    }

    [Fact]
    public void PreservesArchiveRewardsAndQuestItemLifecycle()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(16, definition.MaxLevel);
        Assert.Equal("albion-defenders-epic-15-legend-of-the-lake-i", definition.NextQuestId);
        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.DoesNotContain(definition.Items, item => item.Id == Mattock);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == FoodShipment && action.Amount == 1);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "collect-item" && objective.ItemId == Mattock && objective.Count == 5);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == MasterGraent && objective.ItemId == Mattock && objective.Count == 5);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == SergeantGrum && objective.ItemId == FoodShipment);

        QuestDirectorItemStats ring = definition.Items.Single(item => item.Id == "albion_defenders_epic_11_ring_of_clarity").Stats!;
        Assert.Equal(17.00, ring.Utility);
        Assert.Equal(1, ring.Bonus1);
        Assert.Equal(30, ring.Bonus1Type);
        Assert.Equal(6, ring.Bonus4);
        Assert.Equal(6, ring.Bonus4Type);

        QuestDirectorItemStats belt = definition.Items.Single(item => item.Id == "albion_defenders_epic_11_belt_of_battle").Stats!;
        Assert.Equal("BT_Corrupted_Vow176", definition.Items.Single(item => item.Id == "albion_defenders_epic_11_belt_of_battle").TemplateId);
        Assert.Equal(1, belt.Bonus1);
        Assert.Equal(43, belt.Bonus1Type);
        Assert.Equal(2, belt.Bonus3);
        Assert.Equal(17, belt.Bonus3Type);
        Assert.Equal(16, belt.Bonus4);
        Assert.Equal(10, belt.Bonus4Type);

        QuestDirectorItemStats bracer = definition.Items.Single(item => item.Id == "albion_defenders_epic_11_bracer_of_deftness").Stats!;
        Assert.Equal(49, bracer.Bonus1Type);
        Assert.Equal(7, bracer.BonusLevel);
        Assert.Equal("3", bracer.AllowedClasses);

        QuestDirectorItemStats minor = definition.Items.Single(item => item.Id == "albion_defenders_epic_11_minor_elemental_insight").Stats!;
        Assert.Equal(118, definition.Items.Single(item => item.Id == "albion_defenders_epic_11_minor_elemental_insight").Model);
        Assert.Equal(3, minor.Bonus1);
        Assert.Equal(5, minor.Bonus1Type);
        Assert.Equal(1, minor.Bonus2);
        Assert.Equal(196, minor.Bonus2Type);
        Assert.Equal("5", minor.AllowedClasses);
    }

    [Fact]
    public void DialogueIsSubstantialAndPlayerTextHasNoTechnicalMarkup()
    {
        XDocument xml = XDocument.Load(FindQuestPath());
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is only {dialogue.Value.Trim().Length} characters."));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("match=", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("bridge", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(xml.Descendants("goal"), goal => Assert.True(goal.Value.Length <= 94, $"Goal is {goal.Value.Length} characters."));
    }

    private static QuestDirectorDefinition Load()
        => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-11-fortune-of-few.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-11-fortune-of-few.quest.xml");
    }
}
