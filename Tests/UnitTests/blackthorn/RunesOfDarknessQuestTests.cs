using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class RunesOfDarknessQuestTests
{
    private const string Runemaster = "29";
    private const string Bonedancer = "30";
    private const string Signa = "e647a16f-00f3-4975-a0a9-7ec16848d02d";
    private const string Skal = "cc9007f7-3686-4899-ba6d-2bb45e0ea759";
    private const string Litenberg = "270717ca-ecf2-4ac7-b4bc-1932a0eb2b09";
    private const string Willow = "7bcbe051-9919-4ebf-9a70-8f6b9ef0cf4a";
    private const string Eirik = "d3527e2c-6977-42be-ab1f-d0c0e18efe8f";
    private const string Branch = "midgard_mystic_epic_11_lone_weeping_willow_branch";
    private const string RunicStaff = "midgard_mystic_epic_11_runes_of_darkness_usable_29";
    private const string BonedStaff = "midgard_mystic_epic_11_runes_of_darkness_usable_30";

    private static string QuestPath => FindRepositoryFile("midgard-mystic-epic-11-runes-of-darkness.quest.xml");
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityRouteAndRewardsMatchTheArchiveAndVerifiedAnchors()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("midgard-mystic-epic-11-runes-of-darkness", definition.Id);
        Assert.Equal("Epic - Runes of Darkness", definition.Name);
        Assert.Equal(5, definition.Version);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Signa, definition.StartNpcId);
        Assert.Equal("midgard-mystic-epic-15-grenlock-clan", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "29, 30");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-epic-07-traveler-s-way");

        Dictionary<string, string> offers = definition.OfferNpcs.ToDictionary(offer => offer.ClassName, offer => offer.NpcId);
        Assert.Equal(Signa, offers[Runemaster]);
        Assert.Equal(Skal, offers[Bonedancer]);
        Assert.Equal(new[] { "speak-with-signa", "speak-with-skal", "speak-with-litenberg", "cut-the-willow-branch", "bring-the-branch-to-eirik" }, definition.Steps.Select(step => step.Id));
        Assert.Equal(Runemaster, definition.Steps[0].Conditions.Single().Value);
        Assert.Equal(Bonedancer, definition.Steps[1].Conditions.Single().Value);
        Assert.Contains("Signa", definition.Steps[0].Goal, StringComparison.Ordinal);
        Assert.Contains("Runemaster", definition.Steps[0].Goal, StringComparison.Ordinal);
        Assert.Contains("Skal", definition.Steps[1].Goal, StringComparison.Ordinal);
        Assert.Contains("Bonedancer", definition.Steps[1].Goal, StringComparison.Ordinal);

        QuestDirectorObjective directions = Assert.Single(definition.Steps[2].Objectives);
        Assert.Equal("whisper-npc", directions.Type);
        Assert.Equal(Litenberg, directions.Target);
        Assert.Equal("a branch", directions.Phrase);
        Assert.Contains("[a branch]", directions.Prompt, StringComparison.Ordinal);
        QuestDirectorObjective kill = Assert.Single(definition.Steps[3].Objectives, objective => objective.Type == "kill");
        Assert.Equal(Willow, kill.Target);
        Assert.Equal("id", kill.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Match == "name");
        Assert.Single(definition.Steps[4].Objectives, objective => objective.Type == "deliver-item" && objective.Target == Eirik && objective.ItemId == Branch);

        Assert.Equal(15928, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == RunicStaff && reward.ClassName == Runemaster);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == BonedStaff && reward.ClassName == Bonedancer);

        QuestDirectorItemStats runic = definition.Items.Single(item => item.Id == RunicStaff).Stats!;
        Assert.Equal("dbe_658683", definition.Items.Single(item => item.Id == RunicStaff).TemplateId);
        Assert.Equal(51, runic.DpsAf);
        Assert.Equal(45, runic.SpeedAbs);
        Assert.Equal(12, runic.Weight);
        Assert.Equal(120, runic.Bonus2Type);
        Assert.Equal(121, runic.Bonus3Type);
        Assert.Equal(122, runic.Bonus4Type);
        Assert.Equal(Runemaster, runic.AllowedClasses);

        QuestDirectorItemStats boned = definition.Items.Single(item => item.Id == BonedStaff).Stats!;
        Assert.Equal("dbe_845005", definition.Items.Single(item => item.Id == BonedStaff).TemplateId);
        Assert.Equal(44, boned.SpeedAbs);
        Assert.Equal(138, boned.Bonus4Type);
        Assert.Equal(Bonedancer, boned.AllowedClasses);
    }

    [Theory]
    [InlineData(Runemaster, "speak-with-signa", Signa, "Runemaster")]
    [InlineData(Bonedancer, "speak-with-skal", Skal, "Bonedancer")]
    public void RuntimeSelectsOnlyTheMatchingTrainerAndContinuesToLitenberg(string classId, string trainerStepId, string trainerNpcId, string className)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(className, runtime.CurrentStep.Goal, StringComparison.Ordinal);
        foreach (string trainer in new[] { Signa, Skal })
            if (!string.Equals(trainer, trainerNpcId, StringComparison.Ordinal))
                Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainer)).Matched);

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(result.StepCompleted);
        Assert.Contains(result.Actions, action => action.Type == "say" && action.Text.Length >= 400);
        Assert.Equal("speak-with-litenberg", runtime.CurrentStepId);
    }

    [Fact]
    public void ItemAcquisitionDeliveryConsumptionAndAbandonmentAreOrdered()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Single(definition.Steps[3].OnComplete, action => action.Type == "give-item" && action.Value == Branch && action.Amount == 1);
        Assert.Single(definition.Steps[4].OnComplete, action => action.Type == "remove-item" && action.Value == Branch && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Branch && action.Amount == 1);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Branch));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == Branch));

        QuestDirectorRuntimeState runtime = NewRuntime(Runemaster);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Signa)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Litenberg, Phrase: "a branch")).StepCompleted);
        QuestDirectorProgressResult kill = runtime.ApplyObjectiveSignal(new("kill", Willow));
        Assert.True(kill.StepCompleted);
        Assert.Contains(kill.Actions, action => action.Type == "give-item" && action.Value == Branch && action.Amount == 1);
        QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", Eirik, ItemId: Branch));
        Assert.True(delivery.StepCompleted);
        Assert.Contains(delivery.Actions, action => action.Type == "remove-item" && action.Value == Branch && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
    }

    [Fact]
    public void PlayerTextStructureAndDialogueMeetQuestDirectorRules()
    {
        XDocument xml = XDocument.Load(QuestPath);
        XElement root = xml.Root!;
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));

        foreach (XElement element in root.Descendants().Where(element =>
                     element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "complete-quest" or "message"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("npcId", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Quest Director", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("region ID", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(root.Descendants("step"), step => Assert.NotEmpty(step.Element("objectives")!.Elements()));
        Assert.DoesNotContain(root.Descendants("kill"), kill => kill.Attribute("target") != null);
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
