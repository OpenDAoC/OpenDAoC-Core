using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class PassageToEternityIiQuestTests
{
    private const string QuestFile = "albion-church-epic-45-passage-to-eternity-ii.quest.xml";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string Ainsliee = "f2006e5b-2d6d-4282-9878-6cb72b759471";
    private const string SockburnWorm = "beb8e56e-ae5b-4497-b39b-65f1498fccb8";
    private const string Wormtooth = "albion_church_epic_45_sockburn_wormtooth";

    [Fact]
    public void PreservesIdentityEligibilityOffersAndCanonicalOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-church-epic-45-passage-to-eternity-ii", definition.Id);
        Assert.Equal("Epic - Passage to Eternity (Level 45)", definition.Name);
        Assert.Equal(45, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-48-passage-to-eternity-iii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-43-passage-to-eternity-i");

        Assert.Equal(2, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == PaladinTrainer && offer.ClassName == "1");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == ClericTrainer && offer.ClassName == "6");
        Assert.Equal(
            new[] { "00-paladin-trainer", "00-cleric-trainer", "01-cyhraeth", "02-ainsliee", "03-worm", "04-paladin-trainer", "04-cleric-trainer" },
            definition.Steps.Select(step => step.Id));
        Assert.Equal("Speak with Lady Triss, your Paladin trainer, in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Speak with Lady Winchell, your Cleric trainer, in Camelot.", definition.Steps[1].Goal);
        Assert.Equal("Give the Sockburn Wormtooth to Lady Triss in Camelot.", definition.Steps[5].Goal);
        Assert.Equal("Give the Sockburn Wormtooth to Lady Winchell in Camelot.", definition.Steps[6].Goal);
        Assert.Contains(definition.Steps[0].Conditions, condition => condition.Type == "class" && condition.Value == "1");
        Assert.Contains(definition.Steps[1].Conditions, condition => condition.Type == "class" && condition.Value == "6");
        Assert.Contains(definition.Steps[5].Conditions, condition => condition.Type == "class" && condition.Value == "1");
        Assert.Contains(definition.Steps[6].Conditions, condition => condition.Type == "class" && condition.Value == "6");
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", PaladinTrainer, "04-paladin-trainer")]
    [InlineData("6", "00-cleric-trainer", ClericTrainer, "04-cleric-trainer")]
    public void RoutesEachClassThroughItsOwnTrainerAndSharedFieldObjectives(string classId, string firstStepId, string trainerId, string finalStepId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);
        string wrongTrainerId = classId == "1" ? ClericTrainer : PaladinTrainer;

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);
        Assert.Equal("01-cyhraeth", runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", TargetName: "unrelated creature")).Matched);
        Assert.Equal("02-ainsliee", runtime.ApplyObjectiveSignal(new("kill", TargetName: "cyhraeth")).CurrentStepId);
        Assert.Equal("03-worm", runtime.ApplyObjectiveSignal(new("interact-npc", Ainsliee)).CurrentStepId);

        QuestDirectorProgressResult worm = runtime.ApplyObjectiveSignal(new("kill", SockburnWorm));
        Assert.True(worm.StepCompleted);
        Assert.Contains(worm.Actions, action => action.Type == "give-item" && action.Value == Wormtooth && action.Amount == 1);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", wrongTrainerId, ItemId: Wormtooth)).Matched);

        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("deliver-item", trainerId, ItemId: Wormtooth));
        Assert.True(finish.StepCompleted);
        Assert.False(finish.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(finish.Actions, action => action.Type == "remove-item" && action.Value == Wormtooth && action.Amount == 1);
    }

    [Fact]
    public void UsesOneNameMatchedCyhraethObjectiveAndPreservesItemLifecycle()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep cyhraeth = definition.Steps.Single(step => step.Id == "01-cyhraeth");

        QuestDirectorObjective kill = Assert.Single(cyhraeth.Objectives);
        Assert.Equal("kill", kill.Type);
        Assert.Equal("cyhraeth", kill.Target);
        Assert.Equal("name", kill.Match);
        Assert.Equal(1, kill.Count);
        Assert.Single(definition.Steps.SelectMany(step => step.Objectives),
            objective => objective.Type == "kill" && objective.Target == SockburnWorm && objective.Match == "id");

        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Wormtooth && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-worm").OnComplete,
            action => action.Type == "give-item" && action.Value == Wormtooth && action.Amount == 1);
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete)
            .Count(action => action.Type == "remove-item" && action.Value == Wormtooth && action.Amount == 1));
    }

    [Fact]
    public void PreservesRewardMappingAndVerifiedTemplateOverrides()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(3294206361, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_45_cloak_defiant_soul" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_45_cape_iron_will" && reward.ClassName == "1");

        QuestDirectorItemDefinition cloak = definition.Items.Single(item => item.Id == "albion_church_epic_45_cloak_defiant_soul");
        Assert.Equal("Glimmering_Mantle", cloak.TemplateId);
        Assert.Equal(57, cloak.Model);
        Assert.Equal(47, cloak.Stats!.Level);
        Assert.Equal(100, cloak.Stats.Quality);
        Assert.Equal(20, cloak.Stats.Weight);
        Assert.Equal(1, cloak.Stats.Realm);
        Assert.Equal(28d, cloak.Stats.Utility);
        Assert.Equal("6", cloak.Stats.AllowedClasses);

        QuestDirectorItemDefinition cape = definition.Items.Single(item => item.Id == "albion_church_epic_45_cape_iron_will");
        Assert.Equal("Glimmering_Mantle", cape.TemplateId);
        Assert.Equal(1, cape.Stats!.Realm);
        Assert.Equal(28d, cape.Stats.Utility);
        Assert.Equal("1", cape.Stats.AllowedClasses);
    }

    [Fact]
    public void PlayerFacingTextIsNaturalAndAllDialogueIsSubstantial()
    {
        XDocument xml = XDocument.Load(PathForQuest());
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        XElement[] spoken = xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue").ToArray();
        Assert.Equal(5, spoken.Length);
        Assert.All(spoken, element => Assert.True(element.Value.Length >= 400, $"Dialogue was only {element.Value.Length} characters."));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Guardtower", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("Caer Sursbrooke", xml.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Caer Sursbrooke Guardtower", xml.Root!.Value, StringComparison.Ordinal);
        Assert.Empty(xml.Descendants("whisper-npc"));
        Assert.Empty(xml.Descendants("dialog_choice_to_npc"));
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) => new(Load(), conditionEvaluator: condition =>
        condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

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
