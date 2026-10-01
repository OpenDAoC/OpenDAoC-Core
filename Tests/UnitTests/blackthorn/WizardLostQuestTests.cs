using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class WizardLostQuestTests
{
    private const string QuestId = "albion-defenders-epic-15-wizard-lost";
    private const string LadyNimue = "99992215";
    private const string Olorustos = "5a9b08ca-7514-40b5-898e-edd112e5e2c1";
    private const string ScribeEril = "129b46a0-c653-4276-a694-aad94c137353";
    private const string Cynwik = "829c7123-4cbf-4656-b4d0-b317d8c6aa16";
    private const string MagessIslia = "8a0815d6-51a2-4320-b2df-a6b5670720a8";
    private const string Box = "albion_defenders_epic_15_green_witch_box";

    [Fact]
    public void PreservesIdentityEligibilityAndVerifiedRouteOrder()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Wizard Lost", definition.Name);
        Assert.Equal(7, definition.Version);
        Assert.Equal(LadyNimue, definition.StartNpcId);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-active" && condition.Value == "albion-defenders-epic-15-legend-of-the-lake-i");
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(91920, definition.Rewards.Experience);
        Assert.Equal(300, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);

        Assert.Equal(
            new[] { "ask-about-merlin", "speak-with-olorustos", "speak-with-eril", "speak-with-cynwik", "return-to-olorustos", "consult-magess-islia", "ask-islia-about-plane", "confront-green-witch", "return-the-box" },
            definition.Steps.Select(step => step.Id));
        Assert.Equal(LadyNimue, definition.Steps[0].Objectives.Single().Target);
        Assert.Equal(Olorustos, definition.Steps[1].Objectives.Single().Target);
        Assert.Equal(ScribeEril, definition.Steps[2].Objectives.Single().Target);
        Assert.Equal(Cynwik, definition.Steps[3].Objectives.Single().Target);
        Assert.Equal(Olorustos, definition.Steps[4].Objectives.Single().Target);
        Assert.Equal(MagessIslia, definition.Steps[5].Objectives.Single().Target);
        Assert.Equal(MagessIslia, definition.Steps[6].Objectives.Single().Target);
    }

    [Fact]
    public void UsesOneNameMatchedGreenWitchAndVerifiedQuestItemLifecycle()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorObjective witch = definition.Steps[7].Objectives.Single();
        QuestDirectorItemDefinition item = Assert.Single(definition.Items);

        Assert.Equal("kill", witch.Type);
        Assert.Equal("Green Witch", witch.Target);
        Assert.Equal("name", witch.Match);
        Assert.Equal(Box, item.Id);
        Assert.Equal("Wizard Locked Box", item.Name);
        Assert.Equal(488, item.Model);
        Assert.Equal("Wizard_Locked_Box", item.TemplateId);
        Assert.Single(definition.Steps[7].OnComplete, action => action.Type == "give-item" && action.Value == Box);
        Assert.DoesNotContain(definition.Steps[8].OnComplete, action => action.Type == "remove-item" && action.Value == Box);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Box);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Box));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == Box));
    }

    [Fact]
    public void RuntimeFollowsTheArchiveRouteAndCompletesTheDeliveredBoxStep()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: _ => true);

        Assert.Equal("ask-about-merlin", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", LadyNimue, Phrase: "Merlin")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Olorustos, Phrase: "Merlin")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", ScribeEril, Phrase: "Merlin")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Cynwik, Phrase: "Merlin")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Olorustos)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", MagessIslia, Phrase: "Merlin")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", MagessIslia, Phrase: "plane")).StepCompleted);

        Assert.False(runtime.ApplyObjectiveSignal(new("kill", TargetName: "unrelated creature")).Matched);
        QuestDirectorProgressResult defeated = runtime.ApplyObjectiveSignal(new("kill", TargetName: "Green Witch"));
        Assert.True(defeated.StepCompleted);
        Assert.Contains(defeated.Actions, action => action.Type == "give-item" && action.Value == Box && action.Amount == 1);

        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", LadyNimue, ItemId: Box)).Matched);
        QuestDirectorProgressResult delivered = runtime.ApplyObjectiveSignal(new("deliver-item", MagessIslia, ItemId: Box));
        Assert.True(delivered.StepCompleted);
        Assert.False(delivered.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.True(runtime.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
    }

    [Fact]
    public void KeepsPlayerTextTechnicalMarkupFreeAndDialogueSubstantial()
    {
        XDocument document = XDocument.Load(FindQuestPath());
        XElement root = document.Root!;
        List<string> errors = [];

        foreach (XElement text in root.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"))
            if (text.Value.Contains('[') || text.Value.Contains(']')) errors.Add($"{text.Name.LocalName} contains bracket markup");

        foreach (XElement dialogue in root.Descendants("say-to-player"))
            if (dialogue.Value.Length < 400) errors.Add($"NPC dialogue is only {dialogue.Value.Length} characters");

        foreach (XElement prompt in root.Descendants("whisper-npc"))
            if (((string?)prompt.Attribute("prompt") ?? string.Empty).Length < 400) errors.Add("whisper prompt is shorter than 400 characters");

        foreach (QuestDirectorStructureIssue issue in QuestDirectorEpicStructureValidator.Validate(root).Where(issue => issue.Severity == QuestDirectorStructureSeverity.Error))
            errors.Add($"{issue.Code}: {issue.Message}");

        Assert.Empty(errors);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", "albion-defenders-epic-15-wizard-lost.quest.xml")))
            directory = directory.Parent;
        return directory == null
            ? throw new DirectoryNotFoundException("Could not find the Wizard Lost quest file.")
            : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", "albion-defenders-epic-15-wizard-lost.quest.xml");
    }
}
