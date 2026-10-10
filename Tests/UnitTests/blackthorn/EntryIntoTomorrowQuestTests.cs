using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class EntryIntoTomorrowQuestTests
{
    private const string QuestId = "albion-shadows-epic-11-entry-into-tomorrow";
    private const string SupplyRun = "albion-shadows-epic-07-supply-run";
    private const string Dillon = "a0ed2247-cac8-4e85-8b44-1282b6a7df2c";
    private const string Agyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string Eadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string Almund = "99992240";
    private const string Tatia = "28981c35-381d-4600-a37f-d3ec378b7855";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string VahreenHumberton = "fcd77d06-acf8-4b23-8183-9dca12b9abd9";
    private const string VahreenCotswold = "3b653576-45d1-412a-b9de-436492740fa6";
    private const string Frund = "3ce2271f-b9f6-4504-b55a-250da35504ba";
    private const string Agisthil = "23288262-3dde-40ea-9b58-6e2ab612f326";
    private const string Omis = "5eddf464-2886-4084-8607-5a7c5aaff750";
    private const string Brodic = "dab4b582-ce93-4f91-ae77-26b8536f652b";
    private const string FrundStone = "albion_shadows_epic_11_frunds_rough_stone";
    private const string AgisthilStone = "albion_shadows_epic_11_agisthils_rough_stone";
    private const string Crediac = "albion_shadows_epic_11_crediac";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-shadows-epic-11-entry-into-tomorrow.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Entry Into Tomorrow quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-shadows-epic-11-entry-into-tomorrow.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId) =>
        new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

    [Fact]
    public void IdentityEligibilityOffersAndNextQuestUseVerifiedClassicAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Entry Into Tomorrow", definition.Name);
        Assert.Equal(7, definition.Version);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Agyfen, definition.StartNpcId);
        Assert.Equal("albion-shadows-epic-15-rebellion-accepted", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19, 33");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == SupplyRun);

        Assert.Equal(7, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Agyfen && npc.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Eadig && npc.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Almund && npc.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Tatia && npc.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Charone && npc.ClassName == "19");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == VahreenHumberton && npc.ClassName == "33");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == VahreenCotswold && npc.ClassName == "33");

        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            Path.GetDirectoryName(QuestPath)!, "albion-shadows-epic-15-rebellion-accepted.quest.xml"));
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", nextQuest.StartNpcId);
        Assert.Equal(15, nextQuest.MinLevel);
    }

    [Theory]
    [InlineData("13", "speak-with-cabalist-trainer", "15d9eccd-1c32-44a6-9c2e-40ced10783da")]
    [InlineData("9", "speak-with-infiltrator-trainer", "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed")]
    [InlineData("11", "speak-with-mercenary-trainer", "99992240")]
    [InlineData("12", "speak-with-necromancer-trainer", "28981c35-381d-4600-a37f-d3ec378b7855")]
    [InlineData("19", "speak-with-reaver-trainer", "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186")]
    [InlineData("33", "speak-with-heretic-trainer", "fcd77d06-acf8-4b23-8183-9dca12b9abd9")]
    [InlineData("33", "speak-with-heretic-trainer", "3b653576-45d1-412a-b9de-436492740fa6")]
    public void EachClassSelectsItsVerifiedTrainerAndThenSharesTheDillonRoute(string classId, string openingStepId, string trainerId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(Load(), classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        Assert.Equal(openingStepId, runtime.CurrentStepId);

        QuestDirectorProgressResult opening = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));

        Assert.True(opening.Matched);
        Assert.True(opening.StepCompleted);
        Assert.Equal("speak-with-captain-dillon", runtime.CurrentStepId);
    }

    [Fact]
    public void HereticBranchAcceptsEitherVerifiedDiscipleVahreen()
    {
        QuestDirectorStep branch = Load().Steps.Single(step => step.Id == "speak-with-heretic-trainer");

        Assert.True(branch.Optional);
        Assert.Equal(1, branch.RequiredObjectives);
        Assert.Equal(2, branch.Objectives.Count);
        Assert.All(branch.Objectives, objective => Assert.Equal("interact-npc", objective.Type));
        Assert.Contains(branch.Objectives, objective => objective.Target == VahreenHumberton);
        Assert.Contains(branch.Objectives, objective => objective.Target == VahreenCotswold);
    }

    [Fact]
    public void RouteUsesVerifiedUniqueMobsAndPreservesQuestItemLifecycle()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, "13");

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Agyfen)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Dillon)).StepCompleted);

        QuestDirectorProgressResult frund = runtime.ApplyObjectiveSignal(new("kill", Frund));
        Assert.True(frund.StepCompleted);
        Assert.Contains(frund.Actions, action => action.Type == "give-item" && action.Value == FrundStone && action.Amount == 1);

        QuestDirectorProgressResult agisthil = runtime.ApplyObjectiveSignal(new("kill", Agisthil));
        Assert.True(agisthil.StepCompleted);
        Assert.Contains(agisthil.Actions, action => action.Type == "give-item" && action.Value == AgisthilStone && action.Amount == 1);

        QuestDirectorProgressResult firstDelivery = runtime.ApplyObjectiveSignal(new("deliver-item", Omis, FrundStone));
        Assert.True(firstDelivery.Matched);
        Assert.False(firstDelivery.StepCompleted);
        Assert.Equal("deliver-rough-crediac-stones-to-omis", runtime.CurrentStepId);
        Assert.DoesNotContain(firstDelivery.Actions, action => action.Type == "remove-item");
        Assert.DoesNotContain(firstDelivery.Actions, action => action.Type == "remove-item" && action.Value == AgisthilStone);

        QuestDirectorProgressResult secondDelivery = runtime.ApplyObjectiveSignal(new("deliver-item", Omis, AgisthilStone));
        Assert.True(secondDelivery.StepCompleted);
        Assert.Contains(secondDelivery.Actions, action => action.Type == "remove-item" && action.Value == FrundStone && action.Amount == 1);
        Assert.Contains(secondDelivery.Actions, action => action.Type == "remove-item" && action.Value == AgisthilStone && action.Amount == 1);
        Assert.Contains(secondDelivery.Actions, action => action.Type == "give-item" && action.Value == Crediac && action.Amount == 1);

        QuestDirectorProgressResult brodic = runtime.ApplyObjectiveSignal(new("kill", Brodic));
        Assert.True(brodic.StepCompleted);
        Assert.Contains(brodic.Actions, action => action.Type == "remove-item" && action.Value == Crediac && action.Amount == 1);

        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", Dillon));
        Assert.True(finish.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        QuestDirectorObjective[] kills = definition.Steps.SelectMany(step => step.Objectives).Where(objective => objective.Type == "kill").ToArray();
        Assert.Equal(3, kills.Length);
        Assert.All(kills, objective => Assert.Equal("id", objective.Match));
        Assert.Equal(new[] { Frund, Agisthil, Brodic }, kills.Select(objective => objective.Target));
    }

    [Fact]
    public void AbandonmentRemovesOnlyQuestOwnedItemsAndDeliveryConsumesEachStoneOnce()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Equal(3, definition.OnAbandon.Count);
        Assert.Equal(new[] { FrundStone, AgisthilStone, Crediac }, definition.OnAbandon.Select(action => action.Value));
        Assert.All(definition.OnAbandon, action =>
        {
            Assert.Equal("remove-item", action.Type);
            Assert.Equal(1, action.Amount);
        });

        QuestDirectorAction[] removals = definition.Steps.SelectMany(step => step.OnComplete)
            .Where(action => action.Type == "remove-item")
            .ToArray();
        Assert.Equal(3, removals.Length);
        Assert.Equal(1, removals.Count(action => action.Value == FrundStone));
        Assert.Equal(1, removals.Count(action => action.Value == AgisthilStone));
        Assert.Equal(1, removals.Count(action => action.Value == Crediac));
        Assert.DoesNotContain(definition.OnAbandon, action => action.Value.StartsWith("albion_shadows_epic_11_reward_", StringComparison.Ordinal));
    }

    [Fact]
    public void RewardsUseArchiveClassMappingAndExplicitSourceStats()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(6, definition.Rewards.Items.Count);
        Assert.Equal("13", definition.Rewards.Items.Single(item => item.ItemId.Contains("cabalist_bookworm", StringComparison.Ordinal)).ClassName);
        Assert.Equal("11", definition.Rewards.Items.Single(item => item.ItemId.Contains("mercenary_might", StringComparison.Ordinal)).ClassName);
        Assert.Equal("9", definition.Rewards.Items.Single(item => item.ItemId.Contains("infiltrator_feline", StringComparison.Ordinal)).ClassName);
        Assert.Equal("19", definition.Rewards.Items.Single(item => item.ItemId.Contains("reaver_gem", StringComparison.Ordinal)).ClassName);
        Assert.Equal("12", definition.Rewards.Items.Single(item => item.ItemId.Contains("necromancer_flayed", StringComparison.Ordinal)).ClassName);
        Assert.Equal("33", definition.Rewards.Items.Single(item => item.ItemId.Contains("heretic_shield", StringComparison.Ordinal)).ClassName);

        QuestDirectorItemDefinition bookworm = definition.Items.Single(item => item.Id.EndsWith("reward_cabalist_bookworm", StringComparison.Ordinal));
        QuestDirectorItemDefinition might = definition.Items.Single(item => item.Id.EndsWith("reward_mercenary_might", StringComparison.Ordinal));
        QuestDirectorItemDefinition gem = definition.Items.Single(item => item.Id.EndsWith("reward_reaver_gem", StringComparison.Ordinal));
        QuestDirectorItemDefinition shield = definition.Items.Single(item => item.Id.EndsWith("reward_heretic_shield", StringComparison.Ordinal));

        Assert.Equal("dbe_544043", bookworm.TemplateId);
        Assert.Equal(13, bookworm.Stats!.Level);
        Assert.Equal(13.00, bookworm.Stats.Utility);
        Assert.Equal(16, bookworm.Stats.Bonus1Type);
        Assert.Equal("13", bookworm.Stats.AllowedClasses);
        Assert.Equal("dbe_886189", might.TemplateId);
        Assert.Equal(12, might.Stats!.Level);
        Assert.Equal(7, might.Stats.Bonus1);
        Assert.Equal("11", might.Stats.AllowedClasses);
        Assert.Equal("dbe_515737", gem.TemplateId);
        Assert.Equal(12, gem.Stats!.Level);
        Assert.Equal(16.00, gem.Stats.Utility);
        Assert.Equal(33, gem.Stats.Bonus4Type);
        Assert.Equal("19", gem.Stats.AllowedClasses);
        Assert.Equal("small_training_shield", shield.TemplateId);
        Assert.Equal(42, shield.Stats!.ObjectType);
        Assert.Equal(11, shield.Stats.ItemType);
        Assert.Equal(31, shield.Stats.Weight);
        Assert.Equal(43, shield.Stats.Bonus4Type);
        Assert.Equal("33", shield.Stats.AllowedClasses);
        Assert.DoesNotContain(definition.Rewards.Items, reward => reward.ItemId.StartsWith("dbe_", StringComparison.Ordinal));
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndAllNpcDialogueIsSubstantial()
    {
        XDocument document = XDocument.Load(QuestPath);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(document.Root!),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        string[] playerTextNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "say", "say-to-player", "prompt", "response" };
        XElement[] playerText = document.Descendants().Where(element => playerTextNames.Contains(element.Name.LocalName)).ToArray();

        Assert.DoesNotContain("[", document.Root!.Element("notes")!.Value);
        Assert.DoesNotContain("]", document.Root!.Element("notes")!.Value);
        Assert.All(playerText, element =>
        {
            Assert.DoesNotContain("[", element.Value);
            Assert.DoesNotContain("]", element.Value);
            Assert.DoesNotContain("uuid", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("coordinate", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("QuestDirector", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("objective", element.Value, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(document.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response"),
            element => Assert.True(element.Value.Trim().Length >= 400, $"Short dialogue in {element.Name.LocalName}: {element.Value.Length} characters."));
    }

    [Fact]
    public void EveryStepHasAnActionableObjectiveAndTheOpeningBranchesAreTheOnlyOptionalSteps()
    {
        QuestDirectorDefinition definition = Load();

        Assert.All(definition.Steps, step => Assert.NotEmpty(step.Objectives));
        Assert.Equal(6, definition.Steps.Count(step => step.Optional));
        Assert.All(definition.Steps.Take(6), step => Assert.True(step.Optional));
        Assert.All(definition.Steps.Skip(6), step => Assert.False(step.Optional));
        Assert.Equal("speak-with-captain-dillon", definition.Steps[6].Id);
        Assert.Equal("recover-frunds-stone", definition.Steps[7].Id);
        Assert.Equal("recover-agisthils-stone", definition.Steps[8].Id);
        Assert.Equal("deliver-rough-crediac-stones-to-omis", definition.Steps[9].Id);
        Assert.Equal(2, definition.Steps[9].RequiredObjectives);
        Assert.Equal("slay-brodic", definition.Steps[10].Id);
        Assert.Equal("return-to-captain-dillon", definition.Steps[11].Id);
    }
}
