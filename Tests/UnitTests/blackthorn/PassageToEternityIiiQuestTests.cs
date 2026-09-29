using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class PassageToEternityIiiQuestTests
{
    private const string QuestId = "albion-church-epic-48-passage-to-eternity-iii";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string SisterDeane = "e9359d9a-a8b4-4ea3-9874-eb4c27e6b1f5";
    private const string BertieDracon = "59a35560-fd55-4686-bbe3-df0bd31021e4";
    private const string Ainsliee = "f2006e5b-2d6d-4282-9878-6cb72b759471";
    private const string EyeOfArawn = "c78dd703-d391-42b9-b510-284f204efaeb";
    private const string Axton = "f0cb399d-06dc-4c83-93a4-e9fee8b4574b";
    private const string AcleeMarlow = "3220c2ad-b111-4afa-8063-6e581755ffe7";
    private const string GramNechten = "c2ce5321-41a7-4c2f-acc0-ae18d7a8602e";
    private const string BlueMan = "add83339-d01b-46f3-a3c4-6c9de5b93907";
    private const string Eadberth = "1fed240f-6d39-446e-923a-d2376f266e67";
    private const string Roben = "epic-albion-roben-fraomar";

    private const string EyeItem = "albion_church_epic_48_eye_arawn";
    private const string RingItem = "albion_church_epic_48_aclee_ring";
    private const string GlyphItem = "albion_church_epic_48_glyph";
    private const string MessageItem = "albion_church_epic_48_eadberth_message";

    private static string QuestPath => FindRepositoryFile("albion-church-epic-48-passage-to-eternity-iii.quest.xml");

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityOffersAndNextQuestMatchTheArchiveRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Passage to Eternity (Level 48)", definition.Name);
        Assert.Equal(4, definition.Version);
        Assert.Equal(48, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-50-passage-to-eternity-iv", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-45-passage-to-eternity-ii");

        Assert.Equal(2, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == PaladinTrainer && offer.ClassName == "1");
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == ClericTrainer && offer.ClassName == "6");
        Assert.Equal(
            new[]
            {
                "00-paladin-trainer", "00-cleric-trainer", "01-deane", "02-bertie", "03-ainsliee",
                "04-eye", "05-return-eye", "06-axton", "07-aclee", "08-gram", "09-blue-man",
                "10-search", "11-glyph", "12-eadberth", "13-roben"
            },
            definition.Steps.Select(step => step.Id));
        Assert.Equal("Speak with Lady Triss, your Paladin trainer, in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Speak with Lady Winchell, your Cleric trainer, in Camelot.", definition.Steps[1].Goal);
        Assert.Contains(definition.Steps[0].Conditions, condition => condition.Type == "class" && condition.Value == "1");
        Assert.Contains(definition.Steps[1].Conditions, condition => condition.Type == "class" && condition.Value == "6");
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", PaladinTrainer)]
    [InlineData("6", "00-cleric-trainer", ClericTrainer)]
    public void RuntimeSelectsTheCorrectClassTrainerBranch(string classId, string firstStepId, string trainerId)
    {
        QuestDirectorRuntimeState runtime = new(
            Load(),
            conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        string wrongTrainer = classId == "1" ? ClericTrainer : PaladinTrainer;
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainer)).Matched);
        Assert.Equal("01-deane", runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).CurrentStepId);
    }

    [Fact]
    public void BlueManRouteRequiresOnlyTheBlueManBeforeSearching()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep blueMan = definition.Steps.Single(step => step.Id == "09-blue-man");
        QuestDirectorStep search = definition.Steps.Single(step => step.Id == "10-search");

        Assert.Equal(1, blueMan.RequiredObjectives);
        QuestDirectorObjective blueManObjective = Assert.Single(blueMan.Objectives, objective => objective.Type == "kill" && objective.Match == "id");
        Assert.Equal(BlueMan, blueManObjective.Target);
        Assert.DoesNotContain(blueMan.Objectives, objective => objective.Type == "kill" && objective.Match == "name");
        Assert.DoesNotContain(blueMan.Objectives, objective => objective.Type == "enter-area");
        Assert.Equal("Search inside the cave for the Glyph of the Beholder.", search.Goal);
        Assert.Contains(search.Objectives, objective => objective.Type == "timer" && objective.Target == "search-blue-man-cave");

        QuestDirectorRuntimeState runtime = new(definition, currentStepId: "09-blue-man");
        QuestDirectorProgressResult killed = runtime.ApplyObjectiveSignal(new("kill", BlueMan));
        Assert.True(killed.StepCompleted);
        Assert.Equal("10-search", runtime.CurrentStepId);
        Assert.Contains(killed.Actions, action => action.Type == "start-timer" && action.Target == "search-blue-man-cave");

        QuestDirectorProgressResult searched = runtime.ApplyObjectiveSignal(new("timer", "search-blue-man-cave", Amount: 60000));
        Assert.True(searched.StepCompleted);
        Assert.Contains(searched.Actions, action => action.Type == "give-item" && action.Value == GlyphItem && action.Amount == 1);
        Assert.Equal("11-glyph", runtime.CurrentStepId);
    }

    [Fact]
    public void ProductionEadberthRowRequiresOneInteraction()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep eadberth = definition.Steps.Single(step => step.Id == "12-eadberth");

        Assert.Equal(1, eadberth.RequiredObjectives);
        Assert.Single(eadberth.Objectives, objective => objective.Type == "interact-npc" && objective.Target == Eadberth);
        Assert.Single(eadberth.NpcBehaviors, behavior => behavior.NpcId == Eadberth);

        QuestDirectorRuntimeState runtime = new(definition, currentStepId: "12-eadberth");
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("interact-npc", Eadberth));
        Assert.True(completed.StepCompleted);
        Assert.Contains(completed.Actions, action => action.Type == "give-item" && action.Value == MessageItem && action.Amount == 1);
        Assert.Equal("13-roben", runtime.CurrentStepId);
    }

    [Fact]
    public void QuestItemsHaveReachableLifecycleAndCompletionHasNoUnsupportedItemReward()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Steps.Single(step => step.Id == "04-eye").OnComplete,
            action => action.Type == "give-item" && action.Value == EyeItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "05-return-eye").Objectives,
            objective => objective.Type == "deliver-item" && objective.Target == Ainsliee && objective.ItemId == EyeItem);
        Assert.Contains(definition.Steps.Single(step => step.Id == "05-return-eye").OnComplete,
            action => action.Type == "remove-item" && action.Value == EyeItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "05-return-eye").OnComplete,
            action => action.Type == "give-item" && action.Value == EyeItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "06-axton").OnComplete,
            action => action.Type == "remove-item" && action.Value == EyeItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "07-aclee").OnComplete,
            action => action.Type == "give-item" && action.Value == RingItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "08-gram").OnComplete,
            action => action.Type == "remove-item" && action.Value == RingItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "11-glyph").OnComplete,
            action => action.Type == "remove-item" && action.Value == GlyphItem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "13-roben").OnComplete,
            action => action.Type == "remove-item" && action.Value == MessageItem && action.Amount == 1);

        Assert.Equal(5958637977, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Empty(definition.Rewards.Items);
        Assert.Equal(
            new[] { EyeItem, RingItem, GlyphItem, MessageItem },
            definition.OnAbandon.Where(action => action.Type == "remove-item").Select(action => action.Value));
    }

    [Fact]
    public void PlayerFacingTextAndDialogueMeetQuestDirectorContracts()
    {
        XElement root = XDocument.Load(QuestPath).Root!;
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

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    private static string FindRepositoryFile(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                   "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", fileName)))
            directory = directory.Parent;

        return directory == null
            ? throw new DirectoryNotFoundException($"Quest file '{fileName}' was not found.")
            : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", fileName);
    }
}
