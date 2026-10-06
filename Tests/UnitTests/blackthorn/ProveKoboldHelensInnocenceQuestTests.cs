using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class ProveKoboldHelensInnocenceQuestTests
{
    private const string ClassId = "27";
    private const string Dyre = "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87";
    private const string Sarry = "90d56969-7c20-4b74-838c-ab51db887c03";
    private const string Litenberg = "270717ca-ecf2-4ac7-b4bc-1932a0eb2b09";
    private const string Helen = "epic-midgard-kobold-helen";
    private const string Escort = "epic-midgard-helen-escort-sentry";
    private const string Flesh = "midgard_mystic_epic_11_tattered_dirge_flesh";
    private const string Staff = "midgard_mystic_epic_11_prove_kobold_helens_innocence_spirit_staff";

    private static string QuestPath => FindRepositoryFile("midgard-mystic-epic-11-prove-kobold-helens-innocence.quest.xml");
    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    [Fact]
    public void IdentityAnchorsRewardAndItemStatsMatchTheVerifiedSpiritmasterRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal("midgard-mystic-epic-11-prove-kobold-helens-innocence", definition.Id);
        Assert.Equal("Epic - Prove Kobold Helen's Innocence", definition.Name);
        Assert.Equal(5, definition.Version);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Dyre, definition.StartNpcId);
        Assert.Equal("midgard-mystic-epic-15-grenlock-clan", definition.NextQuestId);
        Assert.Contains(definition.OfferNpcs, offer => offer.NpcId == Dyre && offer.ClassName == ClassId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class" && condition.Value == ClassId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-epic-07-traveler-s-way");

        Assert.Equal(new[] { "speak-with-dyre", "hear-sarrys-plea", "seek-litenbergs-permission", "hear-helens-defense", "unmask-the-dirge", "prove-helens-innocence", "receive-helens-thanks" }, definition.Steps.Select(step => step.Id));
        QuestDirectorObjective dirge = Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill");
        Assert.Equal("Kobold Dirge", dirge.Target);
        Assert.Equal("name", dirge.Match);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target.Contains("dd66b81a", StringComparison.OrdinalIgnoreCase));
        Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == Escort && objective.ItemId == Flesh);

        QuestDirectorItemDefinition rewardItem = definition.Items.Single(item => item.Id == Staff);
        Assert.Equal("dbe_552010", rewardItem.TemplateId);
        Assert.Equal(327, rewardItem.Model);
        Assert.Equal(11, rewardItem.Stats!.Level);
        Assert.Equal(45, rewardItem.Stats.SpeedAbs);
        Assert.Equal(12, rewardItem.Stats.Weight);
        Assert.Equal(10, rewardItem.Stats.Bonus1);
        Assert.Equal(120, rewardItem.Stats.Bonus1Type);
        Assert.Equal(121, rewardItem.Stats.Bonus2Type);
        Assert.Equal(137, rewardItem.Stats.Bonus3Type);
        Assert.Equal(196, rewardItem.Stats.Bonus4Type);
        Assert.Equal(ClassId, rewardItem.Stats.AllowedClasses);
        Assert.Equal(67584, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == Staff && reward.ClassName == ClassId && reward.Count == 1);
    }

    [Fact]
    public void RuntimeFollowsTrainerDialogueInvestigationKillDeliveryAndHelenResolution()
    {
        QuestDirectorRuntimeState runtime = NewRuntime();

        Assert.Equal("speak-with-dyre", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Dyre)).StepCompleted);
        Assert.Equal("hear-sarrys-plea", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Sarry, Phrase: "wrong phrase")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Sarry, Phrase: "attacking travelers")).ObjectiveCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Sarry, Phrase: "speak with Sentry Litenberg")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Litenberg, Phrase: "wish her to live")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Helen)).StepCompleted);

        Assert.False(runtime.ApplyObjectiveSignal(new("kill", Target: "dd66b81a-0f7a-4480-ab58-5519cfa6b612")).Matched);
        QuestDirectorProgressResult kill = runtime.ApplyObjectiveSignal(new("kill", TargetName: "Kobold Dirge"));
        Assert.True(kill.StepCompleted);
        Assert.Contains(kill.Actions, action => action.Type == "give-item" && action.Value == Flesh && action.Amount == 1);

        QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", Escort, ItemId: Flesh));
        Assert.True(delivery.StepCompleted);
        Assert.Contains(delivery.Actions, action => action.Type == "remove-item" && action.Value == Flesh && action.Amount == 1);
        Assert.Equal("receive-helens-thanks", runtime.CurrentStepId);
        QuestDirectorProgressResult thanks = runtime.ApplyObjectiveSignal(new("interact-npc", Helen));
        Assert.True(thanks.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void QuestItemIsGrantedConsumedAndRemovedOnAbandonmentAndDialogueIsSubstantial()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Single(definition.Steps.Single(step => step.Id == "unmask-the-dirge").OnComplete, action => action.Type == "give-item" && action.Value == Flesh && action.Amount == 1);
        Assert.Single(definition.Steps.Single(step => step.Id == "prove-helens-innocence").OnComplete, action => action.Type == "remove-item" && action.Value == Flesh && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == Flesh && action.Amount == 1);

        XDocument xml = XDocument.Load(QuestPath);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(xml.Root!.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        foreach (XElement element in xml.Root.Descendants().Where(element => element.Name.LocalName is "summary" or "story" or "title" or "description" or "goal" or "message"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
        }

        QuestDirectorRuntimeState runtime = NewRuntime();
        Assert.True(runtime.Abandon("test cleanup"));
        Assert.Equal(QuestDirectorRuntimeStatus.Abandoned, runtime.Status);
    }

    private static QuestDirectorRuntimeState NewRuntime() =>
        new(Load(), conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == ClassId);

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
