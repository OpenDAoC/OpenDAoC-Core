using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SupplyRunQuestTests
{
    private const string Lundeg = "f6994910-bfcd-4be7-9c66-6e8df1b6d46a";
    private const string LadyAelawen = "d22717e1-17ab-4735-be6b-f7945c1f8db8";
    private const string GuardBlaen = "a7bddcd9-79d0-4863-ab93-cae615f0717d";
    private const string MagusAgyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string MasterEadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string MasterAlmund = "99992240";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string VahreenHumberton = "fcd77d06-acf8-4b23-8183-9dca12b9abd9";
    private const string VahreenCotswold = "3b653576-45d1-412a-b9de-436492740fa6";
    private const string Supplies = "albion_shadows_epic_07_supplies";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-shadows-epic-07-supply-run.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Supply Run quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-shadows-epic-07-supply-run.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

    [Fact]
    public void IdentityOffersAndRewardsUseTheVersionOneFiveClassRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-shadows-epic-07-supply-run", definition.Id);
        Assert.Equal("Epic - Traveler's Way - Supply Run", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(MagusAgyfen, definition.StartNpcId);
        Assert.Equal("albion-shadows-epic-11-entry-into-tomorrow", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Equal("13, 9, 11, 19, 33", definition.Eligibility.Single(condition => condition.Type == "class-any").Value);

        Assert.Equal(6, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == MagusAgyfen && npc.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == MasterEadig && npc.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == MasterAlmund && npc.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Charone && npc.ClassName == "19");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == VahreenHumberton && npc.ClassName == "33");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == VahreenCotswold && npc.ClassName == "33");

        Assert.Equal(5, definition.Rewards.Items.Count);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_cabalist_cap" && reward.ClassName == "13");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_mercenary_sleeves" && reward.ClassName == "11");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_infiltrator_pin" && reward.ClassName == "9");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_reaver_bracelet" && reward.ClassName == "19");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_heretic_boots" && reward.ClassName == "33");
        Assert.DoesNotContain(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value.Contains("12", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("13", "speak-with-cabalist-trainer", MagusAgyfen)]
    [InlineData("9", "speak-with-infiltrator-trainer", MasterEadig)]
    [InlineData("11", "speak-with-mercenary-trainer", MasterAlmund)]
    [InlineData("19", "speak-with-reaver-trainer", Charone)]
    [InlineData("33", "speak-with-heretic-trainer", VahreenHumberton)]
    [InlineData("33", "speak-with-heretic-trainer", VahreenCotswold)]
    public void EachClassStartsAtItsVerifiedTrainerThenSharesLundegStep(string classId, string expectedStep, string trainerId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(Load(), classId);

        Assert.Equal(expectedStep, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));

        Assert.True(trainer.Matched);
        Assert.True(trainer.StepCompleted);
        Assert.Equal("take-the-supplies", runtime.CurrentStepId);
    }

    [Fact]
    public void HereticBranchRequiresOnlyOneOfTheTwoVerifiedDiscipleVahreenInstances()
    {
        QuestDirectorStep branch = Load().Steps.Single(step => step.Id == "speak-with-heretic-trainer");

        Assert.True(branch.Optional);
        Assert.Equal(1, branch.RequiredObjectives);
        Assert.Equal(2, branch.Objectives.Count);
        Assert.Contains(branch.Objectives, objective => objective.Target == VahreenHumberton);
        Assert.Contains(branch.Objectives, objective => objective.Target == VahreenCotswold);
    }

    [Fact]
    public void SharedRouteDeliversAndConsumesSuppliesWithoutCombat()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, "13");

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", MagusAgyfen)).StepCompleted);
        QuestDirectorProgressResult supplies = runtime.ApplyObjectiveSignal(new("whisper-npc", Lundeg, Phrase: "deliver supplies"));
        Assert.True(supplies.StepCompleted);
        Assert.Contains(supplies.Actions, action => action.Type == "give-item" && action.Value == Supplies && action.Amount == 1);
        Assert.Equal("meet-lady-aelawen", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", LadyAelawen)).StepCompleted);
        QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", GuardBlaen, ItemId: Supplies));
        Assert.True(delivery.StepCompleted);
        Assert.Contains(delivery.Actions, action => action.Type == "remove-item" && action.Value == Supplies && action.Amount == 1);
        Assert.Equal("ask-about-salisbury-plains", runtime.CurrentStepId);

        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("whisper-npc", GuardBlaen, Phrase: "Salisbury Plains"));
        Assert.False(completed.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill");
    }

    [Fact]
    public void DialogueContractsAreSubstantialAndBracketMarkupIsInteractiveOnly()
    {
        XDocument xml = XDocument.Load(QuestPath);
        string[] nonPopupNames = ["title", "description", "goal", "summary", "story", "notes", "message"];
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => nonPopupNames.Contains(element.Name.LocalName, StringComparer.Ordinal)))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
        }

        IEnumerable<XElement> dialogue = xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player");
        Assert.NotEmpty(dialogue);
        Assert.All(dialogue, line => Assert.True(line.Value.Trim().Length >= 400, $"Dialogue is too short: {line.Value}"));
        Assert.All(xml.Descendants("whisper-npc"), whisper => Assert.True(((string?)whisper.Attribute("prompt"))?.Length >= 400));
    }
}
