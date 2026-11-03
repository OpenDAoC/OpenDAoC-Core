using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class ListOfDenialQuestTests
{
    private const string QuestFile = "albion-church-epic-11-list-of-denial.quest.xml";
    private const string ClericTrainer = "f7732987-a055-4f00-a88e-7996baaba927";
    private const string ScribeVeral = "7f8d2499-568c-483e-a255-eebdaa09e8c0";
    private const string BattlePlans = "quest_battle_plans";

    [Fact]
    public void PreservesIdentityTrainerOffersAndCanonicalRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("albion-church-epic-11-list-of-denial", definition.Id);
        Assert.Equal("Epic - List of Denial", definition.Name);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(ClericTrainer, definition.StartNpcId);
        Assert.Equal("albion-church-epic-15-abolishment-of-sacrifice", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-07-church-aid");
        Assert.Single(definition.OfferNpcs);
        Assert.Equal(ClericTrainer, definition.OfferNpcs[0].NpcId);
        Assert.Equal(string.Empty, definition.OfferNpcs[0].ClassName);
        Assert.Equal(
            new[] { "00-lady-winchell", "defeat-the-convert-guards", "return-the-plans", "speak-with-scribe-veral" },
            definition.Steps.Select(step => step.Id));

        Assert.Equal("Speak with Lady Winchell in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Defeat two convert guards in Camelot Hills.", definition.Steps[1].Goal);
        Assert.Equal("Give Battle Plans to Lady Winchell in Camelot.", definition.Steps[2].Goal);
        Assert.Equal("Speak with Scribe Veral in Camelot.", definition.Steps[3].Goal);

        QuestDirectorObjective guards = Assert.Single(definition.Steps[1].Objectives);
        Assert.Equal("kill", guards.Type);
        Assert.Equal("convert guard", guards.Target);
        Assert.Equal("name", guards.Match);
        Assert.Equal(2, guards.Count);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "kill" && objective.Target.Contains("Dwarven Priest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(definition.Steps[2].Objectives, objective =>
            objective.Type == "deliver-item" && objective.Target == ClericTrainer && objective.ItemId == BattlePlans);
        Assert.Contains(definition.Steps[3].Objectives, objective =>
            objective.Type == "interact-npc" && objective.Target == ScribeVeral);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("6")]
    public void RoutesEachClassThroughLadyWinchellAndSharedObjectives(string classId)
    {
        QuestDirectorRuntimeState runtime = NewRuntime(classId);

        Assert.Equal("00-lady-winchell", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", ClericTrainer)).StepCompleted);
        Assert.Equal("defeat-the-convert-guards", runtime.CurrentStepId);

        QuestDirectorProgressResult firstGuard = runtime.ApplyObjectiveSignal(
            new("kill", TargetName: "convert guard"));
        Assert.True(firstGuard.Matched);
        Assert.False(firstGuard.StepCompleted);
        Assert.Equal("defeat-the-convert-guards", runtime.CurrentStepId);

        QuestDirectorProgressResult secondGuard = runtime.ApplyObjectiveSignal(
            new("kill", TargetName: "convert guard"));
        Assert.True(secondGuard.StepCompleted);
        Assert.Contains(secondGuard.Actions, action => action.Type == "give-item" && action.Value == BattlePlans && action.Amount == 1);
        Assert.Equal("return-the-plans", runtime.CurrentStepId);

        QuestDirectorProgressResult planReturn = runtime.ApplyObjectiveSignal(
            new("deliver-item", ClericTrainer, ItemId: BattlePlans));
        Assert.True(planReturn.StepCompleted);
        Assert.Contains(planReturn.Actions, action => action.Type == "remove-item" && action.Value == BattlePlans && action.Amount == 1);
        Assert.Equal("speak-with-scribe-veral", runtime.CurrentStepId);

        QuestDirectorProgressResult completion = runtime.ApplyObjectiveSignal(new("interact-npc", ScribeVeral));
        Assert.True(completion.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void OwnsAndCleansUpTheBattlePlansExactlyOnce()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep combat = definition.Steps.Single(step => step.Id == "defeat-the-convert-guards");
        QuestDirectorStep delivery = definition.Steps.Single(step => step.Id == "return-the-plans");

        Assert.Single(combat.OnComplete, action => action.Type == "give-item" && action.Value == BattlePlans && action.Amount == 1);
        Assert.Single(delivery.OnComplete, action => action.Type == "remove-item" && action.Value == BattlePlans && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == BattlePlans && action.Amount == 1);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete)
            .Count(action => action.Type == "give-item" && action.Value == BattlePlans));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete)
            .Count(action => action.Type == "remove-item" && action.Value == BattlePlans));
    }

    [Fact]
    public void PreservesVerifiedRewardMappingAndOverridesArchiveStats()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(76000, definition.Rewards.Experience);
        Assert.Equal(1500, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_11_helm_of_the_observant" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_11_bracer_of_the_stoic_defender" && reward.ClassName == "1");

        QuestDirectorItemDefinition helm = definition.Items.Single(item => item.Id == "albion_church_epic_11_helm_of_the_observant");
        Assert.Equal("BT_Arachnid_Veil693", helm.TemplateId);
        Assert.Equal(1236, helm.Model);
        Assert.NotNull(helm.Stats);
        Assert.Equal(26, helm.Stats!.DpsAf);
        Assert.Equal(19, helm.Stats.SpeedAbs);
        Assert.Equal(34, helm.Stats.ObjectType);
        Assert.Equal(21, helm.Stats.ItemType);
        Assert.Equal(24, helm.Stats.Weight);
        Assert.Equal(6, helm.Stats.Bonus1);
        Assert.Equal(2, helm.Stats.Bonus1Type);
        Assert.Equal(6, helm.Stats.Bonus2);
        Assert.Equal(6, helm.Stats.Bonus2Type);
        Assert.Equal(2, helm.Stats.Bonus3);
        Assert.Equal(17, helm.Stats.Bonus3Type);
        Assert.Equal(2, helm.Stats.Bonus4);
        Assert.Equal(196, helm.Stats.Bonus4Type);
        Assert.Equal("6", helm.Stats.AllowedClasses);

        QuestDirectorItemDefinition bracer = definition.Items.Single(item => item.Id == "albion_church_epic_11_bracer_of_the_stoic_defender");
        Assert.Equal("BT_Spectral_Bracer709", bracer.TemplateId);
        Assert.Equal(598, bracer.Model);
        Assert.NotNull(bracer.Stats);
        Assert.Equal(10, bracer.Stats!.Weight);
        Assert.Equal(5, bracer.Stats.Bonus);
        Assert.Equal(6, bracer.Stats.Bonus1);
        Assert.Equal(1, bracer.Stats.Bonus1Type);
        Assert.Equal(6, bracer.Stats.Bonus2);
        Assert.Equal(3, bracer.Stats.Bonus2Type);
        Assert.Equal(1, bracer.Stats.Bonus3);
        Assert.Equal(13, bracer.Stats.Bonus3Type);
        Assert.Equal(16, bracer.Stats.Bonus4);
        Assert.Equal(10, bracer.Stats.Bonus4Type);
        Assert.Equal(7, bracer.Stats.BonusLevel);
        Assert.Equal("1", bracer.Stats.AllowedClasses);
    }

    [Fact]
    public void MeetsDialogueAndPlayerFacingTextContracts()
    {
        string path = FindQuestPath();
        XElement root = XDocument.Load(path).Root!;

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(root), issue =>
            issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(root.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), dialogue =>
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was {dialogue.Value.Length} characters."));

        IEnumerable<XElement> playerFacingText = root.DescendantsAndSelf().Where(element => element.Name.LocalName is
            "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest");
        foreach (XElement text in playerFacingText)
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("match=", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("Lady Triss", root.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("d72edf22-b0b0-4026-858e-2a9aef82b4d5", root.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static QuestDirectorRuntimeState NewRuntime(string classId) =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null)
        {
            string candidate = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", QuestFile);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find {QuestFile}.");
    }
}
