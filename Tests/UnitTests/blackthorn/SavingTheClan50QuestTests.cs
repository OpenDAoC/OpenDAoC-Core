using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class SavingTheClan50QuestTests
{
    private const string Runemaster = "29";
    private const string Spiritmaster = "27";
    private const string Bonedancer = "30";
    private const string Signa = "e647a16f-00f3-4975-a0a9-7ec16848d02d";
    private const string Dyre = "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87";
    private const string Skal = "cc9007f7-3686-4899-ba6d-2bb45e0ea759";
    private const string Danica = "epic-midgard-mystic-danica";
    private const string Kelic = "epic-midgard-mystic-kelic";
    private const string Totem = "myst50totem";

    private static string QuestPath => FindRepositoryFile("midgard-mystic-epic-50-saving-the-clan-iv.quest.xml");
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityEligibilityOffersAndArchiveRouteUseVerifiedLiveAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("midgard-mystic-epic-50-saving-the-clan-iv", definition.Id);
        Assert.Equal("Epic - Saving the Clan (Level 50)", definition.Name);
        Assert.Equal(3, definition.Version);
        Assert.Equal(50, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Signa, definition.StartNpcId);
        Assert.Equal(string.Empty, definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 27, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-mystic-epic-48-saving-the-clan-iii");

        Assert.Equal(
            new[] { $"{Signa}:{Runemaster}", $"{Dyre}:{Spiritmaster}", $"{Skal}:{Bonedancer}" },
            definition.OfferNpcs.Select(offer => $"{offer.NpcId}:{offer.ClassName}"));
        Assert.Equal(
            new[] { "00-runemaster-trainer", "00-spiritmaster-trainer", "00-bonedancer-trainer", "01-danica", "02-kelic", "03-danica" },
            definition.Steps.Select(step => step.Id));

        Assert.Equal(Danica, definition.Steps.Single(step => step.Id == "01-danica").Objectives.Single().Target);
        QuestDirectorObjective kill = definition.Steps.Single(step => step.Id == "02-kelic").Objectives.Single();
        Assert.Equal("kill", kill.Type);
        Assert.Equal(Kelic, kill.Target);
        Assert.Equal("id", kill.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Match == "name");
        Assert.Equal(Danica, definition.Steps.Single(step => step.Id == "03-danica").Objectives.Single().Target);
        Assert.Equal(Totem, definition.Steps.Single(step => step.Id == "03-danica").Objectives.Single().ItemId);
    }

    [Theory]
    [InlineData(Runemaster, "00-runemaster-trainer", Signa, "Signa", "Runemaster")]
    [InlineData(Spiritmaster, "00-spiritmaster-trainer", Dyre, "Dyre", "Spiritmaster")]
    [InlineData(Bonedancer, "00-bonedancer-trainer", Skal, "Skal", "Bonedancer")]
    public void RuntimeSelectsOnlyTheMatchingTrainerAndContinuesToSharedDanicaStep(
        string classId, string openingStepId, string trainerId, string trainerName, string className)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(openingStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        Assert.Contains(className, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        foreach (string trainer in new[] { Signa, Dyre, Skal })
            if (!string.Equals(trainer, trainerId, StringComparison.Ordinal))
                Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainer)).Matched);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerId)).StepCompleted);
        Assert.Equal("01-danica", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Danica)).StepCompleted);
        Assert.Equal("02-kelic", runtime.CurrentStepId);
    }

    [Fact]
    public void KelicUsesOneExactObjectiveAndTheTotemLifecycleIsComplete()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep combat = definition.Steps.Single(step => step.Id == "02-kelic");
        QuestDirectorStep delivery = definition.Steps.Single(step => step.Id == "03-danica");

        Assert.Single(combat.OnComplete, action => action.Type == "give-item" && action.Value == Totem && action.Amount == 1);
        Assert.Single(delivery.OnComplete, action => action.Type == "remove-item" && action.Value == Totem && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Totem && action.Amount == 1);
        Assert.Single(definition.Items, item => item.Id == Totem);
        Assert.Equal(18, definition.Rewards.Items.Count);
        Assert.Equal(18, definition.Items.Count(item => item.Id != Totem));

        QuestDirectorRuntimeState runtime = NewRuntime(Runemaster);
        runtime.ApplyObjectiveSignal(new("interact-npc", Signa));
        runtime.ApplyObjectiveSignal(new("interact-npc", Danica));
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "unrelated-kelic")).Matched);
        QuestDirectorProgressResult killed = runtime.ApplyObjectiveSignal(new("kill", Kelic));
        Assert.True(killed.StepCompleted);
        Assert.Contains(killed.Actions, action => action.Type == "give-item" && action.Value == Totem && action.Amount == 1);

        QuestDirectorProgressResult delivered = runtime.ApplyObjectiveSignal(new("deliver-item", Danica, ItemId: Totem));
        Assert.True(delivered.StepCompleted);
        Assert.Contains(delivered.Actions, action => action.Type == "remove-item" && action.Value == Totem && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
    }

    [Fact]
    public void RewardMappingAndVerifiedOverridesAreExplicit()
    {
        QuestDirectorDefinition definition = Load();
        Dictionary<string, string[]> expected = new()
        {
            [Runemaster] = new[] { "myst50rune-arms", "myst50rune-boots", "myst50rune-gloves", "myst50rune-helm", "myst50rune-legs", "myst50rune-vest" },
            [Spiritmaster] = new[] { "myst50spirit-arms", "myst50spirit-boots", "myst50spirit-gloves", "myst50spirit-helm", "myst50spirit-legs", "myst50spirit-vest" },
            [Bonedancer] = new[] { "myst50bone-arms", "myst50bone-boots", "myst50bone-gloves", "myst50bone-helm", "myst50bone-legs", "myst50bone-vest" }
        };

        foreach (KeyValuePair<string, string[]> pair in expected)
            Assert.Equal(pair.Value, definition.Rewards.Items.Where(item => item.ClassName == pair.Key).Select(item => item.ItemId));

        QuestDirectorItemDefinition spiritVest = definition.Items.Single(item => item.Id == "myst50spirit-vest");
        Assert.Equal("SpiritmasterEpicVest", spiritVest.TemplateId);
        Assert.Equal(55448, spiritVest.Stats!.SpellId);
        Assert.Equal(3, spiritVest.Stats.Charges);
        Assert.Equal(46.70, spiritVest.Stats.Utility);
        Assert.Equal("27", spiritVest.Stats.AllowedClasses);

        QuestDirectorItemDefinition boneHelm = definition.Items.Single(item => item.Id == "myst50bone-helm");
        Assert.Equal(86, boneHelm.Stats!.Bonus3Type);
        Assert.Equal(56.70, boneHelm.Stats.Utility);
        Assert.Equal("30", boneHelm.Stats.AllowedClasses);
    }

    [Fact]
    public void PlayerTextAndDialogueMeetTheQuestDirectorContract()
    {
        XElement root = XDocument.Load(QuestPath).Root!;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement speech in root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"))
            Assert.True(speech.Value.Trim().Length >= 400, $"Speech is too short: {speech.Value.Trim().Length} characters.");

        foreach (XElement text in root.Descendants().Where(element => element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("region ID", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", text.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static string FindRepositoryFile(string fileName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", fileName);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException(fileName);
    }
}
