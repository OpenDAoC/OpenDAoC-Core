using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class ForgedExcellenceQuestTests
{
    private const string QuestId = "albion-defenders-epic-15-forged-excellence";
    private const string Nimue = "99992215";
    private const string Erstal = "868b7a51-f91f-4602-8798-6f886e464f05";
    private const string Dooben = "00700e0c-a57a-47f9-a3ba-5ed3c5226dd9";
    private const string Vagdush = "f5acfa30-1779-4219-9233-b3680926e3f8";
    private const string LudlowForge = "d228eab0-0118-4beb-8760-be5501956bbb";
    private const string Shard = "albion_defenders_epic_15_shard_of_sequence";
    private const string Amulet = "albion_defenders_epic_15_vagdush_seer_amulet";
    private const string Ring = "albion_defenders_epic_15_forged_excellence_usable_2";

    [Fact]
    public void PreservesIdentityEligibilityAndCanonicalRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Forged Excellence", definition.Name);
        Assert.Equal(12, definition.Version);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Nimue, definition.StartNpcId);
        Assert.Empty(definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-active" && condition.Value == "albion-defenders-epic-15-legend-of-the-lake-i");

        Assert.Equal(
            new[] { "ask-about-sequence", "recover-shard", "return-to-erstal", "recover-amulet", "reforge-sequence" },
            definition.Steps.Select(step => step.Id));
        Assert.Equal("Ask Erstal Furlan in Avalon Marsh about the shards of Sequence.", definition.Steps[0].Goal);
        Assert.Equal("Defeat Dooben in Salisbury Plains and recover the Shard of Sequence.", definition.Steps[1].Goal);
        Assert.Equal("Give the Shard of Sequence to Erstal Furlan in Avalon Marsh.", definition.Steps[2].Goal);
        Assert.Equal("Defeat Vagdush in Salisbury Plains and recover his Seer Amulet.", definition.Steps[3].Goal);
        Assert.Equal("Interact with the Forge in Ludlow Village in Black Mountains South.", definition.Steps[4].Goal);
    }

    [Fact]
    public void UsesExactUniqueLiveTargetsAndOneForgeObject()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorObjective dooben = Assert.Single(definition.Steps.Single(step => step.Id == "recover-shard").Objectives);
        Assert.Equal("kill", dooben.Type);
        Assert.Equal(Dooben, dooben.Target);
        Assert.Equal("id", dooben.Match);
        Assert.Equal(1, dooben.Count);

        QuestDirectorObjective vagdush = Assert.Single(definition.Steps.Single(step => step.Id == "recover-amulet").Objectives);
        Assert.Equal("kill", vagdush.Type);
        Assert.Equal(Vagdush, vagdush.Target);
        Assert.Equal("id", vagdush.Match);
        Assert.Equal(1, vagdush.Count);

        QuestDirectorObjective forge = Assert.Single(definition.Steps.Single(step => step.Id == "reforge-sequence").Objectives);
        Assert.Equal("interact-object", forge.Type);
        Assert.Equal(LudlowForge, forge.Target);
        Assert.Equal("id", forge.Match);
    }

    [Fact]
    public void AdvancesThroughCombatDeliveryAndForgeWhilePreservingItems()
    {
        QuestDirectorRuntimeState runtime = new(Load());

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-npc")).Matched);
        Assert.Equal("ask-about-sequence", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", Erstal)).Matched);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", Erstal, Phrase: "wrong question")).Matched);
        Assert.Equal("recover-shard", runtime.ApplyObjectiveSignal(new("whisper-npc", Erstal, Phrase: "shards of Sequence")).CurrentStepId);

        QuestDirectorProgressResult shard = runtime.ApplyObjectiveSignal(new("kill", Dooben));
        Assert.True(shard.StepCompleted);
        Assert.Contains(shard.Actions, action => action.Type == "give-item" && action.Value == Shard && action.Amount == 1);
        Assert.Equal("return-to-erstal", runtime.CurrentStepId);

        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", "wrong-npc", ItemId: Shard)).Matched);
        QuestDirectorProgressResult returnedShard = runtime.ApplyObjectiveSignal(new("deliver-item", Erstal, ItemId: Shard));
        Assert.True(returnedShard.StepCompleted);
        Assert.Contains(returnedShard.Actions, action => action.Type == "give-item" && action.Value == Shard && action.Amount == 1);
        Assert.Equal("recover-amulet", runtime.CurrentStepId);

        QuestDirectorProgressResult amulet = runtime.ApplyObjectiveSignal(new("kill", Vagdush));
        Assert.True(amulet.StepCompleted);
        Assert.Contains(amulet.Actions, action => action.Type == "give-item" && action.Value == Amulet && action.Amount == 1);
        Assert.Equal("reforge-sequence", runtime.CurrentStepId);

        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-object", LudlowForge));
        Assert.True(finish.StepCompleted);
        Assert.False(finish.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Contains(finish.Actions, action => action.Type == "remove-item" && action.Value == Shard && action.Amount == 1);
        Assert.Contains(finish.Actions, action => action.Type == "remove-item" && action.Value == Amulet && action.Amount == 1);
    }

    [Fact]
    public void DefinesArchiveItemsAndRewardOverrides()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorItemDefinition shard = Assert.Single(definition.Items, item => item.Id == Shard);
        Assert.Equal("Shard_of_Sequence", shard.TemplateId);
        Assert.Equal(488, shard.Model);
        Assert.Equal(50, shard.Stats!.Level);
        Assert.Equal(15, shard.Stats.LevelRequirement);

        QuestDirectorItemDefinition amulet = Assert.Single(definition.Items, item => item.Id == Amulet);
        Assert.Equal("Vagdush's_Seer_Amulet", amulet.TemplateId);
        Assert.Equal(488, amulet.Model);
        Assert.Equal(40, amulet.Stats!.Level);
        Assert.Equal(15, amulet.Stats.LevelRequirement);

        QuestDirectorItemDefinition ring = Assert.Single(definition.Items, item => item.Id == Ring);
        Assert.Equal("dbe_97258", ring.TemplateId);
        Assert.Equal(103, ring.Model);
        Assert.Equal(15, ring.Stats!.Level);
        Assert.Equal(100, ring.Stats.Quality);
        Assert.Equal(41, ring.Stats.ObjectType);
        Assert.Equal(35, ring.Stats.ItemType);
        Assert.Equal(1, ring.Stats.Weight);
        Assert.Equal(5, ring.Stats.Bonus);
        Assert.Equal(3, ring.Stats.Bonus1);
        Assert.Equal(2, ring.Stats.Bonus1Type);
        Assert.Equal(4, ring.Stats.Bonus2);
        Assert.Equal(19, ring.Stats.Bonus2Type);
        Assert.Equal(4, ring.Stats.Bonus3);
        Assert.Equal(11, ring.Stats.Bonus3Type);
        Assert.Equal(10, ring.Stats.BonusLevel);
        Assert.Equal(15, ring.Stats.LevelRequirement);
        Assert.Equal(1, ring.Stats.Realm);
        Assert.Equal(18d, ring.Stats.Utility);
        Assert.Equal("2,10,3,5", ring.Stats.AllowedClasses);

        Assert.Equal(91920, definition.Rewards.Experience);
        Assert.Equal(300, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == Ring && reward.Count == 1 && !reward.Choice);
    }

    [Fact]
    public void CleansUpOnlyQuestOwnedItemsAndKeepsPlayerTextNatural()
    {
        QuestDirectorDefinition definition = Load();
        XDocument xml = XDocument.Load(PathForQuest());

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.Equal(3, xml.Descendants("say-to-player").Count());
        Assert.All(xml.Descendants("say-to-player"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was only {element.Value.Length} characters."));

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("interact-object", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Single(xml.Descendants("whisper-npc"));
        Assert.Empty(xml.Descendants("dialog_choice_to_npc"));
        Assert.Equal(2, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Amount == 1));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Amount == 1));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == Shard));
        Assert.DoesNotContain(definition.OnAbandon, action => action.Value == Ring);
    }

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(PathForQuest());

    private static string PathForQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", "albion-defenders-epic-15-forged-excellence.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "subquests", "albion-defenders-epic-15-forged-excellence.quest.xml");
    }
}
