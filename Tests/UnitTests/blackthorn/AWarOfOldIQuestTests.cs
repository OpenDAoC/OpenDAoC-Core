using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class AWarOfOldIQuestTests
{
    private const string QuestId = "midgard-rogue-epic-15-a-war-of-old-i";
    private const string HunterTrainer = "77015216-843b-4855-8746-06af6d2a1d66";
    private const string ShadowbladeTrainer = "99582027-5af0-4f1b-bef5-17b92f0aaf72";
    private const string Morlin = "327cdd73-38a3-41f4-a2ba-15216ad235a1";
    private const string Masrim = "epic-midgard-masrim";
    private const string Argyle = "d7187d48-ac6f-448d-adce-1fe644e100ef";

    [Theory]
    [InlineData("25", "speak-with-hauk", HunterTrainer, "Hauk")]
    [InlineData("23", "speak-with-elin", ShadowbladeTrainer, "Elin")]
    public void RoutesEachLiveClassThroughItsOwnTrainer(string classId, string trainerStepId, string trainerNpcId, string trainerName)
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.Contains(trainerName, definition.Steps.Single(step => step.Id == trainerStepId).Goal, StringComparison.Ordinal);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId == HunterTrainer ? ShadowbladeTrainer : HunterTrainer)).Matched);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).StepCompleted);
        Assert.Equal("hear-morlins-history", runtime.CurrentStepId);
    }

    [Fact]
    public void PreservesArchiveIdentityPrerequisiteRouteAndLiveRewards()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - A War of Old I", definition.Name);
        Assert.Equal(HunterTrainer, definition.StartNpcId);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("midgard-rogue-epic-20-a-war-of-old-ii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "25, 23");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "midgard-epic-07-traveler-s-way");
        Assert.Equal(860160, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(new[] { (NpcId: HunterTrainer, ClassName: "25"), (NpcId: ShadowbladeTrainer, ClassName: "23") },
            definition.OfferNpcs.Select(offer => (offer.NpcId, offer.ClassName)));
        Assert.Empty(definition.Items);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_101919" && reward.ClassName == "23");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_110288" && reward.ClassName == "25");
        Assert.DoesNotContain(definition.Rewards.Items, reward => reward.ItemId == "midgard_rogue_epic_15_a_war_of_old_i_reward_25");
    }

    [Fact]
    public void UsesOnlyTheLiveUniqueArgyleTarget()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorStep combat = Assert.Single(definition.Steps, step => step.Id == "destroy-argyles-patrol");

        Assert.Single(combat.Objectives);
        Assert.Contains(combat.Objectives, objective => objective.Type == "kill" && objective.Target == Argyle && objective.Match == "id" && objective.Count == 1);
        Assert.DoesNotContain(combat.Objectives, objective => objective.Match == "name");
    }

    [Fact]
    public void CompletesTheSharedRouteWithoutQuestItems()
    {
        QuestDirectorDefinition definition = Load();
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "25");

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", HunterTrainer)).StepCompleted);
        QuestDirectorProgressResult morlin = runtime.ApplyObjectiveSignal(new("interact-npc", Morlin));
        Assert.True(morlin.StepCompleted);
        Assert.Empty(morlin.Actions);
        Assert.Equal("accept-masrims-hunt", runtime.CurrentStepId);

        QuestDirectorStep masrim = definition.Steps.Single(step => step.Id == "accept-masrims-hunt");
        Assert.Contains(masrim.NpcBehaviors.SelectMany(behavior => behavior.Events), @event => @event.Type == NpcDirectorEventType.Interact);

        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", Masrim, Phrase: "ready to begin")).StepCompleted);
        Assert.Equal("destroy-argyles-patrol", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", Argyle)).ObjectiveCompleted);
        Assert.Equal("report-to-masrim", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Masrim)).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", Morlin)).StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
    }

    [Fact]
    public void HasNoQuestItemAndHasNoTechnicalPlayerText()
    {
        QuestDirectorDefinition definition = Load();
        Assert.Empty(definition.Items);
        Assert.Empty(definition.OnAbandon);
        Assert.Single(definition.Steps.Single(step => step.Id == "hear-morlins-history").NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SayToPlayer);

        string questText = File.ReadAllText(FindQuestPath());
        Assert.DoesNotContain("midgard_rogue_epic_15_morlin_ring", questText, StringComparison.Ordinal);
        XDocument xml = XDocument.Parse(questText);
        Assert.DoesNotContain(xml.Descendants(), element => element.Name.LocalName is "give-item" or "deliver-item" or "remove-item");
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is only {dialogue.Value.Trim().Length} characters."));
        Assert.All(xml.Descendants("whisper-npc"), whisper =>
        {
            string phrase = (string?)whisper.Attribute("phrase") ?? string.Empty;
            string prompt = (string?)whisper.Attribute("prompt") ?? string.Empty;
            Assert.True(prompt.Length >= 400, $"Whisper prompt is only {prompt.Length} characters.");
            Assert.Contains($"[{phrase}]", prompt, StringComparison.Ordinal);
        });

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotMatch("(?i)npcId|mobId|itemId|templateId|region ID|database terminology|XML terminology|whisper-npc|on-whisper|objective event|UUID", text.Value);
        }
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(FindQuestPath());

    private static string FindQuestPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-15-a-war-of-old-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-15-a-war-of-old-i.quest.xml");
    }
}
