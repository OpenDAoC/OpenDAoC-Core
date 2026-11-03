using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class DepartedFellowshipQuestTests
{
    private const string QuestFile = "albion-church-epic-40-departed-fellowship.quest.xml";
    private const string QuestId = "albion-church-epic-40-departed-fellowship";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string Alain = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
    private const string Tilian = "9c99cb1d-193c-495e-9bb6-0720fa9a472e";
    private const string Onoloth = "a7e64705-1a9a-4ec0-8bbe-985367fdc09e";
    private const string Meurig = "03e1f435-ab43-4516-85de-4aa039187f0a";
    private const string Cadwallen = "b6fb8c2a-6877-4312-a5dc-7359e0e3319d";
    private const string Ceriallen = "7e04d2d2-c672-4b32-a957-efc1c1cf4b79";
    private const string Dagger = "albion_church_epic_40_dagger";
    private static readonly string[] BranchItemIds =
    {
        "albion_church_epic_40_hornbeam",
        "albion_church_epic_40_silver_oak",
        "albion_church_epic_40_golden_oak",
        "albion_church_epic_40_knotted",
        "albion_church_epic_40_gnarled"
    };

    [Fact]
    public void PreservesIdentityEligibilityOffersAndVerifiedRouteOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Departed Fellowship", definition.Name);
        Assert.Equal(6, definition.Version);
        Assert.Equal(40, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-43-passage-to-eternity-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-30-chains-of-death");

        Assert.Equal(2, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == PaladinTrainer && offer.ClassName == "1");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == ClericTrainer && offer.ClassName == "6");
        Assert.Equal(
            new[]
            {
                "01-alain", "02-tilian", "03-onoloth",
                "04-cadwallen", "05-dagger", "06-hornbeam", "07-silver", "08-gold",
                "09-knotted", "10-gnarled", "11-ceriallen", "12-paladin-trainer", "12-cleric-trainer"
            },
            definition.Steps.Select(step => step.Id));

        Assert.Equal("Speak to Loremaster Alain at The Academy within Camelot.", definition.Steps.Single(step => step.Id == "01-alain").Goal);
        QuestDirectorObjective tilianQuestion = definition.Steps.Single(step => step.Id == "02-tilian").Objectives.Single();
        Assert.Equal("whisper-npc", tilianQuestion.Type);
        Assert.Equal(Tilian, tilianQuestion.Target);
        Assert.Equal("evil cult", tilianQuestion.Phrase);
        Assert.Contains("[evil cult]", tilianQuestion.Prompt, StringComparison.Ordinal);
        QuestDirectorObjective onolothQuestion = definition.Steps.Single(step => step.Id == "03-onoloth").Objectives.Single();
        Assert.Equal("whisper-npc", onolothQuestion.Type);
        Assert.Equal(Onoloth, onolothQuestion.Target);
        Assert.Equal("druid place of learning", onolothQuestion.Phrase);
        Assert.Contains("[druid place of learning]", onolothQuestion.Prompt, StringComparison.Ordinal);
        Assert.Equal("Defeat Archdruid Cadwallen in Keltoi Fogou.", definition.Steps.Single(step => step.Id == "04-cadwallen").Goal);
        Assert.Equal("Give Cadwallen's Sacrificial Dagger to Sir Tilian in Forest Sauvage.", definition.Steps.Single(step => step.Id == "05-dagger").Goal);
        Assert.Equal("Defeat a knotted fellwood in the Pennine Mountains.", definition.Steps.Single(step => step.Id == "09-knotted").Goal);
        Assert.Equal("Defeat Ceriallen in Hadrian's Wall while carrying the dagger.", definition.Steps.Single(step => step.Id == "11-ceriallen").Goal);
    }

    [Theory]
    [InlineData("1", "12-paladin-trainer")]
    [InlineData("6", "12-cleric-trainer")]
    public void RoutesBothClassesThroughTheVerifiedObjectivesAndCorrectFinalTrainer(string classId, string finalStepId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal("01-alain", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", PaladinTrainer)).Matched);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", ClericTrainer)).Matched);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Alain)).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", Tilian)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Tilian, Phrase: "evil cult")).StepCompleted);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", Onoloth)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Onoloth, Phrase: "druid place of learning")).StepCompleted);
        Assert.Equal("04-cadwallen", runtime.CurrentStepId);

        QuestDirectorProgressResult cadwallen = runtime.ApplyObjectiveSignal(new("kill", Cadwallen));
        Assert.True(cadwallen.StepCompleted);
        Assert.Contains(cadwallen.Actions, action => action.Type == "give-item" && action.Value == Dagger && action.Amount == 1);
        Assert.Contains(cadwallen.Actions, action => action.Type == "grant-experience" && action.Amount == 250321680);
        Assert.Equal("05-dagger", runtime.CurrentStepId);

        QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", Tilian, ItemId: Dagger));
        Assert.True(delivery.StepCompleted);
        Assert.Contains(delivery.Actions, action => action.Type == "remove-item" && action.Value == Dagger && action.Amount == 1);
        Assert.Contains(delivery.Actions, action => action.Type == "give-item" && action.Value == Dagger && action.Amount == 1);
        Assert.Equal("06-hornbeam", runtime.CurrentStepId);

        string[] branchNames = { "hornbeam fellwood", "silver oaken fellwood", "gold oaken fellwood", "knotted fellwood", "gnarled fellwood" };
        string[] branchSteps = { "07-silver", "08-gold", "09-knotted", "10-gnarled", "11-ceriallen" };
        for (int i = 0; i < branchNames.Length; i++)
        {
            QuestDirectorProgressResult branch = runtime.ApplyObjectiveSignal(new("kill", TargetName: branchNames[i]));
            Assert.True(branch.StepCompleted);
            Assert.Contains(branch.Actions, action => action.Type == "give-item" && action.Value == BranchItemIds[i] && action.Amount == 1);
            Assert.Equal(branchSteps[i], runtime.CurrentStepId);
        }

        Assert.Contains(runtime.BoundDefinition.Steps.Single(step => step.Id == "10-gnarled").OnComplete,
            action => action.Type == "grant-experience" && action.Amount == 333762240);
        Assert.Equal("11-ceriallen", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Ceriallen)).StepCompleted);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
        string trainerNpcId = classId == "1" ? PaladinTrainer : ClericTrainer;
        string wrongTrainerId = classId == "1" ? ClericTrainer : PaladinTrainer;
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);

        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(completed.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void UsesVerifiedUniqueMobsNameMatchedNormalMobsAndCleansUpTemporaryItems()
    {
        QuestDirectorDefinition definition = Load();

        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Target == Meurig);
        Assert.Equal(Cadwallen, definition.Steps.Single(step => step.Id == "04-cadwallen").Objectives.Single().Target);
        Assert.Equal(Ceriallen, definition.Steps.Single(step => step.Id == "11-ceriallen").Objectives.Single().Target);

        string[] normalNames = { "hornbeam fellwood", "silver oaken fellwood", "gold oaken fellwood", "knotted fellwood", "gnarled fellwood" };
        string[] normalStepIds = { "06-hornbeam", "07-silver", "08-gold", "09-knotted", "10-gnarled" };
        for (int i = 0; i < normalNames.Length; i++)
        {
            QuestDirectorStep step = definition.Steps.Single(candidate => candidate.Id == normalStepIds[i]);
            QuestDirectorObjective objective = step.Objectives.Single();
            Assert.Equal("kill", objective.Type);
            Assert.Equal(normalNames[i], objective.Target);
            Assert.Equal("name", objective.Match);
        }

        QuestDirectorStep daggerDelivery = definition.Steps.Single(step => step.Id == "05-dagger");
        Assert.Single(daggerDelivery.OnComplete, action => action.Type == "remove-item" && action.Value == Dagger && action.Amount == 1);
        Assert.Single(daggerDelivery.OnComplete, action => action.Type == "give-item" && action.Value == Dagger && action.Amount == 1);
        QuestDirectorStep branchCompletion = definition.Steps.Single(step => step.Id == "10-gnarled");
        Assert.All(BranchItemIds, itemId => Assert.Single(branchCompletion.OnComplete, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1));
        Assert.All(BranchItemIds, itemId => Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == itemId && action.Amount == 1));
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Dagger && action.Amount == 1);
    }

    [Fact]
    public void PreservesArchiveRewardMappingAndVerifiedItemOverrides()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(600772032, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(9, definition.Rewards.Items.Count);
        Assert.Equal(3, definition.Rewards.Items.Count(item => item.ClassName == "6"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "1"));
        Assert.All(definition.Rewards.Items, item => Assert.True(item.Choice));

        QuestDirectorItemDefinition dagger = definition.Items.Single(item => item.Id == Dagger);
        Assert.Equal("quest_cadwallen_dagger", dagger.TemplateId);
        Assert.Equal(1, dagger.Model);

        QuestDirectorItemDefinition judgment = definition.Items.Single(item => item.Id == "albion_church_epic_40_hammer_judgment");
        Assert.Equal(46.70, judgment.Stats!.Utility);
        Assert.Equal("6", judgment.Stats.AllowedClasses);
        Assert.Equal(32116, judgment.Stats.ProcSpellId);

        QuestDirectorItemDefinition ivy = definition.Items.Single(item => item.Id == "albion_church_epic_40_ivy_avenger");
        Assert.Equal(32119, ivy.Stats!.ProcSpellId);
        Assert.Equal("1", ivy.Stats.AllowedClasses);
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndEveryDialogueIsSubstantial()
    {
        XElement root = XDocument.Load(PathForQuest()).Root!;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        XElement[] spoken = root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "dialog_choice_to_npc").ToArray();
        Assert.NotEmpty(spoken);
        Assert.All(spoken, element => Assert.True(element.Value.Length >= 400, $"Dialogue was only {element.Value.Length} characters."));

        foreach (XElement text in root.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("on-whisper", text.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathForQuest());

    private static string PathForQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile)))
            directory = directory.Parent;

        return directory == null
            ? throw new DirectoryNotFoundException($"Quest file '{QuestFile}' was not found.")
            : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
    }
}
