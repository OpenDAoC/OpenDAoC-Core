using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class PassageToEternityQuestTests
{
    private const string QuestId = "albion-church-epic-43-passage-to-eternity-i";
    private const string PaladinTrainer = "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string SisterDeane = "e9359d9a-a8ba-4ea3-9874-eb4c27e6b1f5";
    private const string TemplarName = "templar";
    private const string BertieDracon = "59a35560-fd55-4686-bbe3-df0bd31021e4";
    private const string TemplarAvenger = "5ed7d8dc-3b61-4d2a-b58a-455e2ec21d2f";
    private const string FocusGem = "albion_church_epic_43_templar_focus_gem";

    private static string QuestPath => FindRepositoryFile("albion-church-epic-43-passage-to-eternity-i.quest.xml");

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityOffersAndNextQuestMatchTheArchiveRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Passage to Eternity (Level 43)", definition.Name);
        Assert.Equal(9, definition.Version);
        Assert.Equal(43, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-45-passage-to-eternity-ii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-40-departed-fellowship");

        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);
        Assert.Equal(2, offers.Count);
        Assert.Equal(PaladinTrainer, offers["1"]);
        Assert.Equal(ClericTrainer, offers["6"]);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("6")]
    public void BothClassesBeginWithSisterDeane(string classId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal("01-deane", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", PaladinTrainer)).Matched);

        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", SisterDeane, Phrase: "new evil")).StepCompleted);
        Assert.Equal("02-templar", runtime.CurrentStepId);
    }

    [Theory]
    [InlineData("1", "05-triss", PaladinTrainer)]
    [InlineData("6", "05-winchell", ClericTrainer)]
    public void RuntimeFollowsTheSharedRouteThenReturnsToTheCorrectTrainer(string classId, string finalStepId, string finalTrainerId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        runtime.ApplyObjectiveSignal(new("whisper-npc", SisterDeane, Phrase: "new evil"));
        QuestDirectorProgressResult encounter = runtime.ApplyObjectiveSignal(new("interact-npc", "any-templar-instance", TargetName: TemplarName));
        Assert.True(encounter.Matched);
        Assert.False(encounter.StepCompleted);
        Assert.Equal("02-templar", runtime.CurrentStepId);

        QuestDirectorProgressResult templar = runtime.ApplyObjectiveSignal(new("kill", TargetName: "templar"));
        Assert.True(templar.StepCompleted);
        Assert.Contains(templar.Actions, action => action.Type == "give-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Equal("03-bertie", runtime.CurrentStepId);

        QuestDirectorProgressResult handoff = runtime.ApplyObjectiveSignal(new("deliver-item", BertieDracon, ItemId: FocusGem));
        Assert.False(handoff.StepCompleted);
        Assert.Equal("03-bertie", runtime.CurrentStepId);

        QuestDirectorProgressResult path = runtime.ApplyObjectiveSignal(new("whisper-npc", BertieDracon, Phrase: "path of purity"));
        Assert.True(path.StepCompleted);
        Assert.Contains(path.Actions, action => action.Type == "remove-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Contains(path.Actions, action => action.Type == "give-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Equal("04-avenger", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", TemplarAvenger)).StepCompleted);
        Assert.Equal(finalStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", classId == "1" ? ClericTrainer : PaladinTrainer)).Matched);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", finalTrainerId));
        Assert.True(completion.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void ObjectiveOrderUsesOneNameMatchedTemplarAndOneUniqueAvenger()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(
            new[]
            {
                "01-deane", "02-templar", "03-bertie",
                "04-avenger", "05-triss", "05-winchell"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorStep templarStep = definition.Steps.Single(step => step.Id == "02-templar");
        QuestDirectorObjective interaction = Assert.Single(templarStep.Objectives, objective => objective.Type == "interact-npc");
        Assert.Equal(TemplarName, interaction.Target);
        Assert.Equal("name", interaction.Match);

        QuestDirectorNpcBehavior witness = Assert.Single(templarStep.NpcBehaviors);
        Assert.Equal(TemplarName, witness.NpcId);
        Assert.Equal("name", witness.Match);
        NpcDirectorEventDefinition interactionEvent = Assert.Single(witness.Events, @event => @event.Type == NpcDirectorEventType.Interact);
        Assert.Contains(interactionEvent.Actions, action => action.Type == NpcDirectorActionType.StartAttack);

        QuestDirectorObjective templar = Assert.Single(templarStep.Objectives, objective => objective.Type == "kill");
        Assert.Equal("kill", templar.Type);
        Assert.Equal("templar", templar.Target);
        Assert.Equal("name", templar.Match);

        QuestDirectorStep bertieStep = definition.Steps.Single(step => step.Id == "03-bertie");
        QuestDirectorObjective pathWhisper = Assert.Single(bertieStep.Objectives, objective => objective.Type == "whisper-npc");
        Assert.Equal(BertieDracon, pathWhisper.Target);
        Assert.Equal("path of purity", pathWhisper.Phrase);
        Assert.Contains("[path of purity]", pathWhisper.Prompt, StringComparison.Ordinal);
        Assert.True(pathWhisper.Prompt.Length >= 400);

        QuestDirectorObjective avenger = definition.Steps.Single(step => step.Id == "04-avenger").Objectives.Single();
        Assert.Equal("kill", avenger.Type);
        Assert.Equal(TemplarAvenger, avenger.Target);
        Assert.Equal("id", avenger.Match);
    }

    [Fact]
    public void SisterDeaneUsesTheClickableNewEvilWhisper()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep deane = definition.Steps.Single(step => step.Id == "01-deane");
        QuestDirectorObjective whisper = Assert.Single(deane.Objectives);

        Assert.Equal("whisper-npc", whisper.Type);
        Assert.Equal(SisterDeane, whisper.Target);
        Assert.Equal("new evil", whisper.Phrase);
        Assert.Contains("[new evil]", whisper.Prompt, StringComparison.Ordinal);
        Assert.True(whisper.Prompt.Length >= 400);

        XElement response = XDocument.Load(QuestPath).Root!
            .Descendants("on-whisper")
            .Single(element => (string?)element.Attribute("phrase") == "new evil");
        Assert.True(response.Value.Length >= 400);
    }

    [Fact]
    public void BertieUsesTheClickablePathOfPurityWhisper()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep bertie = definition.Steps.Single(step => step.Id == "03-bertie");
        QuestDirectorNpcBehavior behavior = Assert.Single(bertie.NpcBehaviors);

        NpcDirectorEventDefinition whisper = Assert.Single(behavior.Events,
            @event => @event.Type == NpcDirectorEventType.Whisper && @event.Phrase == "path of purity");
        Assert.Contains(whisper.Actions, action => action.Type == NpcDirectorActionType.SayToPlayer);

        XElement response = XDocument.Load(QuestPath).Root!
            .Descendants("on-whisper")
            .Single(element => (string?)element.Attribute("phrase") == "path of purity");
        Assert.True(response.Value.Length >= 400);
    }

    [Fact]
    public void FocusGemHasReachableAcquisitionDeliveryAndAbandonmentCleanup()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Contains(definition.Steps.Single(step => step.Id == "02-templar").OnComplete,
            action => action.Type == "give-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Contains(definition.Steps.Single(step => step.Id == "03-bertie").Objectives,
            objective => objective.Type == "deliver-item" && objective.Target == BertieDracon && objective.ItemId == FocusGem);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-bertie").OnComplete,
            action => action.Type == "remove-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "03-bertie").OnComplete,
            action => action.Type == "give-item" && action.Value == FocusGem && action.Amount == 1);
        Assert.Single(definition.OnAbandon,
            action => action.Type == "remove-item" && action.Value == FocusGem && action.Amount == 1);
    }

    [Fact]
    public void RewardsPreserveArchiveNamesStatsAndClassMapping()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(2069325888, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_43_ring_defiant_soul" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_43_ring_iron_will" && reward.ClassName == "1");

        QuestDirectorItemDefinition clericRing = definition.Items.Single(item => item.Id == "albion_church_epic_43_ring_defiant_soul");
        Assert.Equal("Ring of Defiant Soul", clericRing.Name);
        Assert.Equal("ringofarawn", clericRing.TemplateId);
        Assert.Equal(45, clericRing.Stats!.Level);
        Assert.Equal(32.00, clericRing.Stats.Utility);
        Assert.Equal(1, clericRing.Stats.Realm);
        Assert.Equal("6", clericRing.Stats.AllowedClasses);

        QuestDirectorItemDefinition paladinRing = definition.Items.Single(item => item.Id == "albion_church_epic_43_ring_iron_will");
        Assert.Equal(44.00, paladinRing.Stats!.Utility);
        Assert.Equal(1, paladinRing.Stats.Realm);
        Assert.Equal("1", paladinRing.Stats.AllowedClasses);
    }

    [Fact]
    public void PlayerFacingTextIsNaturalAndAllDialogueIsSubstantial()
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

        Assert.DoesNotContain(root.Descendants("notes"), notes => notes.Value.Contains('[', StringComparison.Ordinal) || notes.Value.Contains(']', StringComparison.Ordinal));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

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
