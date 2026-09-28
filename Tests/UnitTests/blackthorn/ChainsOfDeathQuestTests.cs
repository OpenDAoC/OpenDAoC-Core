using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class ChainsOfDeathQuestTests
{
    private const string QuestFile = "albion-church-epic-30-chains-of-death.quest.xml";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string Alain = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
    private const string LordAdribard = "3680816c-e53e-42ba-a918-b8f85de98009";
    private const string LadyLynn = "e3e32ca3-d761-4cde-a6bf-f3f50162cb0e";
    private const string Erich = "35ce1739-2385-4e8a-8643-d81bcd621170";
    private const string BoneFigurine = "albion_church_epic_30_bone_figurine";
    private const string BlessedFigurine = "quest_blessed_figurine";
    private static readonly string[] SkeletonIds =
    {
        "1eda5e98-cee1-4576-b791-4b69775683fd", "a1ebb391-d43f-4b69-8483-4db21d8047d3",
        "ed3d1aa7-cca2-4d64-9e2b-37a3e0a113eb", "ba10e975-9bba-4e76-bb4f-e5a11a7f8909",
        "2a1407ea-a844-4de2-94e1-ab51c2445fd5", "9f2f6b47-9ad6-4c4e-b8d3-acaf7fce9f2a",
        "36e792c8-4e7e-4d0c-b114-d3da80f0f387", "d27a4c84-c361-4485-94e1-412cea4d9299"
    };

    [Fact]
    public void PreservesIdentityOffersPrerequisiteAndCanonicalOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-church-epic-30-chains-of-death", definition.Id);
        Assert.Equal("Epic - Chains of Death", definition.Name);
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-40-departed-fellowship", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-25-point-of-reason");

        Assert.Equal(2, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == PaladinTrainer && offer.ClassName == "1");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == ClericTrainer && offer.ClassName == "6");
        Assert.Equal(
            new[]
            {
                "00-paladin-trainer", "00-cleric-trainer", "consult-loremaster-alain",
                "return-to-paladin-trainer", "return-to-lady-winchell", "question-lord-adribard",
                "question-lady-lynn", "give-erich-the-bone-figurine", "give-erich-the-blessed-figurine",
                "report-to-paladin-trainer", "report-to-lady-winchell"
            },
            definition.Steps.Select(step => step.Id));

        Assert.Equal("Speak with Lady Triss, your Paladin trainer, in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Speak with Lady Winchell, your Cleric trainer, in Camelot.", definition.Steps[1].Goal);
        Assert.Equal("Give Bone Figurine to Loremaster Alain in Camelot.", definition.Steps[2].Goal);
        Assert.Equal("Speak with Lord Adribard in Avalon Marsh.", definition.Steps[5].Goal);
        Assert.Equal("Speak with Lady Lynn in Avalon Marsh.", definition.Steps[6].Goal);
        Assert.Contains(definition.Steps[5].Conditions, condition => condition.Type == "class" && condition.Value == "1");
        Assert.Contains(definition.Steps[6].Conditions, condition => condition.Type == "class" && condition.Value == "6");
        Assert.Equal("Give Bone Figurine to Erich in Cornwall.", definition.Steps[7].Goal);
        Assert.Equal("Give Blessed Figurine to Erich in Cornwall.", definition.Steps[8].Goal);
        Assert.Equal("Speak with Lady Triss in Camelot.", definition.Steps[9].Goal);
        Assert.Equal("Speak with Lady Winchell in Camelot.", definition.Steps[10].Goal);
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", PaladinTrainer, "return-to-paladin-trainer", LordAdribard, "report-to-paladin-trainer")]
    [InlineData("6", "00-cleric-trainer", ClericTrainer, "return-to-lady-winchell", LadyLynn, "report-to-lady-winchell")]
    public void RoutesEachClassThroughItsOwnVerifiedTrainer(string classId, string firstStepId, string trainerNpcId, string returnStepId, string classSpecificRetreatTrainerId, string finalStepId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        string wrongTrainerId = classId == "1" ? ClericTrainer : PaladinTrainer;
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);
        Assert.Equal("consult-loremaster-alain", runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).CurrentStepId);

        QuestDirectorProgressResult alain = runtime.ApplyObjectiveSignal(new("deliver-item", Alain, ItemId: BoneFigurine));
        Assert.True(alain.StepCompleted);
        Assert.Contains(alain.Actions, action => action.Type == "remove-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Contains(alain.Actions, action => action.Type == "give-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Equal(returnStepId, runtime.CurrentStepId);

        string wrongRetreatTrainerId = classId == "1" ? LadyLynn : LordAdribard;
        string expectedRetreatStepId = classId == "1" ? "question-lord-adribard" : "question-lady-lynn";
        Assert.Equal(expectedRetreatStepId, runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongRetreatTrainerId)).Matched);
        Assert.Equal("give-erich-the-bone-figurine", runtime.ApplyObjectiveSignal(new("interact-npc", classSpecificRetreatTrainerId)).CurrentStepId);

        QuestDirectorProgressResult bone = runtime.ApplyObjectiveSignal(new("deliver-item", Erich, ItemId: BoneFigurine));
        Assert.True(bone.StepCompleted);
        Assert.Contains(bone.Actions, action => action.Type == "remove-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Equal("give-erich-the-blessed-figurine", runtime.CurrentStepId);

        QuestDirectorProgressResult blessed = runtime.ApplyObjectiveSignal(new("deliver-item", Erich, ItemId: BlessedFigurine));
        Assert.True(blessed.StepCompleted);
        Assert.Contains(blessed.Actions, action => action.Type == "remove-item" && action.Value == BlessedFigurine && action.Amount == 1);
        Assert.Equal(finalStepId, runtime.CurrentStepId);

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(completed.StepCompleted);
        Assert.False(completed.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void PreservesTheDeliveryLifecycleAndDoesNotInventARequiredMobKill()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep alain = definition.Steps.Single(step => step.Id == "consult-loremaster-alain");
        QuestDirectorStep boneDelivery = definition.Steps.Single(step => step.Id == "give-erich-the-bone-figurine");
        QuestDirectorStep blessedDelivery = definition.Steps.Single(step => step.Id == "give-erich-the-blessed-figurine");

        Assert.DoesNotContain(definition.OnAccept, action => action.Type == "give-item");
        Assert.Single(alain.OnComplete, action => action.Type == "remove-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Single(alain.OnComplete, action => action.Type == "give-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Single(boneDelivery.OnComplete, action => action.Type == "remove-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Single(blessedDelivery.OnComplete, action => action.Type == "remove-item" && action.Value == BlessedFigurine && action.Amount == 1);
        QuestDirectorAction[] initialSkeletonAttacks = blessedDelivery.OnComplete.Where(action => action.Type == "start-attack" && action.DelayMs == 0).ToArray();
        Assert.Equal(SkeletonIds, initialSkeletonAttacks.Select(action => action.Value));
        Assert.All(initialSkeletonAttacks, action => Assert.Equal(Erich, action.Target));
        QuestDirectorAction[] retaliationSkeletonAttacks = blessedDelivery.OnComplete.Where(action => action.Type == "start-attack" && action.DelayMs == 1000).ToArray();
        Assert.Equal(SkeletonIds, retaliationSkeletonAttacks.Select(action => action.Value));
        Assert.All(retaliationSkeletonAttacks, action => Assert.Equal("event-player", action.Target));
        Assert.Single(blessedDelivery.OnComplete, action => action.Type == "die-npc" && action.Target == Erich);
        Assert.Equal(3, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == BoneFigurine));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == BoneFigurine));
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == BoneFigurine && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == BlessedFigurine && action.Amount == 1);

        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill");
        Assert.Contains(blessedDelivery.OnComplete, action => action.Type == "message" && action.Text.Contains("giant skeletons", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PreservesRewardMappingAndVerifiedArchiveOverrides()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(28754409, definition.Rewards.Experience);
        Assert.Equal(11000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_30_symbol_of_faith" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_30_blessed_vindicators" && reward.ClassName == "1");

        QuestDirectorItemDefinition symbol = definition.Items.Single(item => item.Id == "albion_church_epic_30_symbol_of_faith");
        Assert.Equal("Glowing Symbol of Faith", symbol.Name);
        Assert.Equal("Decaying_Legions_Shield", symbol.TemplateId);
        Assert.Equal(59, symbol.Model);
        Assert.Equal(100, symbol.Stats!.Quality);
        Assert.Equal(35, symbol.Stats.Weight);
        Assert.Equal(15, symbol.Stats.Bonus);
        Assert.Equal(10, symbol.Stats.Bonus1);
        Assert.Equal(3, symbol.Stats.Bonus1Type);
        Assert.Equal(10, symbol.Stats.Bonus2);
        Assert.Equal(6, symbol.Stats.Bonus2Type);
        Assert.Equal(6, symbol.Stats.Bonus3);
        Assert.Equal(13, symbol.Stats.Bonus3Type);
        Assert.Equal(28, symbol.Stats.Bonus4);
        Assert.Equal(10, symbol.Stats.Bonus4Type);
        Assert.Equal(30, symbol.Stats.LevelRequirement);
        Assert.Equal("6", symbol.Stats.AllowedClasses);

        QuestDirectorItemDefinition gauntlets = definition.Items.Single(item => item.Id == "albion_church_epic_30_blessed_vindicators");
        Assert.Equal("BT_Bloodforged_Gauntlets332", gauntlets.TemplateId);
        Assert.Equal(49, gauntlets.Model);
        Assert.Equal(100, gauntlets.Stats!.Quality);
        Assert.Equal(64, gauntlets.Stats.DpsAf);
        Assert.Equal(34, gauntlets.Stats.SpeedAbs);
        Assert.Equal(36, gauntlets.Stats.ObjectType);
        Assert.Equal(22, gauntlets.Stats.ItemType);
        Assert.Equal(25, gauntlets.Stats.Weight);
        Assert.Equal(15, gauntlets.Stats.Bonus);
        Assert.Equal(3, gauntlets.Stats.Bonus1);
        Assert.Equal(40, gauntlets.Stats.Bonus1Type);
        Assert.Equal(9, gauntlets.Stats.Bonus2);
        Assert.Equal(1, gauntlets.Stats.Bonus2Type);
        Assert.Equal(4, gauntlets.Stats.Bonus3);
        Assert.Equal(12, gauntlets.Stats.Bonus3Type);
        Assert.Equal(4, gauntlets.Stats.Bonus4);
        Assert.Equal(11, gauntlets.Stats.Bonus4Type);
        Assert.Equal(19, gauntlets.Stats.BonusLevel);
        Assert.Equal(30, gauntlets.Stats.LevelRequirement);
        Assert.Equal("1", gauntlets.Stats.AllowedClasses);

        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-experience" && action.Amount == 115017637);
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-money" && action.Amount == 9000);
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndDialogueIsSubstantial()
    {
        string path = PathForQuest();
        XDocument xml = XDocument.Load(path);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        XElement[] spoken = xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue").ToArray();
        Assert.NotEmpty(spoken);
        Assert.All(spoken, element => Assert.True(element.Value.Length >= 400, $"Dialogue was only {element.Value.Length} characters."));
        Assert.Empty(xml.Descendants("whisper-npc"));
        Assert.Empty(xml.Descendants("dialog_choice_to_npc"));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("on-whisper", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(xml.Descendants("notes"), notes => notes.Value.Contains("[", StringComparison.Ordinal) || notes.Value.Contains("]", StringComparison.Ordinal));
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId)
    {
        QuestDirectorDefinition definition = Load();
        return new QuestDirectorRuntimeState(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathForQuest());

    private static string PathForQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile)))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
    }
}
