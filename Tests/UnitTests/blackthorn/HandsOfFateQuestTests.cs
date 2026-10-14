using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.UnitTests;

public sealed class HandsOfFateQuestTests
{
    private const string QuestId = "albion-defenders-epic-30-hands-of-fate";
    private const string Alain = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
    private const string Shade = "8ae4dc04-ddf9-454c-acfe-7c4b363f1094";
    private const string HandsOfFateMorgana = "epic-albion-hands-of-fate-morgana";
    private const string Collar = "dbe_483289";
    private const string Scrolls = "albion_defenders_epic_25_scrolls_of_fate";
    private const string Tome = "albion_defenders_epic_25_tome_of_the_dead";

    private static string QuestPath
    {
        get
        {
            DirectoryInfo? root = new(AppContext.BaseDirectory);
            while (root != null && !Directory.Exists(Path.Combine(root.FullName, "GameServer", "blackthorn", "director")))
                root = root.Parent;

            return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
                "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
                "albion-defenders-epic-30-hands-of-fate.quest.xml");
        }
    }

    private static XElement Quest => XDocument.Load(QuestPath).Root!;

    private static QuestDirectorDefinition Load() => QuestDirectorXmlLoader.LoadFile(QuestPath);

    private static string NpcPath(string fileName)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !Directory.Exists(Path.Combine(root.FullName, "GameServer", "blackthorn", "director")))
            root = root.Parent;

        return Path.Combine(root?.FullName ?? throw new DirectoryNotFoundException("Repository root not found."),
            "GameServer", "blackthorn", "director", "npc", "epic", "encounters", fileName);
    }

    [Fact]
    public void PreservesIdentityEligibilityAndVerifiedNpcRoute()
    {
        QuestDirectorDefinition definition = Load();

        Assert.Equal(QuestId, definition.Id);
        Assert.Equal("Epic - Hands of Fate", definition.Name);
        Assert.Equal(11, definition.Version);
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal(Alain, definition.StartNpcId);
        Assert.Equal("albion-defenders-epic-40-the-craft-of-retribution", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-defenders-epic-25-legend-of-the-lake-iii");
        Assert.Equal(Alain, Assert.Single(definition.OfferNpcs).NpcId);
        Assert.DoesNotContain(definition.Eligibility, condition => condition.Type == "has-item");
    }

    [Fact]
    public void UsesExactLiveShadeAndWaitsForTheMorganaEncounter()
    {
        QuestDirectorDefinition definition = Load();

        QuestDirectorStep alain = Assert.Single(definition.Steps, step => step.Id == "alain-deciphers-the-relics");
        Assert.Equal(new[] { Collar, Scrolls, Tome }, alain.Objectives.Select(objective => objective.ItemId));
        Assert.All(alain.Objectives, objective =>
        {
            Assert.Equal("deliver-item", objective.Type);
            Assert.Equal(Alain, objective.Target);
        });

        QuestDirectorStep shade = Assert.Single(definition.Steps, step => step.Id == "face-the-shade");
        QuestDirectorObjective equipCollar = Assert.Single(shade.Objectives, objective => objective.Type == "equip-item");
        Assert.Equal(Collar, equipCollar.ItemId);
        QuestDirectorObjective[] shadeDeliveries = shade.Objectives.Where(objective => objective.Type == "deliver-item").ToArray();
        Assert.Equal(new[] { Scrolls, Tome }, shadeDeliveries.Select(objective => objective.ItemId));
        Assert.All(shadeDeliveries, objective =>
        {
            Assert.Equal("deliver-item", objective.Type);
            Assert.Equal(Shade, objective.Target);
        });

        Assert.Equal(3, definition.Steps.Count);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill");
        Assert.Contains(shade.OnComplete, action => action.Type == "spawn-npc-director" && action.Target == HandsOfFateMorgana);
        Assert.DoesNotContain(shade.OnComplete, action => action.Type == "complete-quest");
        QuestDirectorStep judgment = Assert.Single(definition.Steps, step => step.Id == "morgana-judgment");
        QuestDirectorObjective encounter = Assert.Single(judgment.Objectives, objective => objective.Type == "encounter");
        Assert.Equal(Shade, encounter.Target);
        Assert.Contains(judgment.OnComplete, action => action.Type == "remove-item" && action.Value == Collar);
        XElement shadeBehavior = Assert.Single(Quest.Descendants("step").Single(element => (string?)element.Attribute("id") == "face-the-shade").Descendants("npc"), element => (string?)element.Attribute("npcId") == Shade);
        XElement tomeEvent = Assert.Single(shadeBehavior.Elements("on-receive-item"), element => (string?)element.Attribute("itemId") == Tome);
        Assert.Empty(tomeEvent.Descendants("spawn-npc-director"));
        Assert.DoesNotContain(Quest.Descendants(), element => element.Value.Contains("black lion", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReturnsInheritedRelicsThenConsumesWrittenRelicsAtShadeAndCollarOnCompletion()
    {
        QuestDirectorRuntimeState runtime = new(Load());
        QuestDirectorDefinition definition = runtime.BoundDefinition;

        Assert.Equal(
            new[] { "remove-item", "remove-item", "remove-item", "give-item", "give-item", "give-item", "message" },
            definition.OnAbandon.Select(action => action.Type));
        Assert.Equal(new[] { Collar, Scrolls, Tome }, definition.OnAbandon.Take(3).Select(action => action.Value));
        Assert.Equal(new[] { Collar, Scrolls, Tome }, definition.OnAbandon.Skip(3).Take(3).Select(action => action.Value));

        Assert.Equal("alain-deciphers-the-relics", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", "wrong-npc", ItemId: Collar)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", Alain, ItemId: Collar)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", Alain, ItemId: Scrolls)).Matched);
        QuestDirectorProgressResult alainComplete = runtime.ApplyObjectiveSignal(new("deliver-item", Alain, ItemId: Tome));
        Assert.True(alainComplete.StepCompleted);
        Assert.Equal("face-the-shade", runtime.CurrentStepId);
        Assert.Contains(alainComplete.Actions, action => action.Type == "give-item" && action.Value == Collar);
        Assert.Contains(alainComplete.Actions, action => action.Type == "give-item" && action.Value == Scrolls);
        Assert.Contains(alainComplete.Actions, action => action.Type == "give-item" && action.Value == Tome);

        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", Alain, ItemId: Scrolls)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("equip-item", ItemId: Collar)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", Shade, ItemId: Scrolls)).Matched);
        QuestDirectorProgressResult handoff = runtime.ApplyObjectiveSignal(new("deliver-item", Shade, ItemId: Tome));
        Assert.True(handoff.StepCompleted);
        Assert.False(handoff.QuestCompleted);
        Assert.Equal("morgana-judgment", runtime.CurrentStepId);
        Assert.Equal(QuestDirectorRuntimeStatus.Active, runtime.Status);

        QuestDirectorProgressResult encounter = runtime.ApplyObjectiveSignal(new("encounter", Shade));
        Assert.True(encounter.StepCompleted);
        Assert.False(encounter.QuestCompleted);
        Assert.Contains(encounter.Actions, action => action.Type == "remove-item" && action.Value == Collar);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void UsesSeparateMorganaAndTargetsTheLiveShade()
    {
        NpcDirectorDefinition shadeDefinition = NpcDirectorXmlLoader.LoadFile(NpcPath("epic-albion-hands-of-fate-shade-of-ambrosius-aurelianus.npc.xml"));
        Assert.Equal(Shade, shadeDefinition.Id);
        Assert.Equal("Shade of Ambrosius Aurelianus", shadeDefinition.Name);
        Assert.Equal((ushort)652, shadeDefinition.Model);
        Assert.Equal((byte)54, shadeDefinition.Level);
        Assert.False(shadeDefinition.Passive);
        Assert.Equal((ushort)20, shadeDefinition.Spawn!.RegionId);
        Assert.Equal(27606, shadeDefinition.Spawn.X);
        Assert.Equal(33156, shadeDefinition.Spawn.Y);
        Assert.Equal(15647, shadeDefinition.Spawn.Z);
        Assert.Equal((ushort)3059, shadeDefinition.Spawn.Heading);

        NpcDirectorDefinition morgana = NpcDirectorXmlLoader.LoadFile(NpcPath("epic-albion-hands-of-fate-morgana.npc.xml"));
        Assert.Equal(HandsOfFateMorgana, morgana.Id);
        Assert.Equal("Morgana", morgana.Name);
        Assert.Equal(90, morgana.Level);
        Assert.Null(morgana.Spawn);
        Assert.False(morgana.Passive);
        NpcDirectorEventDefinition spawn = Assert.Single(morgana.Events, entry => entry.Type == NpcDirectorEventType.Spawn);
        Assert.Contains(spawn.Actions, action => action.Type == NpcDirectorActionType.StartAttack && action.Target == $"director:{Shade}");
        Assert.Contains(morgana.Events, entry => entry.Type == NpcDirectorEventType.CombatEnd);
        Assert.Contains(morgana.Events.SelectMany(entry => entry.Actions), action => action.Type == NpcDirectorActionType.Cast && action.Value == "hands-of-fate-morgana-fireball");
        var fireball = Assert.Single(morgana.Spells, spell => spell.Key == "hands-of-fate-morgana-fireball");
        Assert.True(fireball.Spell.Uninterruptible);
    }

    [Fact]
    public void MorganaFireballCannotBeBlockedByShadeMeleeInterrupt()
    {
        NpcDirectorDefinition morgana = NpcDirectorXmlLoader.LoadFile(NpcPath("epic-albion-hands-of-fate-morgana.npc.xml"));
        var fireball = Assert.Single(morgana.Spells, spell => spell.Key == "hands-of-fate-morgana-fireball");

        Assert.True(fireball.Spell.Uninterruptible);
    }

    [Fact]
    public void MorganaCastsAtTheShadeBeforeStartingMelee()
    {
        NpcDirectorDefinition morgana = NpcDirectorXmlLoader.LoadFile(NpcPath("epic-albion-hands-of-fate-morgana.npc.xml"));
        NpcDirectorEventDefinition spawn = Assert.Single(morgana.Events, entry => entry.Type == NpcDirectorEventType.Spawn);
        NpcDirectorActionDefinition cast = Assert.Single(spawn.Actions, action => action.Type == NpcDirectorActionType.Cast);
        NpcDirectorActionDefinition attack = Assert.Single(spawn.Actions, action => action.Type == NpcDirectorActionType.StartAttack);

        Assert.Equal($"director:{Shade}", cast.Target);
        Assert.Equal(0, cast.DelayMs);
        Assert.Equal(3000, attack.DelayMs);
        Assert.True(spawn.Actions.ToList().IndexOf(cast) < spawn.Actions.ToList().IndexOf(attack));

        Assert.Contains(spawn.Actions, action => action.Type == NpcDirectorActionType.StartTimer &&
            action.Target == "fire-over-the-barrows-delay" && action.Number == 8000);
        NpcDirectorCueDefinition cue = Assert.Single(morgana.Cues, entry => entry.Id == "fire-over-the-barrows");
        Assert.Contains(cue.Conditions, condition => condition.Type == NpcDirectorConditionType.TimerElapsed &&
            condition.Name == "fire-over-the-barrows-delay");
    }

    [Fact]
    public void KeepsArchiveRewardMappingAndExplicitLiveBaseOverrides()
    {
        QuestDirectorDefinition definition = Load();
        Dictionary<string, string> rewards = definition.Rewards.Items.ToDictionary(item => item.ClassName, item => item.ItemId);

        Assert.Equal("albion_defenders_epic_30_hands_of_fate_reward_2", rewards["2"]);
        Assert.Equal("albion_defenders_epic_30_hands_of_fate_reward_10", rewards["10"]);
        Assert.Equal("albion_defenders_epic_30_hands_of_fate_reward_3", rewards["3"]);
        Assert.Equal("albion_defenders_epic_30_hands_of_fate_reward_5", rewards["5"]);

        QuestDirectorItemDefinition armsman = Assert.Single(definition.Items, item => item.Id.EndsWith("reward_2", StringComparison.Ordinal));
        Assert.Equal("BT_Bloodforged_Gauntlets332", armsman.TemplateId);
        Assert.Equal(64, armsman.Stats!.DpsAf);
        Assert.Equal(13, armsman.Stats.Bonus1);
        Assert.Equal(1, armsman.Stats.Bonus1Type);
        Assert.Equal(32.70, armsman.Stats.Utility);

        QuestDirectorItemDefinition friar = Assert.Single(definition.Items, item => item.Id.EndsWith("reward_10", StringComparison.Ordinal));
        Assert.Equal("Tribunus_Staff_of_the_Damned", friar.TemplateId);
        Assert.Equal(48, friar.Stats!.Bonus1Type);
        Assert.Equal("10", Assert.Single(definition.Rewards.Items, item => item.ItemId == friar.Id).ClassName);

        QuestDirectorItemDefinition scout = Assert.Single(definition.Items, item => item.Id.EndsWith("reward_3", StringComparison.Ordinal));
        Assert.Equal("Boogieman_Mantle", scout.TemplateId);
        Assert.Equal(168, scout.Stats!.Bonus4Type);
        Assert.Equal(24, scout.Stats.Bonus3);

        QuestDirectorItemDefinition theurgist = Assert.Single(definition.Items, item => item.Id.EndsWith("reward_5", StringComparison.Ordinal));
        Assert.Equal("Tribunus_Staff_of_the_Damned", theurgist.TemplateId);
        Assert.Equal(127, theurgist.Stats!.Bonus2Type);
        Assert.Equal(125, theurgist.Stats.Bonus4Type);
    }

    [Fact]
    public void KeepsPlayerFacingTextSubstantialAndFreeOfTechnicalMarkup()
    {
        XElement quest = Quest;
        foreach (XElement dialogue in quest.Descendants("say-to-player").Concat(quest.Descendants("say")).Concat(quest.Descendants("dialogue")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");

        foreach (XElement playerText in quest.Descendants().Where(element =>
                     element.Name.LocalName is "title" or "summary" or "story" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain("[", playerText.Value);
            Assert.DoesNotContain("]", playerText.Value);
            string lower = playerText.Value.ToLowerInvariant();
            Assert.DoesNotContain("uuid", lower);
            Assert.DoesNotContain("template", lower);
            Assert.DoesNotContain("coordinate", lower);
            Assert.DoesNotContain("region id", lower);
            Assert.DoesNotContain("technical", lower);
        }
    }
}
