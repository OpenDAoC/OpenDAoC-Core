using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class PassageToEternityIvQuestTests
{
    private const string QuestId = "albion-church-epic-50-passage-to-eternity-iv";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string RobenFraomar = "epic-albion-roben-fraomar";
    private const string SisterBlythe = "Sister Blythe";

    [Fact]
    public void PreservesArchiveIdentityEligibilityAndClassSpecificOffers()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Passage to Eternity (Level 50)", definition.Name);
        Assert.Equal(5, definition.Version);
        Assert.Equal(50, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.True(string.IsNullOrWhiteSpace(definition.NextQuestId));
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-48-passage-to-eternity-iii");

        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);
        Assert.Equal(2, offers.Count);
        Assert.Equal(PaladinTrainer, offers["1"]);
        Assert.Equal(ClericTrainer, offers["6"]);
        Assert.Equal(
            new[] { "00-paladin-trainer", "00-cleric-trainer", "01-roben", "02-blythe", "03-paladin-trainer", "03-cleric-trainer" },
            definition.Steps.Select(step => step.Id));
        Assert.Equal("Speak with Lady Triss, your Paladin trainer, in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Speak with Lady Winchell, your Cleric trainer, in Camelot.", definition.Steps[1].Goal);
        Assert.Equal("Report Sister Blythe's defeat to Lady Triss in Camelot.", definition.Steps[4].Goal);
        Assert.Equal("Report Sister Blythe's defeat to Lady Winchell in Camelot.", definition.Steps[5].Goal);
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", PaladinTrainer, "03-paladin-trainer")]
    [InlineData("6", "00-cleric-trainer", ClericTrainer, "03-cleric-trainer")]
    public void RoutesEachClassThroughItsOwnTrainerAndSharedBlytheEncounter(
        string classId, string firstStepId, string trainerId, string finalStepId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);
        string wrongTrainerId = classId == "1" ? ClericTrainer : PaladinTrainer;

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);
        Assert.Equal("01-roben", runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).Matched);
        Assert.Equal("02-blythe", runtime.ApplyObjectiveSignal(new("interact-npc", RobenFraomar)).CurrentStepId);
        Assert.Equal(finalStepId, runtime.ApplyObjectiveSignal(new("kill", TargetName: SisterBlythe)).CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(completion.StepCompleted);
        Assert.False(completion.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void UsesTheScriptedNameBasedBlytheObjectiveAndHasNoQuestItemLifecycle()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep blythe = definition.Steps.Single(step => step.Id == "02-blythe");
        QuestDirectorObjective objective = Assert.Single(blythe.Objectives);

        Assert.Equal("kill", objective.Type);
        Assert.Equal(SisterBlythe, objective.Target);
        Assert.Equal("name", objective.Match);
        Assert.Equal(1, objective.Count);
        Assert.Empty(definition.OnAbandon);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete),
            action => action.Type is "give-item" or "remove-item");
    }

    [Fact]
    public void PreservesSixPieceClassRewardMappingAndArchiveStats()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(1700000000, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "1"));
        Assert.Equal(6, definition.Rewards.Items.Count(item => item.ClassName == "6"));
        Assert.Equal(
            new[]
            {
                "albion_church_epic_50_cleric_hauberk", "albion_church_epic_50_cleric_boots",
                "albion_church_epic_50_cleric_coif", "albion_church_epic_50_cleric_gauntlets",
                "albion_church_epic_50_cleric_chausses", "albion_church_epic_50_cleric_sleeves"
            },
            definition.Rewards.Items.Where(item => item.ClassName == "6").Select(item => item.ItemId));
        Assert.Equal(
            new[]
            {
                "albion_church_epic_50_paladin_hounskull", "albion_church_epic_50_paladin_gauntlets",
                "albion_church_epic_50_paladin_greaves", "albion_church_epic_50_paladin_spaulders",
                "albion_church_epic_50_paladin_sabaton", "albion_church_epic_50_paladin_curiass"
            },
            definition.Rewards.Items.Where(item => item.ClassName == "1").Select(item => item.ItemId));

        QuestDirectorItemStats clericVest = definition.Items.Single(item => item.Id == "albion_church_epic_50_cleric_hauberk").Stats!;
        Assert.Equal(35, clericVest.ObjectType);
        Assert.Equal(80, clericVest.Weight);
        Assert.Equal(4, clericVest.Bonus1);
        Assert.Equal(13, clericVest.Bonus1Type);
        Assert.Equal(27, clericVest.Bonus3);
        Assert.Equal(10, clericVest.Bonus3Type);
        Assert.Equal(196, clericVest.Bonus4Type);
        Assert.Equal(46.80, clericVest.Utility);
        Assert.Equal("6", clericVest.AllowedClasses);

        QuestDirectorItemStats paladinCuriass = definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_curiass").Stats!;
        Assert.Equal(36, paladinCuriass.ObjectType);
        Assert.Equal(100, paladinCuriass.Weight);
        Assert.Equal(15, paladinCuriass.Bonus1);
        Assert.Equal(11, paladinCuriass.Bonus2Type);
        Assert.Equal(42, paladinCuriass.Bonus4);
        Assert.Equal(10, paladinCuriass.Bonus4Type);
        Assert.Equal(44.50, paladinCuriass.Utility);
        Assert.Equal("1", paladinCuriass.AllowedClasses);

        Assert.All(definition.Rewards.Items, reward => Assert.Contains(definition.Items, item => item.Id == reward.ItemId));
    }

    [Fact]
    public void PlayerFacingTextIsNaturalAndAllDialogueIsSubstantial()
    {
        XElement root = XDocument.Load(PathForQuest()).Root!;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        XElement[] spoken = root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue").ToArray();
        Assert.Equal(5, spoken.Length);
        Assert.All(spoken, element => Assert.True(element.Value.Length >= 400, $"Dialogue was only {element.Value.Length} characters."));

        foreach (XElement text in root.DescendantsAndSelf().Where(element =>
                     element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(root.Descendants("whisper-npc"));
        Assert.Empty(root.Descendants("dialog_choice_to_npc"));
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathForQuest());

    private static string PathForQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                   "albion-church-epic-50-passage-to-eternity-iv.quest.xml")))
            directory = directory.Parent;

        return directory == null
            ? throw new DirectoryNotFoundException("Passage to Eternity level-50 quest was not found.")
            : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                "albion-church-epic-50-passage-to-eternity-iv.quest.xml");
    }
}
