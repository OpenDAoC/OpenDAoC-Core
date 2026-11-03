using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class LordOfDeceit48QuestTests
{
    private const string QuestId = "albion-shadows-epic-48-lord-of-deceit-iii";
    private const string NextQuestId = "albion-shadows-epic-50-lord-of-deceit-iv";
    private const string Agyfen = "15d9eccd-1c32-44a6-9c2e-40ced10783da";
    private const string Eadig = "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed";
    private const string Almund = "99992240";
    private const string Tatia = "28981c35-381d-4600-a37f-d3ec378b7855";
    private const string Charone = "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186";
    private const string Rhodri = "45d3ac8c-b693-4acf-af70-e0f36585e1d4";
    private const string Journal = "s48journal";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName,
                       "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                       "albion-shadows-epic-48-lord-of-deceit-iii.quest.xml")))
                directory = directory.Parent;
            return directory == null
                ? throw new DirectoryNotFoundException("Lord of Deceit level-48 quest file was not found.")
                : Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                    "albion-shadows-epic-48-lord-of-deceit-iii.quest.xml");
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    private static QuestDirectorRuntimeState NewRuntime(QuestDirectorDefinition definition, string classId, string? currentStepId = null) =>
        currentStepId == null
            ? new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId)
            : new(definition, currentStepId: currentStepId, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);

    private static QuestDirectorRuntimeState AdvanceToJournal(QuestDirectorDefinition definition, string classId = "13")
    {
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);
        string trainer = classId switch
        {
            "9" => Eadig,
            "11" => Almund,
            "12" => Tatia,
            "19" => Charone,
            _ => Agyfen
        };

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainer)).StepCompleted);
        Assert.Equal("02-rhodri", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri)).StepCompleted);
        QuestDirectorProgressResult defeated = runtime.ApplyObjectiveSignal(new("kill", TargetName: "ellyll seer"));
        Assert.True(defeated.StepCompleted);
        Assert.Contains(defeated.Actions, action => action.Type == "give-item" && action.Value == Journal && action.Amount == 1);
        Assert.Equal("04-journal-rhodri", runtime.CurrentStepId);
        return runtime;
    }

    [Fact]
    public void IdentityEligibilityOffersAndNextQuestUseTheArchiveRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Lord of Deceit (Level 48)", definition.Name);
        Assert.Equal(3, definition.Version);
        Assert.Equal(48, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Agyfen, definition.StartNpcId);
        Assert.Equal(NextQuestId, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19, 33");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-45-lord-of-deceit-ii");

        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Agyfen && npc.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Eadig && npc.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Almund && npc.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Tatia && npc.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == Charone && npc.ClassName == "19");

        QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(Path.Combine(Path.GetDirectoryName(QuestPath)!,
            "albion-shadows-epic-50-lord-of-deceit-iv.quest.xml"));
        Assert.Equal(NextQuestId, next.Id);
        Assert.Equal(50, next.MinLevel);
        Assert.NotEmpty(next.StartNpcId);
    }

    [Theory]
    [InlineData("13", "speak-with-cabalist-trainer", "Magus Agyfen", Agyfen)]
    [InlineData("9", "speak-with-infiltrator-trainer", "Master Eadig", Eadig)]
    [InlineData("11", "speak-with-mercenary-trainer", "Master Almund", Almund)]
    [InlineData("12", "speak-with-necromancer-trainer", "Tatia", Tatia)]
    [InlineData("19", "speak-with-reaver-trainer", "Charone", Charone)]
    public void EachClassSelectsItsVerifiedTrainerAndThenSharesTheRhodriRoute(string classId, string expectedStep, string trainerName, string trainerId)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = NewRuntime(definition, classId);

        Assert.Equal(expectedStep, runtime.CurrentStepId);
        Assert.Contains(trainerName, definition.Steps.Single(step => step.Id == expectedStep).Goal, StringComparison.Ordinal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        Assert.Equal(expectedStep, runtime.CurrentStepId);

        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerId));
        Assert.True(trainer.Matched);
        Assert.True(trainer.StepCompleted);
        Assert.Equal("02-rhodri", runtime.CurrentStepId);
    }

    [Fact]
    public void SeerUsesOneNameMatchedObjectiveAndAcquiresTheVerifiedJournal()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep seer = definition.Steps.Single(step => step.Id == "03-seer");
        QuestDirectorObjective objective = Assert.Single(seer.Objectives);

        Assert.Equal("kill", objective.Type);
        Assert.Equal("ellyll seer", objective.Target);
        Assert.Equal("name", objective.Match);
        Assert.Equal(1, objective.Count);
        Assert.Contains(seer.OnComplete, action => action.Type == "give-item" && action.Value == Journal && action.Amount == 1);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), candidate => candidate.Type == "kill" && candidate.Target.Contains("-", StringComparison.Ordinal));
    }

    [Fact]
    public void EitherArchiveJournalDeliveryTargetRequiresOnlyOneObjectiveAndConsumesItOnce()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep delivery = definition.Steps.Single(step => step.Id == "04-journal-rhodri");

        Assert.Equal(1, delivery.RequiredObjectives);
        Assert.Single(delivery.Objectives, objective => objective.Type == "deliver-item" && objective.Target == Rhodri && objective.ItemId == Journal);
        Assert.Single(delivery.OnComplete, action => action.Type == "remove-item" && action.Value == Journal && action.Amount == 1);

        QuestDirectorRuntimeState runtime = AdvanceToJournal(definition);
        QuestDirectorProgressResult deliveryResult = runtime.ApplyObjectiveSignal(new("deliver-item", Rhodri, Journal));
        Assert.True(deliveryResult.StepCompleted);
        Assert.Contains(deliveryResult.Actions, action => action.Type == "remove-item" && action.Value == Journal && action.Amount == 1);
        Assert.Equal("05-rhodri", runtime.CurrentStepId);
        QuestDirectorProgressResult final = runtime.ApplyObjectiveSignal(new("interact-npc", Rhodri));
        Assert.True(final.StepCompleted);
        Assert.False(final.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.True(runtime.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
    }

    [Fact]
    public void AbandonmentCleansOnlyTheQuestOwnedJournalAndRewardsMatchTheChapter()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Single(definition.Items, item => item.Id == Journal && item.Name == "Ellyllon Journal" && item.Model == 498);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Journal && action.Amount == 1);
        Assert.Equal(4290772992, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Empty(definition.Rewards.Items);
    }

    [Fact]
    public void PlayerFacingTextHasNoTechnicalMarkupAndDialogueIsSubstantial()
    {
        XDocument xml = XDocument.Load(QuestPath);
        string serialized = xml.ToString(SaveOptions.DisableFormatting);
        Assert.DoesNotContain("Tilian", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("9c99cb1d-193c-495e-9bb6-0720fa9a472e", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        string[] ordinaryText = ["summary", "story", "title", "description", "goal", "message", "complete-quest", "notes"];
        Assert.DoesNotContain(xml.Descendants().Where(element => ordinaryText.Contains(element.Name.LocalName, StringComparer.Ordinal)),
            element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.DoesNotContain(xml.Descendants().Where(element => ordinaryText.Contains(element.Name.LocalName, StringComparer.Ordinal)),
            element => element.Value.Contains("whisper-npc", StringComparison.OrdinalIgnoreCase) || element.Value.Contains("on-whisper", StringComparison.OrdinalIgnoreCase));

        IEnumerable<XElement> dialogue = xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response");
        Assert.NotEmpty(dialogue);
        Assert.All(dialogue, line => Assert.True(line.Value.Trim().Length >= 400, $"Dialogue is too short: {line.Value.Length}"));
    }
}
