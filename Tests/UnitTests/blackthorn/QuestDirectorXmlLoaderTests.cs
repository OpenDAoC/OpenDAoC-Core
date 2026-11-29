using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.QuestDirector;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace Blackthorn.UnitTests;

public sealed class QuestDirectorXmlLoaderTests
{
    private class RecordingInventoryProxy : DispatchProxy
    {
        public DbInventoryItem? RemovedItem { get; private set; }
        public int RemovedCount { get; private set; }
        public DbInventoryItem? CurrentItem { get; set; }
        public DbInventoryItem? FirstMatchingItem { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IGameInventory.RemoveItem))
            {
                RemovedItem = (DbInventoryItem?)args?[0];
                RemovedCount = 1;
                return true;
            }
            if (targetMethod?.Name == nameof(IGameInventory.RemoveCountFromStack))
            {
                RemovedItem = (DbInventoryItem?)args?[0];
                RemovedCount = (int)(args?[1] ?? 0);
                return true;
            }
            if (targetMethod?.Name == nameof(IGameInventory.GetItem)) return CurrentItem;
            if (targetMethod?.Name == nameof(IGameInventory.GetFirstItemByID)) return FirstMatchingItem;
            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    private sealed class CountingValidator : IQuestDirectorReferenceValidator
    {
        public int Calls { get; private set; }
        public bool Reject { get; set; }
        public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
        {
            Calls++;
            if (Reject) throw new InvalidOperationException("deliberate validator rejection");
        }
    }

    private sealed class RejectOneValidator : IQuestDirectorIsolatingReferenceValidator
    {
        public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions) { }
        public void ValidateDefinition(QuestDirectorDefinition definition, IReadOnlyDictionary<string, QuestDirectorDefinition> allDefinitions)
        {
            if (definition.Id == "bad") throw new InvalidOperationException("deliberately invalid quest");
        }
    }

    private const string Valid = """
        <quest id="q" version="2" name="Quest" startNpcId="giver" minLevel="5" maxLevel="10">
          <summary>Summary</summary><story>Story</story>
          <items><item id="hobgoblin_whisker" model="393" name="Hobgoblin's Whisker" /></items>
          <state><variable name="choice" initial="none" /></state>
          <steps><step id="talk"><title>Swear the oath</title><description>Talk.</description><npc-behaviors><npc npcId="giver"><on-interact><actions><say-to-player target="event-player">Ask about the [Oath].</say-to-player></actions></on-interact><on-whisper phrase="Oath"><actions><emote name="Bow" /><say-to-player target="event-player">You remembered.</say-to-player></actions></on-whisper></npc></npc-behaviors><objectives><whisper-npc npcId="giver" phrase="Oath" /></objectives><on-complete><set-state target="choice" value="sworn" /></on-complete></step></steps>
          <rewards experience="100"><item itemId="reward" count="1" /></rewards>
        </quest>
        """;

    [Fact] public void ParsesTypedDefinition()
    {
        QuestDirectorDefinition q = QuestDirectorXmlLoader.Parse(Valid);
        Assert.Equal("Swear the oath", q.Steps[0].Title);
        Assert.Equal("q", q.Id); Assert.Equal(2, q.Version); Assert.Equal("talk", Assert.Single(q.Steps).Id);
        QuestDirectorItemDefinition item = Assert.Single(q.Items); Assert.Equal("hobgoblin_whisker", item.Id); Assert.Equal(393, item.Model); Assert.Equal("Hobgoblin's Whisker", item.Name);
        Assert.Equal("whisper-npc", Assert.Single(q.Steps[0].Objectives).Type); Assert.Equal(100, q.Rewards.Experience);
        QuestDirectorNpcBehavior behavior = Assert.Single(q.Steps[0].NpcBehaviors);
        Assert.Equal("giver", behavior.NpcId); Assert.Empty(behavior.DirectorId); Assert.Equal(2, behavior.Events.Count);
    }

    [Fact]
    public void ParsesMapTargetSeparatelyFromCommandTarget()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<use-command command=\"downlevel color\" mapTarget=\"red wolfhound\" mapMatch=\"name\" />"));

        QuestDirectorObjective objective = Assert.Single(definition.Steps[0].Objectives);
        Assert.Equal("use-command", objective.Type);
        Assert.Equal("downlevel color", objective.Target);
        Assert.Equal("red wolfhound", objective.MapTarget);
        Assert.Equal("name", objective.MapMatch);

        QuestDirectorRuntimeState runtime = new(definition);
        QuestDirectorProgressResult progress = runtime.ApplyObjectiveSignal(new QuestDirectorObjectiveSignal("use-command", "downlevel color"));
        Assert.True(progress.Matched);
        Assert.True(progress.StepCompleted);
    }

    [Fact]
    public void ParsesSitObjectObjectiveAndRequiresItsEquippedItemSignal()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<sit-object target=\"campfire\" itemId=\"gurite_cloak\" />"));

        QuestDirectorObjective objective = Assert.Single(definition.Steps[0].Objectives);
        Assert.Equal("sit-object", objective.Type);
        Assert.Equal("campfire", objective.Target);
        Assert.Equal("gurite_cloak", objective.ItemId);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.False(runtime.ApplyObjectiveSignal(new("sit-object", "campfire")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("sit-object", "campfire", ItemId: "gurite_cloak")).StepCompleted);
    }

    [Fact] public void ParsesAuthorNotesWithoutExposingThemAsStory()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "<summary>Summary</summary>",
            "<summary>Summary</summary><notes>Allakhazam source; missing game-live anchor.</notes>"));

        Assert.Equal("Allakhazam source; missing game-live anchor.", definition.Notes);
        Assert.Equal("Story", definition.Story);
    }

    [Fact] public void ParsesLegacyRepairItems()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "<summary>Summary</summary>",
            "<summary>Summary</summary><legacy-repair-items><item itemId=\"quest_crown\" count=\"2\" /></legacy-repair-items>"));

        QuestDirectorRepairItem repair = Assert.Single(definition.LegacyRepairItems);
        Assert.Equal("quest_crown", repair.ItemId);
        Assert.Equal(2, repair.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void MatchedDeliveryConsumesExactlyOneHandedItem(int stackCount)
    {
        IGameInventory inventory = DispatchProxy.Create<IGameInventory, RecordingInventoryProxy>();
        RecordingInventoryProxy recorder = (RecordingInventoryProxy)(object)inventory;
        DbInventoryItem item = new() { Count = stackCount };
        recorder.CurrentItem = item;

        bool consumed = QuestDirectorNpcBehaviorService.ConsumeDeliveredItem(inventory, item, stackCount);

        Assert.True(consumed);
        Assert.Same(item, recorder.RemovedItem);
        Assert.Equal(1, recorder.RemovedCount);
    }

    [Fact]
    public void DeliveryDoesNotConsumeTwiceWhenLegacyActionAlreadyReducedStack()
    {
        IGameInventory inventory = DispatchProxy.Create<IGameInventory, RecordingInventoryProxy>();
        RecordingInventoryProxy recorder = (RecordingInventoryProxy)(object)inventory;
        DbInventoryItem item = new() { Count = 2 };

        bool consumed = QuestDirectorNpcBehaviorService.ConsumeDeliveredItem(inventory, item, 3);

        Assert.True(consumed);
        Assert.Null(recorder.RemovedItem);
    }

    [Fact]
    public void DeliveryCompletionRemovalUsesTheHandedStackBeforeAnotherMatchingStack()
    {
        IGameInventory inventory = DispatchProxy.Create<IGameInventory, RecordingInventoryProxy>();
        RecordingInventoryProxy recorder = (RecordingInventoryProxy)(object)inventory;
        DbInventoryItem handedItem = new() { Id_nb = "quest_skin", Count = 1, SlotPosition = (int)eInventorySlot.FirstBackpack };
        DbInventoryItem otherMatchingItem = new() { Id_nb = "quest_skin", Count = 1, SlotPosition = (int)eInventorySlot.FirstBackpack + 1 };
        recorder.CurrentItem = handedItem;
        recorder.FirstMatchingItem = otherMatchingItem;

        int remaining = QuestDirectorActionExecutor.RemoveFromInventory(inventory, "quest_skin", 1, handedItem);

        Assert.Equal(0, remaining);
        Assert.Same(handedItem, recorder.RemovedItem);
        Assert.NotSame(otherMatchingItem, recorder.RemovedItem);
    }

    [Fact]
    public void ParsesAuthoredItemBaseTemplate()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "model=\"393\"",
            "model=\"393\" templateId=\"usable_reward_template\""));

        Assert.Equal("usable_reward_template", Assert.Single(definition.Items).TemplateId);
    }

    [Fact]
    public void TemplateBackedItemKeepsBaseAppearanceWhenModelIsOmitted()
    {
        QuestDirectorItemDefinition definition = new("epic_reward", "Epic Reward", 0, "classic_reward");
        DbItemTemplate template = new() { Model = 597 };

        Assert.Equal(597, QuestDirectorDatabaseItemSynchronizer.ResolveModel(definition, template));
    }

    [Fact]
    public void AuthoredItemModelOverridesBaseAppearanceWhenProvided()
    {
        QuestDirectorItemDefinition definition = new("epic_reward", "Epic Reward", 103, "classic_reward");
        DbItemTemplate template = new() { Model = 597 };

        Assert.Equal(103, QuestDirectorDatabaseItemSynchronizer.ResolveModel(definition, template));
    }

    [Fact]
    public void TemplateBackedItemDoesNotInheritBaseRealm()
    {
        QuestDirectorItemDefinition definition = new("lore_hib_lost_tribe_mantle", "Mantle of the Lost Tribe", 96, "BT_Furbane_Cloak916");

        Assert.Equal(0, QuestDirectorDatabaseItemSynchronizer.ResolveRealm(definition));
    }

    [Fact]
    public void TemplateBackedItemKeepsAuthoredRealm()
    {
        string xml = Valid.Replace(
            "<item id=\"hobgoblin_whisker\" model=\"393\" name=\"Hobgoblin's Whisker\" />",
            "<item id=\"hobgoblin_whisker\" model=\"96\" name=\"Hib Mantle\" templateId=\"BT_Furbane_Cloak916\"><stats realm=\"3\" /></item>");
        QuestDirectorItemDefinition definition = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Items);

        Assert.Equal(3, QuestDirectorDatabaseItemSynchronizer.ResolveRealm(definition));
    }

    [Fact]
    public void ParsesAndAppliesAuthoredClassicItemStats()
    {
        string xml = Valid.Replace(
            "<item id=\"hobgoblin_whisker\" model=\"393\" name=\"Hobgoblin's Whisker\" />",
            "<item id=\"hobgoblin_whisker\" model=\"29\" name=\"Classic Staff\"><stats level=\"43\" quality=\"100\" dpsAf=\"141\" speedAbs=\"40\" hand=\"1\" damageType=\"1\" objectType=\"8\" itemType=\"12\" weight=\"45\" bonus=\"30\" bonus1=\"100\" bonus1Type=\"10\" spellId=\"32116\" charges=\"10\" maxCharges=\"10\" canUseEvery=\"90\" procSpellId=\"0\" bonusLevel=\"25\" levelRequirement=\"40\" realm=\"2\" utility=\"42.5\" allowedClasses=\"7\" /></item>");
        QuestDirectorItemStats stats = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Items).Stats!;
        Assert.Equal(141, stats.DpsAf);
        Assert.Equal(32116, stats.SpellId);

        DbItemTemplate item = new() { ProcSpellID = 999 };
        QuestDirectorDatabaseItemSynchronizer.ApplyStats(item, stats);
        Assert.Equal(141, item.DPS_AF);
        Assert.Equal(32116, item.SpellID);
        Assert.Equal(10, item.MaxCharges);
        Assert.Equal(90, item.CanUseEvery);
        Assert.Equal(0, item.ProcSpellID);
        Assert.Equal(2, stats.Realm);
        Assert.Equal(2, item.Realm);
        Assert.Equal(42.5, stats.Utility);
        Assert.Equal(42.5, item.Utility);
        Assert.Equal("7", item.AllowedClasses);
    }

    [Fact]
    public void ParsesQuestScopedNpcDeathEvent()
    {
        string xml = Valid.Replace(
            "</on-whisper></npc>",
            "</on-whisper><on-death><actions><spawn-npc-director definitionId=\"shade\" target=\"event-player\" radius=\"0\" /></actions></on-death></npc>");

        QuestDirectorNpcBehavior behavior = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].NpcBehaviors);
        NpcDirectorEventDefinition death = Assert.Single(behavior.Events, @event => @event.Type == NpcDirectorEventType.Death);
        NpcDirectorActionDefinition spawn = Assert.Single(death.Actions);
        Assert.Equal(NpcDirectorActionType.SpawnNpcDirector, spawn.Type);
        Assert.Equal("shade", spawn.Value);
        Assert.Equal("event-player", spawn.Target);
    }

    [Theory]
    [InlineData("draft", DirectorVisibility.Draft)]
    [InlineData("archived", DirectorVisibility.Archived)]
    [InlineData("live", DirectorVisibility.Live)]
    public void ParsesVisibility(string value, DirectorVisibility expected)
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace("<quest ", $"<quest visibility=\"{value}\" "));
        Assert.Equal(expected, definition.Visibility);
    }

    [Fact]
    public void VisibilityDefaultsToLiveAndRejectsUnknownValues()
    {
        Assert.Equal(DirectorVisibility.Live, QuestDirectorXmlLoader.Parse(Valid).Visibility);
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<quest ", "<quest visibility=\"hidden\" ")));
    }

    [Fact]
    public void BuildsNativeQuestOfferWithDirectorStoryGoalAndRewards()
    {
        const string xml = """
            <quest id="native-offer" version="3" name="Dwarf Raid" startNpcId="marshal_edric" minLevel="7" maxLevel="10">
              <summary>Advance the defenders.</summary>
              <story>Trace the lake, the lost hands, and the weapon.</story>
              <steps><step id="whisper"><title>Follow the trail</title><description>The marshal holds the first clue in the defenders' search.</description><goal>Whisper to the marshal about the trail.</goal><objectives><whisper-npc npcId="marshal_edric" phrase="trail" /></objectives><on-complete><dialogue>The marshal answers.</dialogue></on-complete></step></steps>
              <rewards experience="125" money="42" />
            </quest>
            """;

        RewardQuestTemplate offer = QuestDirectorOfferService.BuildNativeOffer(null, QuestDirectorXmlLoader.Parse(xml));

        Assert.Equal("Dwarf Raid", offer.Name);
        Assert.Equal("Trace the lake, the lost hands, and the weapon.", offer.Story);
        Assert.DoesNotContain("Quest journey:", offer.Story);
        Assert.Equal("Whisper to the marshal about the trail.", Assert.Single(offer.Goals).Description);
        Assert.Equal(125, offer.RewardXP);
        Assert.Equal(42, offer.RewardMoney);
        Assert.Equal("QuestDirectorOffer", offer.DBDataQuest.Creator);
    }

    [Fact]
    public void StepGoalLeavesRoomForTheNativeGoalPrefix()
    {
        string goal = new('x', 95);
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse($"""
            <quest id="long-goal" name="Long Goal" startNpcId="giver">
              <steps><step id="step"><description>A story.</description><goal>{goal}</goal><objectives><kill target="mob" /></objectives></step></steps>
            </quest>
            """));
    }

    [Fact]
    public void EpicQuestsRemainAvailableForOverleveledPlayers()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string epicDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic");
        string[] questFiles = Directory.GetFiles(epicDirectory, "*.quest.xml", SearchOption.AllDirectories);

        Assert.NotEmpty(questFiles);
        Assert.All(questFiles, path => Assert.Equal(50, QuestDirectorXmlLoader.LoadFile(path).MaxLevel));
    }

    [Fact]
    public void DwarfRaidNativeTemplateCarriesTheCompleteAuthoredQuest()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-07-dwarf-raid.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-07-dwarf-raid.quest.xml"));
        RewardQuestTemplate offer = QuestDirectorOfferService.BuildNativeOffer(null, definition);

        Assert.IsType<QuestDirectorRewardQuestTemplate>(offer);
        Assert.DoesNotContain("Blackthorn adaptation", offer.Story, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lieutenant Jursen", offer.Story);
        Assert.Contains("Black Mtns. South", offer.Story, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "kill" && objective.Target == "dwarf raider" && objective.Match == "name" && objective.Count == 2);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "deliver-item" && objective.Target == "6698c218-a664-4151-8975-8c9537d344ed");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_730883" && reward.ClassName == "10");
        Assert.Equal(definition.Steps.Count, offer.Goals.Count);
        Assert.DoesNotContain("Quest journey:", offer.Story);
    }

    [Fact]
    public void NativeOfferPacketFieldsAreSafeForLongDirectorText()
    {
        string longText = new('x', 298);
        string safeGoal = DOL.GS.PacketHandler.PacketLib1124.TruncateToByteLimit(longText + "\r", byte.MaxValue);
        string authoredGoal = new('g', 94);

        Assert.Equal(255, DOL.Network.BaseServer.DefaultEncoding.GetByteCount(safeGoal));
        Assert.Equal(authoredGoal, QuestDirectorOfferService.BuildNativeOffer(null, QuestDirectorXmlLoader.Parse($"""
            <quest id="long-offer" name="Long Offer" startNpcId="giver" minLevel="1" maxLevel="50">
              <story>Only the narrative belongs in the offer window.</story>
              <steps><step id="long"><title>Long objective</title><description>{longText}</description><goal>{authoredGoal}</goal><objectives><kill target="missing-mob" count="1" /></objectives></step></steps>
            </quest>
            """)).Goals[0].Description);
    }

    [Fact]
    public void FortuneOfFewPreservesTheMattocksFoodShipmentAndClassRewards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-11-fortune-of-few.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-11-fortune-of-few.quest.xml"));

        Assert.Equal("72e7471e-7230-4822-a39d-b03310062461", definition.StartNpcId);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(16, definition.MaxLevel);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "72e7471e-7230-4822-a39d-b03310062461" && npc.ClassName == "2");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "1b1b6822-448f-4ee2-ba48-af83b46ba5fd" && npc.ClassName == "10");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "accb6cb9-44a2-480d-a01a-fdcbda3a2706" && npc.ClassName == "3");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "f0c93477-a419-43da-8df3-ff391db29f72" && npc.ClassName == "5");
        Assert.DoesNotContain(definition.Items, item => item.Id == "bronze_war_mattock");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "collect-item" && objective.ItemId == "bronze_war_mattock" && objective.Count == 5);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "deecddf1-2306-4194-a3e8-bab803d450fa" && objective.ItemId == "bronze_war_mattock" && objective.Count == 5);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "ccc5bd7f-b596-4a15-92b3-c7b5f720911a");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_11_ring_of_clarity" && reward.ClassName == "10");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_11_belt_of_battle" && reward.ClassName == "2");
        Assert.Equal("BT_Spectral_Bracer709", definition.Items.Single(item => item.Id == "albion_defenders_epic_11_bracer_of_deftness").TemplateId);
        Assert.DoesNotContain("Goblin Storm Shaman", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Marshal Edric", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EpicQuestDirectionsUseTheDatabaseBackedLocations()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string prologue = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue");
        static string ReadQuest(string root, params string[] parts) => File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));

        string arc = ReadQuest(prologue, "albion", "albion-academy-epic-40-arc-of-ages.quest.xml");
        Assert.Contains("Lady Nimue in Camelot Hills", arc);
        Assert.DoesNotContain("Lady Nimue in Snowdonia", arc);

        string reason = ReadQuest(prologue, "albion", "albion-church-epic-25-point-of-reason.quest.xml");
        Assert.Contains("Cornwall Station", reason);
        Assert.Contains("Giant Skeleton Hill", reason);
        Assert.DoesNotContain("Caer Ulfwych", XDocument.Parse(reason).Root!.Element("story")!.Value);

        string fortune = ReadQuest(prologue, "albion", "albion-defenders-epic-11-fortune-of-few.quest.xml");
        Assert.Contains("Cotswold Village", fortune);
        Assert.DoesNotContain("Camelot Hills side of the bridge", fortune);
        Assert.DoesNotContain("Salisbury Plains side of the bridge", fortune);

        string legend = ReadQuest(prologue, "albion", "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml");
        Assert.Contains("Archibald Oakheart in Campacorentin Forest", legend);
        Assert.Contains("Erstal Furlan west of Adibard's Retreat in Avalon Marsh", legend);

        string subquests = Path.Combine(prologue, "albion", "subquests");
        string wizard = ReadQuest(subquests, "albion-defenders-epic-15-wizard-lost.quest.xml");
        Assert.Contains("Green Witch at night in Campacorentin Forest", wizard);
        Assert.DoesNotContain("Green Witch at night in Salisbury Plains", wizard);

        string forged = ReadQuest(subquests, "albion-defenders-epic-15-forged-excellence.quest.xml");
        Assert.Contains("Give the Shard of Sequence to Erstal Furlan in Avalon Marsh", forged);
        Assert.Contains("Dooben in Salisbury Plains", forged);
        Assert.Contains("southeast of the bandit camp near the river", forged);

        string lisreen = ReadQuest(subquests, "albion-defenders-epic-15-lisreens-plight.quest.xml");
        Assert.Contains("Northwest Tower", lisreen);

        string townsfolk = ReadQuest(prologue, "hibernia", "hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr.quest.xml");
        Assert.Contains("Clodagh in the Bog of Cullen", townsfolk);
        Assert.DoesNotContain("Clodagh in Lough Gur", townsfolk);
    }

    [Fact]
    public void PassageToEternityThreeUsesTheRemainingProductionMasterEadberthRow()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-48-passage-to-eternity-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-48-passage-to-eternity-iii.quest.xml"));
        QuestDirectorStep eadberth = definition.Steps.Single(step => step.Id == "12-eadberth");
        string remaining = "1fed240f-6d39-446e-923a-d2376f266e67";

        Assert.Equal(1, eadberth.RequiredObjectives);
        Assert.Single(eadberth.Objectives, objective => objective.Type == "interact-npc" && objective.Target == remaining);
        Assert.Single(eadberth.NpcBehaviors, behavior => behavior.NpcId == remaining);
    }

    [Theory]
    [InlineData("04-arc", "The Arc of Ages")]
    [InlineData("05-survive", "Five Counts Beneath the Arc")]
    [InlineData("06-vismer", "The Tome of Summoning")]
    public void ArcOfAgesRetainsPersistedLegacyStepIds(string legacyStepId, string expectedTitle)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-40-arc-of-ages.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-40-arc-of-ages.quest.xml"));
        Assert.Contains(definition.Steps, step => step.Id == "04-lethantis");
        Assert.Contains(definition.Steps, step => step.Id == "05-forest-sauvage");
        QuestDirectorItemDefinition staff = Assert.Single(definition.Items, item => item.Id == "albion_academy_epic_40_staff_of_enlightenment");
        Assert.Equal("Tribunus_Staff_of_the_Damned", staff.TemplateId);
        Assert.Equal(8, staff.Stats?.ObjectType);
        Assert.Equal(12, staff.Stats?.ItemType);
        Assert.True(string.IsNullOrWhiteSpace(staff.Stats?.AllowedClasses));
        Assert.All(new[] { "Lethantis North Platform", "Ancient Teleport Platform", "Arc of Ages" }, area =>
            Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "enter-area" && objective.AreaId == $"description:{area}"));

        QuestDirectorRuntimeSnapshot snapshot = new(
            definition.Id,
            4,
            legacyStepId,
            QuestDirectorRuntimeStatus.Active,
            new Dictionary<string, string>(),
            new Dictionary<string, int>());
        QuestDirectorRuntimeState runtime = new(definition, snapshot);

        Assert.Equal(legacyStepId, runtime.CurrentStepId);
        Assert.Equal(expectedTitle, runtime.CurrentStep.Title);
    }

    [Fact]
    public void LegendOfTheLakeOnePreservesItsFourBranchChooseTwoStructure()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string albion = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion");
        QuestDirectorDefinition parent = QuestDirectorXmlLoader.LoadFile(Path.Combine(albion, "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml"));
        QuestDirectorStep branches = parent.Steps.Single(step => step.Id == "complete-two-tales");

        Assert.Equal(2, branches.RequiredObjectives);
        Assert.Equal(4, branches.Objectives.Count);
        Assert.All(branches.Objectives, objective => Assert.Equal("quest-completed", objective.Type));
        Assert.True(parent.Rewards.Experience >= 2780400);
        Assert.Contains(parent.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_15_soft_leather_travelers_leggings" && reward.ClassName == "10");
        Assert.Contains(parent.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_15_sleeves_of_the_stoic" && reward.ClassName == "2");
        Assert.Contains(parent.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_15_necklace_elemental_influence" && reward.ClassName == "5");
        Assert.Contains(parent.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_15_gauntlets_of_archery" && reward.ClassName == "3");
        Assert.Equal(4, parent.Rewards.Items.Count);
        Assert.All(parent.Rewards.Items, reward => Assert.True(reward.Choice));

        string subquests = Path.Combine(albion, "subquests");
        QuestDirectorDefinition wizard = QuestDirectorXmlLoader.LoadFile(Path.Combine(subquests, "albion-defenders-epic-15-wizard-lost.quest.xml"));
        QuestDirectorDefinition barbaric = QuestDirectorXmlLoader.LoadFile(Path.Combine(subquests, "albion-defenders-epic-15-barbaric-tales.quest.xml"));
        QuestDirectorDefinition lisreen = QuestDirectorXmlLoader.LoadFile(Path.Combine(subquests, "albion-defenders-epic-15-lisreens-plight.quest.xml"));
        QuestDirectorDefinition forged = QuestDirectorXmlLoader.LoadFile(Path.Combine(subquests, "albion-defenders-epic-15-forged-excellence.quest.xml"));

        Assert.Contains(wizard.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "Green Witch" && objective.Match == "name");
        Assert.Contains(barbaric.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "32b59208-a0c6-4be6-b1a3-ca9e6fc17461");
        Assert.Contains(barbaric.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "f78934ae-5fee-4a58-9679-143440c516be");
        Assert.Contains(lisreen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "druid seer" && objective.Match == "name");
        Assert.Contains(lisreen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "use-command" && objective.Target == "search");
        Assert.Contains(forged.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "00700e0c-a57a-47f9-a3ba-5ed3c5226dd9");
        Assert.Contains(forged.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "f5acfa30-1779-4219-9233-b3680926e3f8");
        Assert.Contains(forged.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-object" && objective.Target == "d228eab0-0118-4beb-8760-be5501956bbb");
        Assert.Contains(forged.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_15_forged_excellence_usable_2");

        string allPlayerText = string.Join(" ", new[] { parent, wizard, barbaric, lisreen, forged }.Select(definition => $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}"));
        Assert.DoesNotContain("Granddaddy Longlegs", allPlayerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("silver thread", allPlayerText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("2", "answer-your-trainer", "72e7471e-7230-4822-a39d-b03310062461", "Captain Alphin")]
    [InlineData("10", "answer-your-trainer-friar", "1b1b6822-448f-4ee2-ba48-af83b46ba5fd", "Brother Ethelbald")]
    [InlineData("3", "answer-your-trainer-scout", "accb6cb9-44a2-480d-a01a-fdcbda3a2706", "Lieutenant Kaherdin")]
    [InlineData("5", "answer-your-trainer-theurgist", "f0c93477-a419-43da-8df3-ff391db29f72", "Mistress Welss")]
    public void LegendOfTheLakeOneRoutesEachClassToItsOwnTrainer(string classId, string stepId, string trainerNpcId, string trainerName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-15-legend-of-the-lake-i.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        QuestDirectorStep trainerStep = definition.Steps.Single(step => step.Id == stepId);

        Assert.Contains(trainerName, trainerStep.Goal, StringComparison.Ordinal);
        Assert.Equal(trainerNpcId, Assert.Single(trainerStep.Objectives).Target);
        Assert.Equal(trainerNpcId, Assert.Single(trainerStep.NpcBehaviors).NpcId);
        Assert.Empty(trainerStep.Transitions);

        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);
        Assert.Equal(stepId, runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", trainerNpcId, Phrase: "ready to assist")).StepCompleted);
        Assert.Equal("find-lady-nimue", runtime.CurrentStepId);
    }

    [Fact]
    public void GrenlockClanPreservesAnridSivUlgaAndTheFirstCrestPiece()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string midgard = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition parent = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "midgard-mystic-epic-15-grenlock-clan.quest.xml"));
        QuestDirectorDefinition siv = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "subquests", "midgard-mystic-epic-15-sivs-spirit.quest.xml"));

        Assert.Equal("e647a16f-00f3-4975-a0a9-7ec16848d02d", parent.StartNpcId);
        Assert.Contains(parent.OfferNpcs, npc => npc.NpcId == "e647a16f-00f3-4975-a0a9-7ec16848d02d" && npc.ClassName == "29");
        Assert.Contains(parent.OfferNpcs, npc => npc.NpcId == "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87" && npc.ClassName == "27");
        Assert.Contains(parent.OfferNpcs, npc => npc.NpcId == "cc9007f7-3686-4899-ba6d-2bb45e0ea759" && npc.ClassName == "30");
        Assert.Equal("midgard-mystic-epic-40-the-three-sisters", parent.NextQuestId);
        Assert.Equal(["speak-with-signa", "speak-with-dyre", "speak-with-skal", "hear-anrids-tale", "complete-sivs-spirit", "wait-for-coplins-level", "hear-coplins-tale", "complete-coplins-spirit", "wait-for-fallen-warrior-level", "give-fallen-warrior", "complete-fallen-warrior", "wait-for-forgotten-journey-level", "complete-forgotten-journey"], parent.Steps.Select(step => step.Id));
        QuestDirectorStep anridsTale = parent.Steps.Single(step => step.Id == "hear-anrids-tale");
        Assert.Equal(["a tale", "history", "Urfenlong", "the ice", "kept a piece", "unknown territory", "nestled safely", "Siv was the first", "end of his days", "spirit still walks"], anridsTale.Objectives.Select(objective => objective.Phrase));
        Assert.Contains(anridsTale.OnComplete, action => action.Type == "start-quest" && action.Target == "midgard-mystic-epic-15-sivs-spirit");
        Assert.Contains(anridsTale.OnComplete, action => action.Type == "message" && action.Text == "You have been given the Siv's Spirit quest.");
        QuestDirectorStep coplinsLevelGate = parent.Steps.Single(step => step.Id == "wait-for-coplins-level");
        Assert.Equal(["reach-level"], coplinsLevelGate.Objectives.Select(objective => objective.Type));
        Assert.Contains(coplinsLevelGate.NpcBehaviors.SelectMany(behavior => behavior.Events), @event =>
            @event.Type == NpcDirectorEventType.Interact &&
            @event.Actions.Any(action => action.Text == "Return to me when you have reached 20th level."));
        QuestDirectorStep coplinsTale = parent.Steps.Single(step => step.Id == "hear-coplins-tale");
        Assert.Equal(["whisper-npc", "whisper-npc", "whisper-npc"], coplinsTale.Objectives.Select(objective => objective.Type));
        Assert.Equal(["ready to continue", "safe", "Myrkwood"], coplinsTale.Objectives.Where(objective => objective.Type == "whisper-npc").Select(objective => objective.Phrase));
        Assert.Contains(coplinsTale.OnComplete, action => action.Type == "start-quest" && action.Target == "midgard-mystic-epic-20-coplin-s-spirit");
        Assert.Contains(coplinsTale.OnComplete, action => action.Type == "message" && action.Text == "You have been given the Coplin's Spirit quest.");
        QuestDirectorStep fallenLevelGate = parent.Steps.Single(step => step.Id == "wait-for-fallen-warrior-level");
        Assert.Equal(["reach-level"], fallenLevelGate.Objectives.Select(objective => objective.Type));
        QuestDirectorStep fallenHandoff = parent.Steps.Single(step => step.Id == "give-fallen-warrior");
        Assert.Contains(fallenHandoff.NpcBehaviors.SelectMany(behavior => behavior.Events), @event =>
            @event.Type == NpcDirectorEventType.Interact &&
            @event.Actions.Count == 1 &&
            @event.Actions[0].Type == NpcDirectorActionType.SayToPlayer);
        Assert.Contains(fallenHandoff.Objectives, objective => objective.Type == "interact-npc" && objective.Target == "ff2858f4-53c0-4134-9cbf-89265f1cd764");
        Assert.Contains(fallenHandoff.OnComplete, action => action.Type == "start-quest" && action.Target == "midgard-mystic-epic-25-fallen-warrior");
        Assert.Contains(fallenHandoff.OnComplete, action => action.Type == "message" && action.Text == "You have been given the Fallen Warrior quest.");
        Assert.Contains(parent.Steps.Single(step => step.Id == "complete-coplins-spirit").Objectives, objective => objective.Type == "quest-completed" && objective.Target == "midgard-mystic-epic-20-coplin-s-spirit");
        Assert.Contains(parent.Steps.Single(step => step.Id == "complete-fallen-warrior").Objectives, objective => objective.Type == "quest-completed" && objective.Target == "midgard-mystic-epic-25-fallen-warrior");
        QuestDirectorStep forgottenJourneyLevelGate = parent.Steps.Single(step => step.Id == "wait-for-forgotten-journey-level");
        Assert.Equal(["reach-level"], forgottenJourneyLevelGate.Objectives.Select(objective => objective.Type));
        Assert.Contains(forgottenJourneyLevelGate.NpcBehaviors.SelectMany(behavior => behavior.Events), @event =>
            @event.Type == NpcDirectorEventType.Interact &&
            @event.Actions.Count == 1 &&
            @event.Actions[0].Type == NpcDirectorActionType.SayToPlayer &&
            @event.Actions[0].Text.Contains("reached 30th level", StringComparison.Ordinal));
        Assert.Contains(parent.Steps.Single(step => step.Id == "complete-forgotten-journey").Objectives, objective => objective.Type == "quest-completed" && objective.Target == "midgard-mystic-epic-30-forgotten-journey");
        Assert.Contains(parent.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "quest-completed" && objective.Target == "midgard-mystic-epic-15-sivs-spirit");
        Assert.Equal(15728640, parent.Rewards.Experience);
        Assert.Equal(0, parent.Rewards.Money);
        Assert.Contains(parent.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_15_grenlock_clan_reward_29" && reward.ClassName == "29");
        Assert.Equal("dbe_686887", parent.Items.Single(item => item.Id == "midgard_mystic_epic_15_grenlock_clan_reward_29").TemplateId);
        Assert.Equal("dbe_389591", parent.Items.Single(item => item.Id == "midgard_mystic_epic_15_grenlock_clan_reward_27").TemplateId);
        Assert.Equal("dbe_144471", parent.Items.Single(item => item.Id == "midgard_mystic_epic_15_grenlock_clan_reward_30").TemplateId);

        Assert.Equal("ff2858f4-53c0-4134-9cbf-89265f1cd764", siv.StartNpcId);
        QuestDirectorCondition sivGate = Assert.Single(siv.Eligibility, condition => condition.Type == "quest-step");
        Assert.Equal("midgard-mystic-epic-15-grenlock-clan", sivGate.Value);
        Assert.Equal("complete-sivs-spirit", sivGate.Name);
        Assert.Contains(siv.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "15aa66d2-93ea-4cd2-a409-cfc2b56094ec" && objective.Phrase == "Ulga");
        Assert.Contains(siv.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "fe187832-1ad3-45ff-b92f-8bcb71897038" && objective.Phrase == "crest");
        Assert.Contains(siv.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "fe187832-1ad3-45ff-b92f-8bcb71897038");
        Assert.Contains(siv.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "ff2858f4-53c0-4134-9cbf-89265f1cd764" && objective.ItemId == "midgard_mystic_epic_15_grenlock_crest_piece");
        Assert.Contains(siv.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_15_sivs_spirit_reward_29" && reward.ClassName == "29");
        Assert.Contains(siv.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_15_sivs_spirit_reward_27" && reward.ClassName == "27");
        Assert.Contains(siv.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_15_sivs_spirit_reward_30" && reward.ClassName == "30");
        Assert.Equal(249, siv.Items.Single(item => item.Id == "midgard_mystic_epic_15_sivs_spirit_reward_29").Model);
        Assert.Equal(248, siv.Items.Single(item => item.Id == "midgard_mystic_epic_15_sivs_spirit_reward_27").Model);
        Assert.Equal(249, siv.Items.Single(item => item.Id == "midgard_mystic_epic_15_sivs_spirit_reward_30").Model);
        QuestDirectorDefinition coplin = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "midgard-mystic-epic-20-coplin-s-spirit.quest.xml"));
        QuestDirectorCondition coplinGate = Assert.Single(coplin.Eligibility, condition => condition.Type == "quest-step");
        Assert.Equal("midgard-mystic-epic-15-grenlock-clan", coplinGate.Value);
        Assert.Equal("complete-coplins-spirit", coplinGate.Name);
        Assert.DoesNotContain("Fressen", $"{parent.Story} {parent.Summary} {string.Join(" ", parent.Steps.Select(step => step.Description))}", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Consecrated Ward", $"{parent.Story} {parent.Summary}", StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("29", "speak-with-signa", "e647a16f-00f3-4975-a0a9-7ec16848d02d")]
    [InlineData("27", "speak-with-dyre", "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87")]
    [InlineData("30", "speak-with-skal", "cc9007f7-3686-4899-ba6d-2bb45e0ea759")]
    public void GrenlockClanSelectsOnlyTheMatchingLiveTrainerBranch(string classId, string stepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(stepId, runtime.CurrentStepId);
        foreach (string trainer in new[]
        {
            "e647a16f-00f3-4975-a0a9-7ec16848d02d",
            "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87",
            "cc9007f7-3686-4899-ba6d-2bb45e0ea759"
        })
            if (!trainer.Equals(trainerNpcId, StringComparison.OrdinalIgnoreCase))
                Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", trainer, Phrase: "Anrid")).Matched);

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", trainerNpcId, Phrase: "Anrid")).StepCompleted);
        Assert.Equal("hear-anrids-tale", runtime.CurrentStepId);
    }

    [Fact]
    public void GrenlockClanWaitsAtAnridUntilLevel20BeforeTheCoplinTale()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml"));
        int playerLevel = 19;
        QuestDirectorRuntimeState runtime = new(definition, "wait-for-coplins-level", condition =>
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "20" && playerLevel >= 20);

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("wait-for-coplins-level", runtime.CurrentStepId);

        playerLevel = 20;
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("hear-coplins-tale", runtime.CurrentStepId);
    }

    [Fact]
    public void GrenlockClanWaitsAtAnridUntilLevel25BeforeFallenWarrior()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml"));
        int playerLevel = 24;
        QuestDirectorRuntimeState runtime = new(definition, "wait-for-fallen-warrior-level", condition =>
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "25" && playerLevel >= 25);

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("wait-for-fallen-warrior-level", runtime.CurrentStepId);

        playerLevel = 25;
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("give-fallen-warrior", runtime.CurrentStepId);

        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("complete-fallen-warrior", runtime.CurrentStepId);
    }

    [Fact]
    public void GrenlockClanWaitsAtAnridUntilLevel30BeforeForgottenJourney()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-15-grenlock-clan.quest.xml"));
        int playerLevel = 29;
        QuestDirectorRuntimeState runtime = new(definition, "wait-for-forgotten-journey-level", condition =>
            condition.Type.Equals("level", StringComparison.OrdinalIgnoreCase) && condition.Value == "30" && playerLevel >= 30);

        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("wait-for-forgotten-journey-level", runtime.CurrentStepId);

        playerLevel = 30;
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "ff2858f4-53c0-4134-9cbf-89265f1cd764")).StepCompleted);
        Assert.Equal("complete-forgotten-journey", runtime.CurrentStepId);
    }

    [Fact]
    public void CoplinsSpiritPreservesTheMyrkwoodJordandeCrestRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-20-coplin-s-spirit.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-20-coplin-s-spirit.quest.xml"));

        Assert.Equal("ff2858f4-53c0-4134-9cbf-89265f1cd764", definition.StartNpcId);
        Assert.Equal(["ready to continue", "safe", "Myrkwood"], definition.Steps.First().Objectives.Select(objective => objective.Phrase));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-coplin-alfevson" && objective.Phrase == "second crest piece");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "67468a7a-4770-4d76-a616-272993276678" && objective.Phrase == "Coplin");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "ff2858f4-53c0-4134-9cbf-89265f1cd764" && objective.ItemId == "midgard_mystic_epic_15_grenlock_crest_piece");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_135415" && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_20_spirit_dweller_sleeves" && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_524615" && reward.ClassName == "30");
        Assert.DoesNotContain("Growling Ghost", $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Runekeeper Svala", $"{definition.Story} {definition.Summary}", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FallenWarriorPreservesOvesAskheimBattleAndCapturedPayout()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-25-fallen-warrior.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-25-fallen-warrior.quest.xml"));

        Assert.Equal("ff2858f4-53c0-4134-9cbf-89265f1cd764", definition.StartNpcId);
        Assert.Equal(["hear", "battle went poorly", "Falwur remained", "horde of werewolves"], definition.Steps.First().Objectives.Select(objective => objective.Phrase));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "15cbc274-a084-41f9-8ffc-a5b4b7f99c2c");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "ff2858f4-53c0-4134-9cbf-89265f1cd764" && objective.ItemId == "midgard_mystic_epic_15_grenlock_crest_piece");
        QuestDirectorNpcBehavior ove = Assert.Single(definition.Steps.SelectMany(step => step.NpcBehaviors), behavior => behavior.NpcId == "15cbc274-a084-41f9-8ffc-a5b4b7f99c2c");
        Assert.Equal("15cbc274-a084-41f9-8ffc-a5b4b7f99c2c", ove.NpcId);
        Assert.Contains(ove.Events, @event => @event.Type == NpcDirectorEventType.Death);
        Assert.True(definition.Rewards.Experience >= 13762560);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_489611" && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_633647" && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_758469" && reward.ClassName == "30");
        Assert.DoesNotContain("Bright Flame", $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ForgottenJourneyPreservesGunnarSinyrAndTheGrenlockForgeRite()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-30-forgotten-journey.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-30-forgotten-journey.quest.xml"));

        Assert.Equal("ff2858f4-53c0-4134-9cbf-89265f1cd764", definition.StartNpcId);
        Assert.Equal(["complete", "did not return"], definition.Steps.First().Objectives.Select(objective => objective.Phrase));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "100005005");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "ff2858f4-53c0-4134-9cbf-89265f1cd764" && objective.ItemId == "midgard_mystic_epic_15_grenlock_crest_piece");
        Assert.Equal(4, definition.Steps.SelectMany(step => step.Objectives).Count(objective => objective.Type == "deliver-item" && objective.Target == "025ccff1-984f-4a16-978a-f902a6c6f91a" && objective.ItemId == "midgard_mystic_epic_15_grenlock_crest_piece"));
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-experience" && action.Amount == 35943011);
        Assert.Equal(4, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "grant-experience" && action.Amount == 17971504));
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Text.Contains("Svan Alfevson", StringComparison.Ordinal));
        Assert.True(definition.Rewards.Experience >= 71886023);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_686887" && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_389591" && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_144471" && reward.ClassName == "30");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Pellinistra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Challenge Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Runekeeper Svala", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuildOfShadowsSupplyRunUsesTheVerifiedClassicRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-07-supply-run.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-07-supply-run.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("15d9eccd-1c32-44a6-9c2e-40ced10783da", definition.StartNpcId); // Production Magus Agyfen; offer-npcs route each class.
        Assert.Equal("13, 9, 11, 19, 33", definition.Eligibility.Single(condition => condition.Type == "class-any").Value);
        Assert.Equal(6, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "fcd77d06-acf8-4b23-8183-9dca12b9abd9" && npc.ClassName == "33");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "3b653576-45d1-412a-b9de-436492740fa6" && npc.ClassName == "33");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "f6994910-bfcd-4be7-9c66-6e8df1b6d46a" && objective.Phrase == "deliver supplies");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "d22717e1-17ab-4735-be6b-f7945c1f8db8");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "a7bddcd9-79d0-4863-ab93-cae615f0717d" && objective.ItemId == "albion_shadows_epic_07_supplies");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "a7bddcd9-79d0-4863-ab93-cae615f0717d" && objective.Phrase == "Salisbury Plains");
        Assert.Equal(5, definition.Rewards.Items.Count);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_mercenary_sleeves" && reward.ClassName == "11");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_07_reward_heretic_boots" && reward.ClassName == "33");
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Broker Ysabel", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Avalon Marsh", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuildOfShadowsEntryIntoTomorrowRestoresTheCrediacHunt()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-11-entry-into-tomorrow.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-11-entry-into-tomorrow.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("15d9eccd-1c32-44a6-9c2e-40ced10783da", definition.StartNpcId);
        Assert.Equal("albion-shadows-epic-15-rebellion-accepted", definition.NextQuestId);
        Assert.Equal(0, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19, 33");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "15d9eccd-1c32-44a6-9c2e-40ced10783da" && npc.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed" && npc.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "99992240" && npc.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "28981c35-381d-4600-a37f-d3ec378b7855" && npc.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186" && npc.ClassName == "19");
        Assert.Equal(7, definition.OfferNpcs.Count);
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "3ce2271f-b9f6-4504-b55a-250da35504ba");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "23288262-3dde-40ea-9b58-6e2ab612f326");
        Assert.Equal(2, objectives.Count(objective => objective.Type == "deliver-item" && objective.Target == "5eddf464-2886-4084-8607-5a7c5aaff750"));
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "dab4b582-ce93-4f91-ae77-26b8536f652b");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_11_crediac");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_11_reward_cabalist_bookworm" && reward.ClassName == "13");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_11_reward_mercenary_might" && reward.ClassName == "11");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_11_reward_reaver_gem" && reward.ClassName == "19");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_11_reward_necromancer_flayed" && reward.ClassName == "12");
        Assert.DoesNotContain(definition.Rewards.Items, reward => reward.ItemId.StartsWith("dbe_", StringComparison.Ordinal));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Broker Ysabel", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Avalon Marsh", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shades and Shadows", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuildOfShadowsRebellionAcceptedRestoresTheWitnessTrail()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-15-rebellion-accepted.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-15-rebellion-accepted.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        XDocument xml = XDocument.Load(path);

        Assert.Equal("albion-shadows-epic-15-rebellion-accepted", definition.Id);
        Assert.Equal("Epic - Rebellion Accepted", definition.Name);
        Assert.Equal(7, definition.Version);
        Assert.Equal("15d9eccd-1c32-44a6-9c2e-40ced10783da", definition.StartNpcId);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-shadows-epic-20-path-of-the-renegade", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-11-entry-into-tomorrow");
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "15d9eccd-1c32-44a6-9c2e-40ced10783da" && npc.ClassName == "13");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed" && npc.ClassName == "9");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "99992240" && npc.ClassName == "11");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "28981c35-381d-4600-a37f-d3ec378b7855" && npc.ClassName == "12");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186" && npc.ClassName == "19");
        Assert.Equal(new[]
        {
            "speak-with-cabalist-trainer", "speak-with-infiltrator-trainer", "speak-with-mercenary-trainer",
            "speak-with-necromancer-trainer", "speak-with-reaver-trainer", "speak-with-captain-rhodri",
            "question-elrigh", "ask-andri-about-barfog-and-renegades", "report-the-renegades-and-name-sir-dillus"
        }, definition.Steps.Select(step => step.Id));
        Assert.Equal(5, definition.Steps.Count(step => step.Optional));
        Assert.All(definition.Steps.Take(5), step => Assert.True(step.Optional));
        Assert.All(definition.Steps.Skip(5), step => Assert.False(step.Optional));

        (string ClassId, string StepId, string NpcId)[] branches =
        {
            ("13", "speak-with-cabalist-trainer", "15d9eccd-1c32-44a6-9c2e-40ced10783da"),
            ("9", "speak-with-infiltrator-trainer", "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed"),
            ("11", "speak-with-mercenary-trainer", "99992240"),
            ("12", "speak-with-necromancer-trainer", "28981c35-381d-4600-a37f-d3ec378b7855"),
            ("19", "speak-with-reaver-trainer", "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186")
        };
        foreach ((string classId, string stepId, string npcId) in branches)
        {
            QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);
            Assert.Equal(stepId, runtime.CurrentStepId);
            QuestDirectorProgressResult progress = runtime.ApplyObjectiveSignal(new("interact-npc", npcId));
            Assert.True(progress.Matched);
            Assert.True(progress.StepCompleted);
            Assert.Equal("speak-with-captain-rhodri", runtime.CurrentStepId);
            Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4")).StepCompleted);
            Assert.Equal("question-elrigh", runtime.CurrentStepId);
        }

        QuestDirectorStep witnessStep = definition.Steps.Single(step => step.Id == "ask-andri-about-barfog-and-renegades");
        Assert.Equal(2, witnessStep.RequiredObjectives);
        Assert.Equal(new[] { "Barfog", "Renegade" }, witnessStep.Objectives.Select(objective => objective.Phrase));
        QuestDirectorRuntimeState witnessRuntime = new(definition, currentStepId: witnessStep.Id);
        QuestDirectorProgressResult firstWitness = witnessRuntime.ApplyObjectiveSignal(new("whisper-npc", "a6153163-10c7-4afd-89a2-139256ab7d1d", Phrase: "Barfog"));
        Assert.True(firstWitness.Matched);
        Assert.True(firstWitness.ObjectiveCompleted);
        Assert.False(firstWitness.StepCompleted);
        Assert.Equal(witnessStep.Id, witnessRuntime.CurrentStepId);
        QuestDirectorProgressResult secondWitness = witnessRuntime.ApplyObjectiveSignal(new("whisper-npc", "a6153163-10c7-4afd-89a2-139256ab7d1d", Phrase: "Renegade"));
        Assert.True(secondWitness.Matched);
        Assert.True(secondWitness.StepCompleted);
        Assert.Equal("report-the-renegades-and-name-sir-dillus", witnessRuntime.CurrentStepId);

        QuestDirectorStep reportStep = definition.Steps.Single(step => step.Id == "report-the-renegades-and-name-sir-dillus");
        Assert.Equal(2, reportStep.RequiredObjectives);
        Assert.Equal(new[] { "Renegade", "Sir Dillus" }, reportStep.Objectives.Select(objective => objective.Phrase));
        QuestDirectorRuntimeState reportRuntime = new(definition, currentStepId: reportStep.Id);
        QuestDirectorProgressResult firstReport = reportRuntime.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "Renegade"));
        Assert.True(firstReport.Matched);
        Assert.True(firstReport.ObjectiveCompleted);
        Assert.False(firstReport.StepCompleted);
        Assert.Equal(reportStep.Id, reportRuntime.CurrentStepId);
        QuestDirectorProgressResult secondReport = reportRuntime.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "Sir Dillus"));
        Assert.True(secondReport.Matched);
        Assert.True(secondReport.StepCompleted);
        Assert.False(secondReport.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, reportRuntime.Status);
        Assert.Equal(reportStep.Id, reportRuntime.CurrentStepId);

        Assert.Equal(new[]
        {
            "18605038-b27f-40b6-8e44-d129f54d7a43:locals",
            "a6153163-10c7-4afd-89a2-139256ab7d1d:Barfog",
            "a6153163-10c7-4afd-89a2-139256ab7d1d:Renegade",
            "45d3ac8c-b693-4acf-af70-e0f36585e1d4:Renegade",
            "45d3ac8c-b693-4acf-af70-e0f36585e1d4:Sir Dillus"
        }, definition.Steps.Skip(6).SelectMany(step => step.Objectives).Where(objective => objective.Type == "whisper-npc").Select(objective => $"{objective.Target}:{objective.Phrase}"));
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill");
        Assert.Equal(5, definition.Items.Count);
        Assert.DoesNotContain(xml.Root!.Value, "Heretic", StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Boneshaper's Ring", definition.Items.Single(item => item.Id.EndsWith("_13", StringComparison.Ordinal)).Name);
        Assert.Equal("Gem of Shadowy Intentions", definition.Items.Single(item => item.Id.EndsWith("_9", StringComparison.Ordinal)).Name);
        Assert.Equal("Fury", definition.Items.Single(item => item.Id.EndsWith("_11", StringComparison.Ordinal)).Name);
        Assert.Equal("Choker of Dark Deeds", definition.Items.Single(item => item.Id.EndsWith("_12", StringComparison.Ordinal)).Name);
        Assert.Equal("Sleeves of Despair", definition.Items.Single(item => item.Id.EndsWith("_19", StringComparison.Ordinal)).Name);
        Assert.Equal("13", definition.Items.Single(item => item.Id.EndsWith("_13", StringComparison.Ordinal)).Stats!.AllowedClasses);
        Assert.Equal("9", definition.Items.Single(item => item.Id.EndsWith("_9", StringComparison.Ordinal)).Stats!.AllowedClasses);
        Assert.Equal("11", definition.Items.Single(item => item.Id.EndsWith("_11", StringComparison.Ordinal)).Stats!.AllowedClasses);
        Assert.Equal("12", definition.Items.Single(item => item.Id.EndsWith("_12", StringComparison.Ordinal)).Stats!.AllowedClasses);
        Assert.Equal("19", definition.Items.Single(item => item.Id.EndsWith("_19", StringComparison.Ordinal)).Stats!.AllowedClasses);
        Assert.Equal(22.70, definition.Items.Single(item => item.Id.EndsWith("_13", StringComparison.Ordinal)).Stats!.Utility);
        Assert.Equal(27, definition.Items.Single(item => item.Id.EndsWith("_9", StringComparison.Ordinal)).Stats!.Utility);
        Assert.Equal(21.70, definition.Items.Single(item => item.Id.EndsWith("_11", StringComparison.Ordinal)).Stats!.Utility);
        Assert.Equal(14.70, definition.Items.Single(item => item.Id.EndsWith("_12", StringComparison.Ordinal)).Stats!.Utility);
        Assert.Equal(19, definition.Items.Single(item => item.Id.EndsWith("_19", StringComparison.Ordinal)).Stats!.Utility);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Short dialogue in {dialogue.Name.LocalName}: {dialogue.Value.Length} characters."));
        string[] plainTextNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "notes" };
        Assert.DoesNotContain(xml.Descendants().Where(element => plainTextNames.Contains(element.Name.LocalName)), element => element.Value.Contains('[') || element.Value.Contains(']'));
    }

    [Fact]
    public void LordOfDeceitUsesVerifiedTrainerBranchesAndCompletesTheTranslationReturn()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-43-lord-of-deceit-i.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-43-lord-of-deceit-i.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        XDocument xml = XDocument.Load(path);

        Assert.Equal("albion-shadows-epic-43-lord-of-deceit-i", definition.Id);
        Assert.Equal("Epic - Lord of Deceit (Level 43)", definition.Name);
        Assert.Equal(4, definition.Version);
        Assert.Equal("15d9eccd-1c32-44a6-9c2e-40ced10783da", definition.StartNpcId);
        Assert.Equal(43, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-shadows-epic-45-lord-of-deceit-ii", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-40-hidden-insurrection");

        (string ClassId, string StepId, string NpcId)[] branches =
        {
            ("13", "speak-with-cabalist-trainer", "15d9eccd-1c32-44a6-9c2e-40ced10783da"),
            ("9", "speak-with-infiltrator-trainer", "3da67908-4a4c-47d9-90b7-d9cd9c76d5ed"),
            ("11", "speak-with-mercenary-trainer", "99992240"),
            ("12", "speak-with-necromancer-trainer", "28981c35-381d-4600-a37f-d3ec378b7855"),
            ("19", "speak-with-reaver-trainer", "8a5ed225-fcfb-4c5b-94d9-29cf46e8a186")
        };

        Assert.Equal(5, definition.OfferNpcs.Count);
        foreach ((string classId, string stepId, string npcId) in branches)
        {
            Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == npcId && npc.ClassName == classId);
            QuestDirectorStep trainerStep = definition.Steps.Single(step => step.Id == stepId);
            Assert.True(trainerStep.Optional);
            Assert.Contains(trainerStep.Conditions, condition => condition.Type == "class" && condition.Value == classId);
            QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition => condition.Type == "class" && condition.Value == classId);
            Assert.Equal(stepId, runtime.CurrentStepId);
            QuestDirectorProgressResult trainerResult = runtime.ApplyObjectiveSignal(new("whisper-npc", npcId, Phrase: "interested"));
            Assert.True(trainerResult.StepCompleted);
            Assert.Equal("01-rhodri", runtime.CurrentStepId);
        }

        Assert.Equal(new[]
        {
            "speak-with-cabalist-trainer", "speak-with-infiltrator-trainer", "speak-with-mercenary-trainer",
            "speak-with-necromancer-trainer", "speak-with-reaver-trainer", "01-rhodri", "02-tepok",
            "03-bag", "04-twr", "05-rhodri", "05-scouts-spotted", "05-venture-into-camps",
            "05-willing-to-assist", "06-delfina", "07-reports", "08-translation", "09-translation-return"
        }, definition.Steps.Select(step => step.Id));

        QuestDirectorRuntimeState route = new(definition, currentStepId: "01-rhodri");
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "assist us")).StepCompleted);
        Assert.Equal("02-tepok", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("kill", "5db51516-1a8b-4db9-9e77-de01c329665e")).StepCompleted);
        Assert.Equal("03-bag", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", "s43bag")).ObjectiveCompleted);
        Assert.Equal("03-bag", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "Twr ap Alsig")).StepCompleted);
        Assert.Equal("04-twr", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("deliver-item", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", "s43dispatch")).StepCompleted);
        Assert.Equal("05-rhodri", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("interact-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4")).ObjectiveCompleted);
        Assert.Equal("05-rhodri", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "work is done")).StepCompleted);
        Assert.Equal("05-scouts-spotted", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "scouts were spotted")).StepCompleted);
        Assert.Equal("05-venture-into-camps", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "venture into the camps")).StepCompleted);
        Assert.Equal("05-willing-to-assist", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "willing to assist")).StepCompleted);
        Assert.Equal("06-delfina", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("kill", "d3a5f1d4-07b8-458c-b5ff-9b463a86f668")).StepCompleted);
        Assert.Equal("07-reports", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", "s43reports")).StepCompleted);
        Assert.Equal("08-translation", route.CurrentStepId);
        Assert.True(route.ApplyObjectiveSignal(new("deliver-item", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", "s43translation")).StepCompleted);
        Assert.Equal("09-translation-return", route.CurrentStepId);
        QuestDirectorProgressResult finalResult = route.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", "s43translated"));
        Assert.True(finalResult.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, route.Status);

        QuestDirectorObjective[] objectives = definition.Steps.SelectMany(step => step.Objectives).ToArray();
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "5db51516-1a8b-4db9-9e77-de01c329665e");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "d3a5f1d4-07b8-458c-b5ff-9b463a86f668");
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Target == "giant spider");
        Assert.Equal(10, definition.Items.Count);
        Assert.Equal(5, definition.Rewards.Items.Count);
        Assert.Contains(definition.Items, item => item.Id == "s43translation" && item.Name == "Tylwyth Teg Reports for Translation");
        Assert.Contains(definition.Items, item => item.Id == "s43translated" && item.Name == "Translated Tylwyth Teg Reports");
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "s43reports"));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "s43translation"));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "s43translated"));
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "s43translation");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "s43translated");
        foreach (string questItemId in new[] { "s43bag", "s43dispatch", "s43reports", "s43translation", "s43translated" })
        {
            Assert.Equal(1, objectives.Count(objective => objective.Type == "deliver-item" && objective.ItemId == questItemId));
            Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == questItemId));
            Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == questItemId));
        }
        Assert.Equal(2956179840, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.All(definition.Rewards.Items, reward => Assert.Equal(1, definition.Items.Single(item => item.Id == reward.ItemId).Stats!.Realm));
        Assert.Equal(52.00, definition.Items.Single(item => item.Id == "s43i").Stats!.Utility);
        Assert.Equal(26.70, definition.Items.Single(item => item.Id == "s43m").Stats!.Utility);
        Assert.Equal(57.00, definition.Items.Single(item => item.Id == "s43c").Stats!.Utility);
        Assert.Equal(57.00, definition.Items.Single(item => item.Id == "s43n").Stats!.Utility);
        Assert.Equal(52.00, definition.Items.Single(item => item.Id == "s43r").Stats!.Utility);
        Assert.DoesNotContain(xml.Root!.Value, "Heretic", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "response"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Short dialogue in {dialogue.Name.LocalName}: {dialogue.Value.Length} characters."));
        string[] plainTextNames = { "summary", "story", "title", "description", "goal", "message", "complete-quest", "notes" };
        Assert.DoesNotContain(xml.Descendants().Where(element => plainTextNames.Contains(element.Name.LocalName)), element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.DoesNotContain(xml.Root!.Value, "Delphina", StringComparison.Ordinal);
        Assert.DoesNotContain(xml.Root!.Value, "Caer Boldiam", StringComparison.Ordinal);
    }

    [Fact]
    public void GuildOfShadowsPathOfTheRenegadeRestoresTheVerifiedEvidenceTrail()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-20-path-of-the-renegade.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-20-path-of-the-renegade.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        XDocument xml = XDocument.Load(path);

        Assert.Equal("albion-shadows-epic-20-path-of-the-renegade", definition.Id);
        Assert.Equal("Epic - Path of the Renegade", definition.Name);
        Assert.Equal(9, definition.Version);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", definition.StartNpcId);
        Assert.Equal(20, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-shadows-epic-25-regal-nobility-i", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19, 33");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-15-rebellion-accepted");
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(new[]
        {
            "defeat-renegade-guard", "return-guard-diary", "defeat-arawnite-messenger",
            "return-orders-to-rhodri", "give-orders-to-omis", "return-translated-orders"
        }, definition.Steps.Select(step => step.Id));

        QuestDirectorStep guard = definition.Steps[0];
        QuestDirectorObjective guardObjective = Assert.Single(guard.Objectives);
        Assert.Equal("kill", guardObjective.Type);
        Assert.Equal("renegade guard", guardObjective.Target);
        Assert.Equal("name", guardObjective.Match);
        Assert.Contains(guard.OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_20_guards_diary" && action.Amount == 1);

        QuestDirectorStep diary = definition.Steps[1];
        Assert.Equal("deliver-item", Assert.Single(diary.Objectives).Type);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", diary.Objectives[0].Target);
        Assert.Equal("albion_shadows_epic_20_guards_diary", diary.Objectives[0].ItemId);
        Assert.Contains(diary.OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_guards_diary" && action.Amount == 1);

        QuestDirectorStep messenger = definition.Steps[2];
        QuestDirectorObjective messengerObjective = Assert.Single(messenger.Objectives);
        Assert.Equal("kill", messengerObjective.Type);
        Assert.Equal("arawnite messenger", messengerObjective.Target);
        Assert.Equal("name", messengerObjective.Match);
        Assert.Contains(messenger.OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_20_arawnite_orders" && action.Amount == 1);

        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", definition.Steps[3].Objectives[0].Target);
        Assert.Equal("5eddf464-2886-4084-8607-5a7c5aaff750", definition.Steps[4].Objectives[0].Target);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", definition.Steps[5].Objectives[0].Target);
        Assert.Equal("Give the Arawnite Orders to Captain Rhodri in Snowdonia Fortress.", definition.Steps[3].Goal);
        Assert.Equal("Give the Arawnite Orders to Omis in Swanton Keep.", definition.Steps[4].Goal);
        Assert.Equal("Return the translated Arawnite Orders to Captain Rhodri in Snowdonia Fortress.", definition.Steps[5].Goal);
        Assert.All(new[] { definition.Steps[3], definition.Steps[4], definition.Steps[5] }, step =>
        {
            QuestDirectorObjective delivery = Assert.Single(step.Objectives);
            Assert.Equal("deliver-item", delivery.Type);
            Assert.Equal("albion_shadows_epic_20_arawnite_orders", delivery.ItemId);
        });
        Assert.Contains(definition.Steps[3].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_arawnite_orders");
        Assert.Contains(definition.Steps[3].OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_20_arawnite_orders");
        Assert.Contains(definition.Steps[4].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_arawnite_orders");
        Assert.Contains(definition.Steps[4].OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_20_arawnite_orders");
        Assert.Contains(definition.Steps[5].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_arawnite_orders");

        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_guards_diary" && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_20_arawnite_orders" && action.Amount == 1);
        Assert.Equal(3557893, definition.Rewards.Experience);
        Assert.Equal(6000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_97437" && reward.ClassName == "13");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_820909" && reward.ClassName == "11");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_604497" && reward.ClassName == "9");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_40474" && reward.ClassName == "12");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_910456" && reward.ClassName == "19");
        Assert.DoesNotContain(definition.Rewards.Items, reward => reward.ClassName == "33");
        Assert.Contains("Cloak of Heresy", definition.Notes, StringComparison.Ordinal);
        Assert.Contains("no matching itemtemplate", definition.Notes, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("coordinate", text.Value, StringComparison.OrdinalIgnoreCase);
        }
        Assert.All(xml.Descendants("say").Concat(xml.Descendants("say-to-player")), dialogue =>
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was {dialogue.Value.Length} characters."));

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Equal("defeat-renegade-guard", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "unrelated", TargetName: "unrelated mob")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "live-guard", TargetName: "renegade guard")).StepCompleted);
        Assert.Equal("return-guard-diary", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", "wrong-npc", ItemId: "albion_shadows_epic_20_guards_diary")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", ItemId: "albion_shadows_epic_20_guards_diary")).StepCompleted);
        Assert.Equal("defeat-arawnite-messenger", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "live-messenger", TargetName: "arawnite messenger")).StepCompleted);
        Assert.Equal("return-orders-to-rhodri", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", ItemId: "albion_shadows_epic_20_arawnite_orders")).StepCompleted);
        Assert.Equal("give-orders-to-omis", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "5eddf464-2886-4084-8607-5a7c5aaff750", ItemId: "albion_shadows_epic_20_arawnite_orders")).StepCompleted);
        Assert.Equal("return-translated-orders", runtime.CurrentStepId);
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("deliver-item", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", ItemId: "albion_shadows_epic_20_arawnite_orders"));
        Assert.True(completed.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void GuildOfShadowsRegalNobilityRestoresBarfogsAlliance()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-25-regal-nobility-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-25-regal-nobility-i.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        XDocument xml = XDocument.Load(questPath);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.Equal("albion-shadows-epic-25-regal-nobility-i", definition.Id);
        Assert.Equal("Epic - Regal Nobility I", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", definition.StartNpcId);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-shadows-epic-30-regal-nobility-ii", definition.NextQuestId);
        string nextQuestPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-30-regal-nobility-ii.quest.xml");
        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(nextQuestPath);
        Assert.Equal(definition.NextQuestId, nextQuest.Id);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", nextQuest.StartNpcId);
        Assert.Equal(30, nextQuest.MinLevel);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-20-path-of-the-renegade");
        Assert.Empty(definition.OfferNpcs);
        Assert.DoesNotContain(definition.OnAccept, action => action.Type == "say");
        Assert.Equal(new[]
        {
            "speak-with-rhodri", "slay-sir-dillus", "offer-bors-support", "show-the-arawnite-orders",
            "slay-cythraul", "return-cythraul-skull"
        }, definition.Steps.Select(step => step.Id));

        Assert.Equal(3, definition.Steps[0].RequiredObjectives);
        Assert.Equal(3, definition.Steps[0].Objectives.Count);
        QuestDirectorObjective opening = definition.Steps[0].Objectives[0];
        Assert.Equal("interact-npc", opening.Type);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", opening.Target);
        QuestDirectorObjective matter = definition.Steps[0].Objectives[1];
        Assert.Equal("whisper-npc", matter.Type);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", matter.Target);
        Assert.Equal("matter", matter.Phrase);
        QuestDirectorObjective dispatch = definition.Steps[0].Objectives[2];
        Assert.Equal("whisper-npc", dispatch.Type);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", dispatch.Target);
        Assert.Equal("dispatch", dispatch.Phrase);
        Assert.Contains(xml.Descendants("whisper-npc").Attributes("prompt"), prompt => prompt.Value.Contains("[matter]", StringComparison.Ordinal));
        Assert.Contains(xml.Descendants("whisper-npc").Attributes("prompt"), prompt => prompt.Value.Contains("[dispatch]", StringComparison.Ordinal));
        QuestDirectorObjective dillus = Assert.Single(definition.Steps[1].Objectives);
        Assert.Equal("kill", dillus.Type);
        Assert.Equal("d7820e21-fb70-47dc-9d38-89d866668d9b", dillus.Target);
        Assert.Equal(2, definition.Steps[2].RequiredObjectives);
        Assert.Equal(2, definition.Steps[2].Objectives.Count);
        QuestDirectorObjective cythraul = Assert.Single(definition.Steps[4].Objectives);
        Assert.Equal("kill", cythraul.Type);
        Assert.Equal("cythraul", cythraul.Target);
        Assert.Equal("name", cythraul.Match);
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Target == "bwgan hunter");

        Assert.Equal(3, definition.Items.Count);
        Assert.Contains(definition.Items, item => item.Id == "albion_shadows_epic_25_arawnite_orders" && item.Name == "Arawnite Orders");
        Assert.Contains(definition.Items, item => item.Id == "albion_shadows_epic_25_cythraul_skull" && item.Name == "Cythraul Skull");
        Assert.Contains(definition.Items, item => item.Id == "albion_shadows_epic_25_pain_threaded_cloak" && item.Name == "Pain Threaded Cloak" && item.TemplateId == "Glimmering_Mantle");
        Assert.DoesNotContain(definition.OnAccept, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_25_arawnite_orders");
        Assert.Equal(2, definition.OnAbandon.Count(action => action.Type == "remove-item"));
        Assert.Contains(definition.OnAbandon, action => action.Value == "albion_shadows_epic_25_arawnite_orders");
        Assert.Contains(definition.OnAbandon, action => action.Value == "albion_shadows_epic_25_cythraul_skull");
        Assert.Contains(definition.Steps[0].OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_25_arawnite_orders" && action.Amount == 1);
        Assert.Contains(definition.Steps[3].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_25_arawnite_orders");
        Assert.Contains(definition.Steps[4].OnComplete, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_25_cythraul_skull");
        Assert.Contains(definition.Steps[5].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_25_cythraul_skull");

        Assert.Equal(23719272, definition.Rewards.Experience);
        Assert.Equal(20000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_shadows_epic_25_pain_threaded_cloak" && reward.ClassName == "12" && reward.Count == 1);
        Assert.Contains("Cythraul route", definition.Notes, StringComparison.Ordinal);
        Assert.Contains("90 exact cythraul rows", definition.Notes, StringComparison.Ordinal);
        Assert.Contains("No exact Cythraul Skull or Pain Threaded Cloak itemtemplate", definition.Notes, StringComparison.Ordinal);
        Assert.DoesNotContain("bwgan", definition.Notes, StringComparison.OrdinalIgnoreCase);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Equal("speak-with-rhodri", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4")).StepCompleted);
        Assert.Equal("speak-with-rhodri", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "matter")).StepCompleted);
        Assert.Equal("speak-with-rhodri", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4", Phrase: "dispatch")).StepCompleted);
        Assert.Equal("slay-sir-dillus", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "d7820e21-fb70-47dc-9d38-89d866668d9b")).StepCompleted);
        Assert.Equal("offer-bors-support", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("whisper-npc", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", Phrase: "support")).StepCompleted);
        Assert.Equal("offer-bors-support", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", Phrase: "Sir Dillus")).StepCompleted);
        Assert.Equal("show-the-arawnite-orders", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", ItemId: "albion_shadows_epic_25_arawnite_orders")).StepCompleted);
        Assert.Equal("slay-cythraul", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "live-cythraul", TargetName: "cythraul")).StepCompleted);
        Assert.Equal("return-cythraul-skull", runtime.CurrentStepId);
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("deliver-item", "0acf83c7-1577-419d-9b18-fc03bce1f8b3", ItemId: "albion_shadows_epic_25_cythraul_skull"));
        Assert.True(completed.StepCompleted);
        Assert.False(completed.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(runtime.GetRewardChoices());
        Assert.True(runtime.TryCompleteWithoutRewardChoice(null));
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.True(runtime.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);

        Assert.DoesNotContain(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"), element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"), text =>
        {
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("on-whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UUID", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("coordinate", text.Value, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt" or "broadcast"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Short dialogue in {dialogue.Name.LocalName}: {dialogue.Value.Length} characters."));
        Assert.DoesNotContain(xml.Root!.DescendantsAndSelf(), element => element.Value.Contains("UUID", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GuildOfShadowsLevelThirtyRestoresTheAssassinsTrap()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-30-regal-nobility-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-shadows-epic-30-regal-nobility-ii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        XDocument xml = XDocument.Load(questPath);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("albion-shadows-epic-30-regal-nobility-ii", definition.Id);
        Assert.Equal("Epic - Regal Nobility: The Assassin's Mark", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal("45d3ac8c-b693-4acf-af70-e0f36585e1d4", definition.StartNpcId);
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-shadows-epic-40-hidden-insurrection", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "13, 9, 11, 12, 19, 33");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-shadows-epic-25-regal-nobility-i");
        Assert.Empty(definition.OfferNpcs);
        Assert.Equal(new[]
        {
            "deliver-rhodris-case", "hear-the-assassination-report", "spring-the-assassins-trap", "finish-the-case-with-rhodri"
        }, definition.Steps.Select(step => step.Id));
        Assert.Contains(definition.OnAccept, action => action.Type == "give-item" && action.Value == "albion_shadows_epic_30_document_for_veral");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "albion_shadows_epic_30_document_for_veral");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "7f8d2499-568c-483e-a255-eebdaa09e8c0" && objective.ItemId == "albion_shadows_epic_30_document_for_veral");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "7f8d2499-568c-483e-a255-eebdaa09e8c0" && objective.Phrase == "local report");
        QuestDirectorStep trap = Assert.Single(definition.Steps, step => step.Id == "spring-the-assassins-trap");
        NpcDirectorActionDefinition spawn = Assert.Single(trap.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SpawnNpcDirector);
        Assert.Equal("epic-albion-arawnite-assassin", spawn.Value);
        Assert.Equal("event-player", spawn.Target);
        Assert.Equal(140, spawn.SecondaryNumber);
        QuestDirectorObjective assassin = Assert.Single(objectives, objective => objective.Type == "kill" && objective.Target == "epic-albion-arawnite-assassin");
        Assert.Equal("id", assassin.Match);
        Assert.Equal(60878593, definition.Rewards.Experience);
        Assert.Equal(20000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal(6, definition.Rewards.Items.Count);
        foreach ((string classId, string itemId, string name, string templateId) in new[]
        {
            ("13", "albion_shadows_epic_30_regal_nobility_ii_reward_13", "Visage of Death", "Tribunus_Staff_of_the_Damned"),
            ("9", "albion_shadows_epic_30_regal_nobility_ii_reward_9", "Shadowbinder's Mantle", "Boogieman_Mantle"),
            ("11", "albion_shadows_epic_30_regal_nobility_ii_reward_11", "Gauntlets of Blinding Speed", "BT_Bloodforged_Gauntlets332"),
            ("12", "albion_shadows_epic_30_regal_nobility_ii_reward_12", "Charred Staff of Blight", "Tribunus_Staff_of_the_Damned"),
            ("19", "albion_shadows_epic_30_regal_nobility_ii_reward_19", "Mantle of Shadow", "Boogieman_Mantle"),
            ("33", "albion_shadows_epic_30_regal_nobility_ii_reward_33", "Shield of Heretics", "Decaying_Legions_Shield")
        })
        {
            QuestDirectorRewardItem reward = Assert.Single(definition.Rewards.Items, item => item.ItemId == itemId && item.ClassName == classId);
            Assert.Equal(1, reward.Count);
            QuestDirectorItemDefinition item = Assert.Single(definition.Items, candidate => candidate.Id == itemId);
            Assert.Equal(name, item.Name);
            Assert.Equal(templateId, item.TemplateId);
            Assert.NotNull(item.Stats);
            Assert.Equal(classId, item.Stats!.AllowedClasses);
            Assert.Equal(30, item.Stats.LevelRequirement);
            Assert.Equal(1, item.Stats.Realm);
        }
        Assert.Equal(37, definition.Items.Single(item => item.Id.EndsWith("_reward_13", StringComparison.Ordinal)).Stats!.Bonus2Type);
        Assert.Equal(49, definition.Items.Single(item => item.Id.EndsWith("_reward_9", StringComparison.Ordinal)).Stats!.Bonus1Type);
        Assert.Equal(28, definition.Items.Single(item => item.Id.EndsWith("_reward_11", StringComparison.Ordinal)).Stats!.Bonus1Type);
        Assert.Equal(27, definition.Items.Single(item => item.Id.EndsWith("_reward_12", StringComparison.Ordinal)).Stats!.Bonus2Type);
        Assert.Equal(40, definition.Items.Single(item => item.Id.EndsWith("_reward_19", StringComparison.Ordinal)).Stats!.Bonus1Type);
        Assert.Equal(43, definition.Items.Single(item => item.Id.EndsWith("_reward_33", StringComparison.Ordinal)).Stats!.Bonus1Type);
        Assert.Contains("No normal database mob row named Arawnite Assassin exists", definition.Notes, StringComparison.Ordinal);
        Assert.Contains("20,000 copper is retained", definition.Notes, StringComparison.Ordinal);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Equal("deliver-rhodris-case", runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", "wrong-npc", ItemId: "albion_shadows_epic_30_document_for_veral")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "7f8d2499-568c-483e-a255-eebdaa09e8c0", ItemId: "albion_shadows_epic_30_document_for_veral")).StepCompleted);
        Assert.Equal("hear-the-assassination-report", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("whisper-npc", "7f8d2499-568c-483e-a255-eebdaa09e8c0", Phrase: "local report")).StepCompleted);
        Assert.Equal("spring-the-assassins-trap", runtime.CurrentStepId);
        QuestDirectorProgressResult rhodri = runtime.ApplyObjectiveSignal(new("interact-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4"));
        Assert.True(rhodri.Matched);
        Assert.False(rhodri.StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "epic-albion-arawnite-assassin")).StepCompleted);
        Assert.Equal("finish-the-case-with-rhodri", runtime.CurrentStepId);
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("interact-npc", "45d3ac8c-b693-4acf-af70-e0f36585e1d4"));
        Assert.True(completed.StepCompleted);
        Assert.False(completed.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);

        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Broker Ysabel", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Campacorentin", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"), element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "prompt"), dialogue =>
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Short dialogue in {dialogue.Name.LocalName}: {dialogue.Value.Length} characters."));
        Assert.DoesNotContain(xml.Root!.DescendantsAndSelf(), element => element.Value.Contains("UUID", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void HiberniaEssenceStrangeMattersIndeedRestoresTheMadSpritesProphecy()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-07-strange-matters-indeed.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-07-strange-matters-indeed.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        string questPath = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-07-strange-matters-indeed.quest.xml");
        XDocument xml = XDocument.Load(questPath);

        Assert.Equal("24738032-094b-409d-aa75-d4b965c31b99", definition.StartNpcId);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(14, definition.MaxLevel);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal("hibernia-essence-epic-11-roane-skin", definition.NextQuestId);
        foreach ((string classId, string trainerName, string trainerId, string trainerStepId, string oakStepId) in new[]
        {
            ("48", "Selia", "e3ddfd06-df60-49d7-89db-aed059867903", "receive-trainers-warning", "ask-about-the-dead-oak"),
            ("45", "Lasairiona", "8691201a-2941-4afe-a4a5-b391ba6a3870", "receive-trainers-warning-champion", "ask-about-the-dead-oak-champion"),
            ("41", "Anwar", "70a2771e-e66a-4b49-b6e9-bc96c0fc93bb", "receive-trainers-warning-enchanter", "ask-about-the-dead-oak-enchanter"),
            ("49", "Blathnaid", "24738032-094b-409d-aa75-d4b965c31b99", "receive-trainers-warning-nightshade", "ask-about-the-dead-oak-nightshade")
        })
        {
            QuestDirectorStep trainerStep = definition.Steps.Single(step => step.Id == trainerStepId);
            QuestDirectorStep oakStep = definition.Steps.Single(step => step.Id == oakStepId);
            Assert.Contains(trainerStep.Conditions, condition => condition.Type == "class" && condition.Value == classId);
            Assert.Contains(trainerName, trainerStep.Goal, StringComparison.Ordinal);
            Assert.Contains(trainerStep.Objectives, objective => objective.Type == "interact-npc" && objective.Target == trainerId);
            Assert.Contains(oakStep.Conditions, condition => condition.Type == "class" && condition.Value == classId);
            Assert.Contains(trainerName, oakStep.Goal, StringComparison.Ordinal);
            Assert.DoesNotContain("Whisper", oakStep.Goal, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("[", oakStep.Goal, StringComparison.Ordinal);
            Assert.DoesNotContain("]", oakStep.Goal, StringComparison.Ordinal);
            Assert.Contains(oakStep.Objectives, objective => objective.Type == "whisper-npc" && objective.Target == trainerId && objective.Phrase == "dead oak among the trees");
        }
        Assert.DoesNotContain(definition.Steps.Select(step => step.Goal), goal => goal.StartsWith("Whisper", StringComparison.OrdinalIgnoreCase));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message"), element =>
            Assert.DoesNotContain("[", element.Value, StringComparison.Ordinal));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message"), element =>
            Assert.DoesNotContain("]", element.Value, StringComparison.Ordinal));
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "e3ddfd06-df60-49d7-89db-aed059867903" && objective.Phrase == "dead oak among the trees");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "e0837217-7245-4d22-9407-d8d71b2f8f93" && objective.Phrase == "nonsensical phrases");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "e0837217-7245-4d22-9407-d8d71b2f8f93" && objective.Phrase == "ocean is falling");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "e0837217-7245-4d22-9407-d8d71b2f8f93" && objective.Phrase == "before the worlds were one");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "e0837217-7245-4d22-9407-d8d71b2f8f93" && objective.Phrase == "the only Veil");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "437986ac-42e0-4f2d-8c66-1bf91b9569d9" && objective.ItemId == "hibernia_essence_epic_07_fagans_message");
        Assert.Single(xml.Descendants("give-item"), element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_07_fagans_message");
        Assert.Equal(2, xml.Descendants("remove-item").Count(element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_07_fagans_message"));
        Assert.True(definition.Rewards.Experience >= 9600);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_07_reward_bard" && reward.ClassName == "48");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_07_reward_champion" && reward.ClassName == "45");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_07_reward_enchanter" && reward.ClassName == "41");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_07_reward_nightshade" && reward.ClassName == "49");
        Assert.Equal("dbe_148087", definition.Items.Single(item => item.Id == "hibernia_essence_epic_07_reward_bard").TemplateId);
        Assert.Equal(40, definition.Items.Single(item => item.Id == "hibernia_essence_epic_07_reward_champion").Stats.Bonus1Type);
        Assert.Equal(67, definition.Items.Single(item => item.Id == "hibernia_essence_epic_07_reward_enchanter").Stats.Bonus3Type);
        Assert.Equal(196, definition.Items.Single(item => item.Id == "hibernia_essence_epic_07_reward_nightshade").Stats.Bonus4Type);
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill");
        Assert.All(xml.Descendants("whisper-npc"), element => Assert.True(((string?)element.Attribute("prompt"))?.Length >= 400, "Whisper prompts must be substantial."));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say-to-player" or "say"), element => Assert.True(element.Value.Length >= 400, "NPCSay lines must be substantial."));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Path of Essence trainer", File.ReadAllText(questPath), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Tir na Nog", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lough Derg", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("The Bark Scroll", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Valley of Bri Leith", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaEssenceRoaneSkinRestoresPrimaryArchiveRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-11-roane-skin.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-11-roane-skin.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("24738032-094b-409d-aa75-d4b965c31b99", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e3ddfd06-df60-49d7-89db-aed059867903" && npc.ClassName == "48");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "8691201a-2941-4afe-a4a5-b391ba6a3870" && npc.ClassName == "45");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "70a2771e-e66a-4b49-b6e9-bc96c0fc93bb" && npc.ClassName == "41");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "b9dce98c-aac9-45e6-abc8-907fc39c5a1f" && objective.Phrase == "Resa");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4" && objective.Phrase == "Resa");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-hibernia-essence-resa" && objective.Phrase == "Hazard");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "50b2af4f-0f97-4316-a490-62426cbab072");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "epic-hibernia-essence-resa" && objective.ItemId == "hibernia_essence_epic_11_roane_skin");
        Assert.True(definition.Rewards.Experience >= 31000);
        Assert.True(definition.Rewards.Money > 0);
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Keeper Siofra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Valley of Bri Leith", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Recovered Token", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaEssenceSeekTheMoonstoneOneRestoresMacnolsBetrayal()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-15-seek-the-moonstone-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-15-seek-the-moonstone-i.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("24738032-094b-409d-aa75-d4b965c31b99", definition.StartNpcId);
        Assert.Equal(3, definition.OfferNpcs.Count);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "437986ac-42e0-4f2d-8c66-1bf91b9569d9" && objective.Phrase == "seek the Moonstone");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "18f4d5e4-e799-460d-99b4-a8219187177f" && objective.Phrase == "the Moonstone");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "e27167fa-0950-40a5-8336-2814aa38c8bb");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "18f4d5e4-e799-460d-99b4-a8219187177f" && objective.ItemId == "hibernia_essence_epic_15_nocks_head");
        QuestDirectorStep bargain = Assert.Single(definition.Steps, step => step.Id == "pay-macnols-price");
        Assert.Contains(bargain.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.StartAttack && action.Target == "event-player");
        Assert.DoesNotContain(bargain.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SpawnNpcDirector);
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "18f4d5e4-e799-460d-99b4-a8219187177f");
        Assert.True(definition.Rewards.Experience >= 1651506);
        Assert.True(definition.Rewards.Money >= 800);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_225399");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Keeper Siofra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Challenge Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("renegade Blademaster", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaEssenceSeekTheMoonstoneTwoRestoresMerleMaeveAndCriostoinsPromise()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(questDirectory, "hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml"));
        QuestDirectorDefinition merlesInformant = QuestDirectorXmlLoader.LoadFile(Path.Combine(questDirectory, "hibernia-essence-epic-15-merles-informant.quest.xml"));
        QuestDirectorDefinition criostoinsPromise = QuestDirectorXmlLoader.LoadFile(Path.Combine(questDirectory, "hibernia-essence-epic-20-criostoins-promise.quest.xml"));
        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(Path.Combine(questDirectory, "hibernia-essence-epic-25-seek-the-moonstone-iii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> merleObjectives = merlesInformant.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("391f642e-4790-47e6-91be-6b7f5a01fda4", definition.StartNpcId);
        Assert.Equal("hibernia-essence-epic-25-seek-the-moonstone-iii", definition.NextQuestId);
        QuestDirectorRepairItem repair = Assert.Single(definition.LegacyRepairItems);
        Assert.Equal("hibernia_essence_epic_20_silver_crown", repair.ItemId);
        Assert.Equal(1, repair.Count);
        Assert.Equal(25, nextQuest.MinLevel);
        Assert.Equal("a37f66ce-ba62-451b-af3e-4f9988abe8e6", nextQuest.StartNpcId);
        Assert.Contains(nextQuest.OfferNpcs, npc => npc.NpcId == "100f1106-be67-4c61-85d3-159af8ae73bb");
        Assert.Contains(merleObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "c25fa9bd-f4e3-4036-863e-1d5ccf357d56" && objective.Phrase == "Moonstone");
        Assert.Contains(merleObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "a8b69f55-7d6d-410f-8b2a-dc1ce2687f17" && objective.Phrase == "Creeper");
        Assert.Contains(merleObjectives, objective => objective.Type == "kill" && objective.Target == "d83c847f-69e0-4e2d-a414-0570a3e49f96");
        Assert.DoesNotContain("Moonstone Lake", XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-15-merles-informant.quest.xml")).Root!.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "391f642e-4790-47e6-91be-6b7f5a01fda4" && objective.ItemId == "hibernia_essence_epic_20_silver_crown");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "391f642e-4790-47e6-91be-6b7f5a01fda4" && objective.Phrase == "Fagan's Signet");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "7fdb6833-9101-4ae9-a43b-bab344636b85");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "100030893");
        Assert.Contains(criostoinsPromise.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "1572ff47-2ab2-4038-ab07-282a8452554a" && objective.Phrase == "Criostoin's Promise");
        Assert.Contains(criostoinsPromise.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "1572ff47-2ab2-4038-ab07-282a8452554a" && objective.Phrase == "the wand");
        Assert.Contains(criostoinsPromise.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "1572ff47-2ab2-4038-ab07-282a8452554a" && objective.Phrase == "find this");
        QuestDirectorStep ainrebh = Assert.Single(criostoinsPromise.Steps, step => step.Id == "deliver-the-promise-to-ainrebh");
        Assert.Contains(ainrebh.Objectives, objective => objective.Type == "deliver-item" && objective.Target == "7a12324f-6ea6-42ac-80e6-a403be684b90" && objective.ItemId == "hibernia_essence_epic_20_criostoins_promise");
        Assert.Equal(2048130, criostoinsPromise.Rewards.Experience);
        Assert.Equal(700, criostoinsPromise.Rewards.Money);
        Assert.Equal(681235, definition.Rewards.Experience);
        Assert.Equal(5300, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_20_empyrean_mist_leggings_bard" && reward.ClassName == "48");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_20_empyrean_mist_hauberk_champion" && reward.ClassName == "45");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_20_empyrean_mist_robes_enchanter" && reward.ClassName == "41");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_20_empyrean_mist_cloak_nightshade" && reward.ClassName == "49");
        QuestDirectorItemDefinition leggings = Assert.Single(definition.Items, item => item.Id == "hibernia_essence_epic_20_empyrean_mist_leggings_bard");
        Assert.Equal("dbe_680605", leggings.TemplateId);
        Assert.Equal(40, leggings.Stats!.DpsAf);
        Assert.Equal(19, leggings.Stats.SpeedAbs);
        QuestDirectorItemDefinition hauberk = Assert.Single(definition.Items, item => item.Id == "hibernia_essence_epic_20_empyrean_mist_hauberk_champion");
        Assert.Equal("dbe_848215", hauberk.TemplateId);
        Assert.Equal(28, hauberk.Stats!.Bonus4);
        QuestDirectorItemDefinition robes = Assert.Single(definition.Items, item => item.Id == "hibernia_essence_epic_20_empyrean_mist_robes_enchanter");
        Assert.Equal("dbe_102823", robes.TemplateId);
        Assert.Equal(70, robes.Stats!.Bonus1Type);
        QuestDirectorItemDefinition cloak = Assert.Single(definition.Items, item => item.Id == "hibernia_essence_epic_20_empyrean_mist_cloak_nightshade");
        Assert.Equal("dbe_149502", cloak.TemplateId);
        Assert.Equal(10, cloak.Stats!.BonusLevel);
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value == "hibernia_essence_epic_20_collar");
        Assert.Contains(definition.Steps.Single(step => step.Id == "reach-watcher-rylie").OnComplete, action => action.Type == "start-quest" && action.Target == "hibernia-essence-epic-20-criostoins-promise");
        Assert.DoesNotContain(definition.OnAccept, action => action.Type == "start-quest" && action.Target == "hibernia-essence-epic-20-criostoins-promise");
        Assert.Contains(merlesInformant.OnAbandon, action => action.Type == "remove-item" && action.Value == "hibernia_essence_epic_20_silver_crown");
        Assert.Contains(criostoinsPromise.OnAbandon, action => action.Type == "remove-item" && action.Value == "hibernia_essence_epic_20_criostoins_promise");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "hibernia_essence_epic_20_collar");
        QuestDirectorStep gate = Assert.Single(definition.Steps, step => step.Id == "bring-the-crown-to-maeve");
        Assert.Equal(1, gate.RequiredObjectives);
        Assert.Contains(gate.Objectives, objective => objective.Type == "interact-npc" && objective.Target == "391f642e-4790-47e6-91be-6b7f5a01fda4");
        QuestDirectorStep finalStep = Assert.Single(definition.Steps, step => step.Id == "return-to-maeve");
        Assert.Equal(3, finalStep.RequiredObjectives);
        Assert.Contains(finalStep.Objectives, objective => objective.Type == "quest-completed" && objective.Target == "hibernia-essence-epic-15-merles-informant");
        Assert.Contains(finalStep.Objectives, objective => objective.Type == "quest-completed" && objective.Target == "hibernia-essence-epic-20-criostoins-promise");
        Assert.Contains(finalStep.Objectives, objective => objective.Type == "deliver-item" && objective.ItemId == "hibernia_essence_epic_20_silver_crown");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Keeper Siofra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Oath-Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Chief Gaeth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("black stone", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Moonstone Lake", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("whisper", playerText, StringComparison.OrdinalIgnoreCase);

        XElement[] auditedRoots =
        [
            XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-15-merles-informant.quest.xml")).Root!,
            XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-20-criostoins-promise.quest.xml")).Root!,
            XDocument.Load(Path.Combine(questDirectory, "hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml")).Root!
        ];
        foreach (XElement root in auditedRoots)
        {
            foreach (XElement element in root.Descendants()
                         .Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest" or "notes"))
            {
                Assert.DoesNotContain("[", element.Value);
                Assert.DoesNotContain("]", element.Value);
                if (element.Name.LocalName != "notes")
                {
                    Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("objective", element.Value, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("UUID", element.Value, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("template", element.Value, StringComparison.OrdinalIgnoreCase);
                }
            }

            foreach (XElement item in root.Descendants("item"))
                Assert.DoesNotContain("DO NOT DELETE", (string?)item.Attribute("description") ?? string.Empty, StringComparison.OrdinalIgnoreCase);

            foreach (XElement dialogue in root.Descendants()
                         .Where(element => element.Name.LocalName is "say-to-player" or "say" or "dialogue"))
                Assert.True(dialogue.Value.Length >= 400, $"Dialogue is only {dialogue.Value.Length} characters: {dialogue.Value}");
        }
    }

    [Fact]
    public void HiberniaEssenceSeekTheMoonstoneThreeRestoresTheHoundsAndTrackerTremain()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-25-seek-the-moonstone-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-25-seek-the-moonstone-iii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        XDocument xml = XDocument.Load(questPath);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("Epic - Seek the Moonstone C", definition.Name);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("a37f66ce-ba62-451b-af3e-4f9988abe8e6", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "a37f66ce-ba62-451b-af3e-4f9988abe8e6");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "100f1106-be67-4c61-85d3-159af8ae73bb");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "hibernia-essence-epic-20-seek-the-moonstone-ii");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "hibernia-essence-epic-20-criostoins-promise");
        QuestDirectorStep collar = Assert.Single(definition.Steps, step => step.Id == "give-the-collar-to-a-hound");
        Assert.Equal(1, collar.RequiredObjectives);
        Assert.Contains(collar.Objectives, objective => objective.Type == "deliver-item" && objective.Target == "a37f66ce-ba62-451b-af3e-4f9988abe8e6" && objective.ItemId == "hibernia_essence_epic_20_collar");
        Assert.Contains(collar.Objectives, objective => objective.Type == "deliver-item" && objective.Target == "100f1106-be67-4c61-85d3-159af8ae73bb" && objective.ItemId == "hibernia_essence_epic_20_collar");
        Assert.Equal(1, Assert.Single(definition.Steps, step => step.Id == "ask-the-hounds-about-the-moonstone").RequiredObjectives);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "the Moonstone" && objective.Target == "a37f66ce-ba62-451b-af3e-4f9988abe8e6");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "can do nothing" && objective.Target == "100f1106-be67-4c61-85d3-159af8ae73bb");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "52113f8a-d875-4450-a0f8-83d44cc16228");
        QuestDirectorStep tremain = Assert.Single(definition.Steps, step => step.Id == "defeat-tracker-tremain");
        Assert.Contains(tremain.NpcBehaviors.SelectMany(behavior => behavior.Events), @event => @event.Type == NpcDirectorEventType.Interact);
        Assert.Contains(tremain.NpcBehaviors.SelectMany(behavior => behavior.Events), @event => @event.Type == NpcDirectorEventType.Death);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "dad40bf7-c2d7-4ba7-ae41-6198620a7cab" && objective.Phrase == "enchanted scripts");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "dad40bf7-c2d7-4ba7-ae41-6198620a7cab" && objective.ItemId == "hibernia_essence_epic_25_enchanted_note");
        Assert.Equal(2300000, definition.Rewards.Experience);
        Assert.Equal(10000, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_274928" && reward.ClassName == "48");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_273674" && reward.ClassName == "45");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_25_master_enchanters_necklace" && reward.ClassName == "41");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_428293" && reward.ClassName == "49");
        Assert.Equal("dbe_956405", definition.Items.Single(item => item.Id == "hibernia_essence_epic_25_master_enchanters_necklace").TemplateId);
        Assert.Empty(xml.Descendants("stats"));
        Assert.Equal(1, xml.Descendants("give-item").Count(element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_25_enchanted_note"));
        Assert.Equal(2, xml.Descendants("remove-item").Count(element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_25_enchanted_note"));
        Assert.Equal(1, xml.Descendants("remove-item").Count(element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_20_collar"));
        Assert.Equal(1, objectives.Count(objective => objective.Type == "kill"));
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Target != "52113f8a-d875-4450-a0f8-83d44cc16228");
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say-to-player" or "say"), element => Assert.True(element.Value.Length >= 400, "NPCSay lines must be substantial."));
        Assert.All(xml.Descendants("whisper-npc"), element => Assert.True(((string?)element.Attribute("prompt"))?.Length >= 400, "Whisper prompts must be substantial."));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "dialogue" or "complete-quest"), element =>
            Assert.DoesNotContain("[", element.Value, StringComparison.Ordinal));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "dialogue" or "complete-quest"), element =>
            Assert.DoesNotContain("]", element.Value, StringComparison.Ordinal));
        foreach (XElement whisper in xml.Descendants("whisper-npc"))
        {
            string phrase = (string?)whisper.Attribute("phrase") ?? string.Empty;
            Assert.Contains($"[{phrase}]", (string?)whisper.Attribute("prompt") ?? string.Empty, StringComparison.Ordinal);
            XElement? step = whisper.Ancestors("step").FirstOrDefault();
            Assert.NotNull(step);
            Assert.Contains(step!.Descendants("on-whisper"), response => string.Equals((string?)response.Attribute("phrase"), phrase, StringComparison.Ordinal));
        }
        Regex clickablePhrase = new(@"\[([^\]]+)\]", RegexOptions.CultureInvariant);
        foreach (XElement dialogue in xml.Descendants("say-to-player").Concat(xml.Descendants("say")))
        {
            XElement? step = dialogue.Ancestors("step").FirstOrDefault();
            Assert.NotNull(step);
            string[] stepPhrases = step!.Descendants("whisper-npc").Select(element => (string?)element.Attribute("phrase") ?? string.Empty).ToArray();
            foreach (Match match in clickablePhrase.Matches(dialogue.Value))
                Assert.Contains(match.Groups[1].Value, stepPhrases);
        }
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Silvermine Mountains", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Innis Carthaig", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lough Gur", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ruined Tower", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Keeper Siofra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bran the Giant", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaEssenceSeekTheMoonstoneFourRestoresRoryAndTheRadiantMoonstone()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-30-seek-the-moonstone-iv.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-essence-epic-30-seek-the-moonstone-iv.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        XDocument xml = XDocument.Load(questPath);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        Assert.Empty(QuestDirectorEpicStructureValidator.Validate(xml.Root!).Where(issue => issue.Severity == QuestDirectorStructureSeverity.Error));

        Assert.Equal("24738032-094b-409d-aa75-d4b965c31b99", definition.StartNpcId);
        Assert.Equal("hibernia-essence-epic-40-ilisas-trade", definition.NextQuestId);
        foreach ((string classId, string trainerName, string trainerId, string stepId) in new[]
        {
            ("48", "Selia", "e3ddfd06-df60-49d7-89db-aed059867903", "meet-bard-trainer"),
            ("45", "Lasairiona", "8691201a-2941-4afe-a4a5-b391ba6a3870", "meet-champion-trainer"),
            ("41", "Anwar", "70a2771e-e66a-4b49-b6e9-bc96c0fc93bb", "meet-enchanter-trainer"),
            ("49", "Blathnaid", "24738032-094b-409d-aa75-d4b965c31b99", "meet-nightshade-trainer")
        })
        {
            QuestDirectorStep trainerStep = Assert.Single(definition.Steps, step => step.Id == stepId);
            Assert.Contains(trainerStep.Conditions, condition => condition.Type == "class" && condition.Value == classId);
            Assert.Contains(trainerName, trainerStep.Goal, StringComparison.Ordinal);
            Assert.Contains(trainerStep.Objectives, objective => objective.Type == "interact-npc" && objective.Target == trainerId);
        }
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "0e464505-384d-43d0-9fc0-0ee78b2fe7c7");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "0e464505-384d-43d0-9fc0-0ee78b2fe7c7" && objective.Phrase == "Fagan's Signet");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "0e464505-384d-43d0-9fc0-0ee78b2fe7c7" && objective.Phrase == "too powerful");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "437986ac-42e0-4f2d-8c66-1bf91b9569d9" && objective.Phrase == "found the unnamed one");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "437986ac-42e0-4f2d-8c66-1bf91b9569d9" && objective.ItemId == "hibernia_essence_epic_30_radiant_moonstone");
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("Hibernia", definition.Eligibility.Single(condition => condition.Type == "realm").Value);
        Assert.DoesNotContain(definition.Eligibility, condition => condition.Type == "has-item" && condition.Value == "dbe_225399");
        Assert.Contains(definition.Items, item => item.Name == "Radiant Moonstone");
        Assert.Equal("BT_Swiftscale_Mien835", definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_helm_of_honor").TemplateId);
        Assert.Equal(100, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_helm_of_honor").Stats.Quality);
        Assert.Equal(9, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_helm_of_honor").Stats.Bonus1);
        Assert.Equal(13, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_helm_of_honor").Stats.Bonus3Type);
        Assert.Equal(107, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_staff").Stats.DpsAf);
        Assert.Equal(41, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_staff").Stats.SpeedAbs);
        Assert.Equal(70, definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_fagans_staff").Stats.Bonus4Type);
        Assert.Equal("48", definition.Items.Single(item => item.Id == "hibernia_essence_epic_30_twilight_vest").Stats.AllowedClasses);
        QuestDirectorStep receiveMoonstone = Assert.Single(definition.Steps, step => step.Id == "receive-the-moonstone");
        Assert.Contains(receiveMoonstone.OnComplete, action => action.Type == "give-item" && action.Value == "hibernia_essence_epic_30_radiant_moonstone");
        Assert.Contains(receiveMoonstone.OnComplete, action => action.Type == "die-npc" && action.Target == "0e464505-384d-43d0-9fc0-0ee78b2fe7c7");
        Assert.True(definition.Rewards.Experience >= 16478656);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_30_twilight_vest" && reward.ClassName == "48");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_30_fagans_helm_of_honor" && reward.ClassName == "45");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_30_fagans_staff" && reward.ClassName == "41");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_essence_epic_30_fagans_gloves_of_poison" && reward.ClassName == "49");
        Assert.Single(xml.Descendants("give-item"), element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_30_radiant_moonstone");
        Assert.Equal(2, xml.Descendants("remove-item").Count(element => (string?)element.Attribute("itemId") == "hibernia_essence_epic_30_radiant_moonstone"));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say-to-player" or "say" or "dialogue"), element =>
            Assert.True(element.Value.Length >= 400, $"NPC dialogue was only {element.Value.Length} characters."));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"), element =>
        {
            Assert.DoesNotContain("[", element.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("]", element.Value, StringComparison.Ordinal);
        });
        foreach (XElement objective in xml.Descendants("whisper-npc"))
        {
            string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
            string target = (string?)objective.Attribute("npcId") ?? string.Empty;
            string prompt = (string?)objective.Attribute("prompt") ?? string.Empty;
            Assert.True(prompt.Length >= 400, $"Whisper prompt was only {prompt.Length} characters.");
            Assert.Contains($"[{phrase}]", prompt, StringComparison.Ordinal);
            Assert.Contains(xml.Descendants("on-whisper").Where(element =>
                    (string?)element.Attribute("phrase") == phrase &&
                    element.Ancestors("npc").FirstOrDefault()?.Attribute("npcId")?.Value == target)
                .SelectMany(element => element.Descendants("say-to-player")),
                element => element.Value.Length >= 400);
            Assert.Contains(xml.Descendants("say-to-player"), element => element.Value.Contains($"[{phrase}]", StringComparison.Ordinal));
        }
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Valley of Bri Leith", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Keeper Siofra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Danderpaw", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusDestructiveForcesRestoresWindailleAndTheAbandonedGrove()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-07-destructive-forces.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-07-destructive-forces.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("755b787d-73ce-4b38-86de-b2775642247e", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "c4e71392-ed9a-4d21-84da-77051908bffb" && npc.ClassName == "40");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e5cd7e09-9475-4519-a8ae-55de0a390648" && npc.ClassName == "44");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "7fd7c7ec-0a2a-441a-8b9f-b87ee6674016" && npc.ClassName == "50");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "755b787d-73ce-4b38-86de-b2775642247e" && npc.ClassName == "46");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "agree on this");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Phrase == "not safe to stay");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "2a009ade-a575-490d-aebc-2cfd95efced6");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "epic-hibernia-focus-fearg");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "epic-hibernia-focus-bas");
        QuestDirectorStep defeatWindaille = Assert.Single(definition.Steps, step => step.Id == "defeat-windaille");
        IReadOnlyList<NpcDirectorActionDefinition> windailleDeathActions = defeatWindaille.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .Where(@event => @event.Type == NpcDirectorEventType.Death)
            .SelectMany(@event => @event.Actions)
            .ToList();
        Assert.Contains(windailleDeathActions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-focus-fearg");
        Assert.DoesNotContain(windailleDeathActions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-focus-bas");
        QuestDirectorStep defeatFearg = Assert.Single(definition.Steps, step => step.Id == "defeat-fearg");
        Assert.Contains(defeatFearg.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions),
            action => action.Type == NpcDirectorActionType.Broadcast && action.Text.Contains("Bas waits", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(defeatFearg.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions),
            action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value.Contains("bas", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(windailleDeathActions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-focus-fearg" && action.Target == "event-player");
        QuestDirectorStep defeatBas = Assert.Single(definition.Steps, step => step.Id == "defeat-bas");
        QuestDirectorObjective defeatBasObjective = Assert.Single(defeatBas.Objectives);
        Assert.Equal("kill", defeatBasObjective.Type);
        Assert.Equal("epic-hibernia-focus-bas", defeatBasObjective.Target);
        // The Empyrean must be a fixed quest spawn, not a summon of Bas' death handler:
        // summons vanish on logout and only fixed placements are restored for the next step.
        Assert.DoesNotContain(defeatBas.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions),
            action => action.Type == NpcDirectorActionType.SpawnNpcDirector);
        QuestDirectorAction empyreanSpawn = Assert.Single(defeatBas.OnComplete, action => action.Type == "spawn-npc-director");
        Assert.Equal("epic-hibernia-focus-empyrean", empyreanSpawn.Target);
        Assert.NotNull(empyreanSpawn.Spawn);
        Assert.Equal((ushort)241, empyreanSpawn.Spawn!.RegionId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-hibernia-focus-empyrean" && objective.Phrase == "ancient groves");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.Phrase == "ancient groves");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.Phrase == "guarding the grove");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.ItemId == "hibernia_focus_epic_07_bas_gem");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_849498" && reward.ClassName == "40");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_209758" && reward.ClassName == "44");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_931759" && reward.ClassName == "50");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_688521" && reward.ClassName == "46");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Ardee", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Druim Ligen", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("between Ardee and Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Howth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nuada's Witness", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sapper", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EpicCombatConversationsDoNotRequireKillingTheSameNpcInOneStep()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        List<string> offenders = new();
        string epicRoot = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic");
        foreach (string path in Directory.EnumerateFiles(epicRoot, "*.quest.xml", SearchOption.AllDirectories))
        {
            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
            foreach (QuestDirectorStep step in definition.Steps)
            {
                HashSet<string> killTargets = step.Objectives
                    .Where(objective => objective.Type == "kill")
                    .Select(objective => objective.Target)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (QuestDirectorObjective objective in step.Objectives)
                    if ((objective.Type == "interact-npc" || objective.Type == "whisper-npc") && killTargets.Contains(objective.Target))
                        offenders.Add($"{definition.Id}/{step.Id}: {objective.Target}");
            }
        }

        Assert.True(offenders.Count == 0, $"Conversation and kill objectives for the same NPC must use separate steps:{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");
    }

    [Fact]
    public void HiberniaFocusConnlasWellRestoresTheEmpyreanFormulaRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-11-connla-s-well.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-11-connla-s-well.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("755b787d-73ce-4b38-86de-b2775642247e", definition.StartNpcId);
        (string TrainerId, string StepId)[] trainerBranches =
        {
            ("c4e71392-ed9a-4d21-84da-77051908bffb", "hear-the-tale-of-connlas-well"),
            ("e5cd7e09-9475-4519-a8ae-55de0a390648", "hear-the-tale-of-connlas-well-hero"),
            ("7fd7c7ec-0a2a-441a-8b9f-b87ee6674016", "hear-the-tale-of-connlas-well-ranger"),
            ("755b787d-73ce-4b38-86de-b2775642247e", "hear-the-tale-of-connlas-well-warden")
        };
        foreach ((string trainerId, string stepId) in trainerBranches)
            Assert.Contains(definition.Steps.Single(step => step.Id == stepId).Objectives, objective => objective.Type == "whisper-npc" && objective.Target == trainerId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "d44e0ec5-0615-4dfd-adb1-d9e2b72a7076" && objective.Phrase == "Caora at the well");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "1c1a183e-a263-4864-90d7-f3044104e63f" && objective.Phrase == "Caora east of the river");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "49864a6a-bee0-46d7-b8bd-ba8d67e90859");
        Assert.DoesNotContain(definition.InitialState, state => state.Key == "caora-defeated");
        foreach (string classId in new[] { "40", "46", "50" })
        {
            QuestDirectorStep caoraStep = Assert.Single(definition.Steps, step =>
                step.Id == $"find-caora-at-connlas-well-{(classId == "40" ? "eldritch" : classId == "46" ? "warden" : "ranger")}");
            QuestDirectorObjective caoraObjective = Assert.Single(caoraStep.Objectives);
            Assert.Equal("kill", caoraObjective.Type);
            Assert.Equal("49864a6a-bee0-46d7-b8bd-ba8d67e90859", caoraObjective.Target);
            Assert.DoesNotContain("Ardee", caoraStep.Goal, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Connla's Well", caoraStep.Goal, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(caoraStep.OnComplete, action => action.Type == "set-state" && action.Target == "caora-defeated");
        }
        Assert.DoesNotContain(definition.Steps, step => step.Id is "defeat-caora-eldritch" or "defeat-caora-warden" or "defeat-caora-ranger");
        Assert.Equal(3, objectives.Count(objective => objective.Type == "kill" && objective.Target == "49864a6a-bee0-46d7-b8bd-ba8d67e90859"));
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "755b787d-73ce-4b38-86de-b2775642247e" && objective.Phrase == "Connla's Well");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4" && objective.Phrase == "famed Caora");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4" && objective.Phrase == "interested in hearing");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4" && objective.Phrase == "powder to take to Caille");
        QuestDirectorStep acceptPowder = Assert.Single(definition.Steps, step => step.Id == "accept-the-powder");
        Assert.Contains(acceptPowder.OnComplete, action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_11_powder" && action.Amount == 1);
        Assert.DoesNotContain("Moonstone Camp", $"{acceptPowder.Title} {acceptPowder.Description} {acceptPowder.Goal} {string.Join(" ", acceptPowder.Objectives.Select(objective => objective.Prompt))}", StringComparison.OrdinalIgnoreCase);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "109f2fb1-67ee-40f9-8f9f-5042be973567" && objective.Phrase == "the powder");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "109f2fb1-67ee-40f9-8f9f-5042be973567" && objective.ItemId == "hibernia_focus_epic_11_powder");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "391f642e-4790-47e6-91be-6b7f5a01fda4" && objective.Phrase == "a long journey");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "391f642e-4790-47e6-91be-6b7f5a01fda4" && objective.ItemId == "hibernia_focus_epic_11_empyrean_formula");
        Assert.True(definition.Rewards.Experience >= 41778);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_eldritch_charm" && reward.ClassName == "40");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_eldritch_staff_of_inner_power" && reward.ClassName == "40" && reward.Choice);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_hero_charm" && reward.ClassName == "44");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "Protector's_Cloak" && reward.ClassName == "44" && reward.Choice);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_ranger_charm" && reward.ClassName == "50");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_ranger_jewel_of_speed" && reward.ClassName == "50" && reward.Choice);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_warden_charm" && reward.ClassName == "46");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_11_warden_gloves_of_agility" && reward.ClassName == "46" && reward.Choice);
        Assert.Equal(8, definition.Rewards.Items.Count(reward => reward.Choice));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Caille", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Viola", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Herbalist Etain", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Ardee", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Morty", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Challenge Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusConnlasWellCreditsCaoraKillFromTheWellStep()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-11-connla-s-well.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-11-connla-s-well.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "46");

        runtime.ApplyObjectiveSignal(new("whisper-npc", "755b787d-73ce-4b38-86de-b2775642247e", Phrase: "Connla's Well"));
        runtime.ApplyObjectiveSignal(new("whisper-npc", "d44e0ec5-0615-4dfd-adb1-d9e2b72a7076", Phrase: "Caora at the well"));

        Assert.Equal("find-caora-at-connlas-well-warden", runtime.CurrentStepId);
        QuestDirectorObjective activeObjective = Assert.Single(runtime.CurrentStep.Objectives);
        Assert.Equal("kill", activeObjective.Type);
        Assert.Equal("49864a6a-bee0-46d7-b8bd-ba8d67e90859", activeObjective.Target);

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("kill", "49864a6a-bee0-46d7-b8bd-ba8d67e90859"));

        Assert.True(result.Matched);
        Assert.True(result.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void HiberniaFocusStolenOreOneRestoresCucugarsOreRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-15-stolen-ore-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-15-stolen-ore-i.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("7fd7c7ec-0a2a-441a-8b9f-b87ee6674016", definition.StartNpcId);
        Assert.Equal(4, definition.OfferNpcs.Count);
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b");
        Assert.DoesNotContain(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b" && objective.Phrase == "the road to Cucugar");
        string[] trainerBranches = { "receive-the-trainers-charge", "receive-the-trainers-charge-hero", "receive-the-trainers-charge-ranger", "receive-the-trainers-charge-warden" };
        Assert.All(trainerBranches, stepId => Assert.NotEmpty(definition.Steps.Single(step => step.Id == stepId).NpcBehaviors));
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "e02ae154-f454-4057-8236-abedac0df3a6");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b" && objective.ItemId == "hibernia_focus_epic_15_ore_sample");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "ad7cac42-4af5-4ed4-a24d-ea78f9240d65" && objective.ItemId == "hibernia_focus_epic_15_ore_sample");
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Empty(definition.Rewards.Items);
        Assert.Equal(4, definition.Steps.Count(step => step.Id.StartsWith("show-proinnsias-the-ore-", StringComparison.Ordinal)));
        Assert.Contains(definition.Steps.Single(step => step.Id == "show-proinnsias-the-ore-eldritch").OnComplete,
            action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_15_ore_necklace");
        Assert.Contains(definition.Steps.Single(step => step.Id == "show-proinnsias-the-ore-hero").OnComplete,
            action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_15_stolen_ore_i_usable_44");
        Assert.Contains(definition.Steps.Single(step => step.Id == "show-proinnsias-the-ore-ranger").OnComplete,
            action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_15_ore_ring");
        Assert.Contains(definition.Steps.Single(step => step.Id == "show-proinnsias-the-ore-warden").OnComplete,
            action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_15_silver_threaded_forest_cloak");
        QuestDirectorItemStats bowStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_15_stolen_ore_i_usable_44").Stats!;
        Assert.Equal(63, bowStats.DpsAf);
        Assert.Equal(42, bowStats.SpeedAbs);
        Assert.Equal(9, bowStats.Bonus1);
        Assert.Equal(10, bowStats.Bonus2);
        Assert.Equal(17, bowStats.Level);
        Assert.Equal(570, Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_15_stolen_ore_i_usable_44").Model);
        QuestDirectorItemStats necklaceStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_15_ore_necklace").Stats!;
        Assert.Equal(17, necklaceStats.Level);
        Assert.Equal(2, necklaceStats.Bonus1);
        Assert.Equal(7, necklaceStats.Bonus2);
        Assert.Equal(20, necklaceStats.Bonus3);
        QuestDirectorItemStats ringStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_15_ore_ring").Stats!;
        Assert.Equal(2, ringStats.Bonus1);
        Assert.Equal(7, ringStats.Bonus2);
        Assert.Equal(7, ringStats.Bonus3);
        Assert.Equal(17, ringStats.Level);
        QuestDirectorItemStats cloakStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_15_silver_threaded_forest_cloak").Stats!;
        Assert.Equal(7, cloakStats.Bonus1);
        Assert.Equal(7, cloakStats.Bonus2);
        Assert.Equal(7, cloakStats.Bonus3);
        Assert.Equal(16, cloakStats.Level);
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        string npcDialogue = string.Join(" ", definition.Steps
            .SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Select(action => action.Text));
        Assert.Contains("water badgers", npcDialogue, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hill hounds", npcDialogue, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("east-northeast", npcDialogue, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Howth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Boglach", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Oath-Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusStolenOreTwoRestoresDeraAndSlevinsMaterialCircuit()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-20-stolen-ore-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-20-stolen-ore-ii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("ad7cac42-4af5-4ed4-a24d-ea78f9240d65", definition.StartNpcId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "ad7cac42-4af5-4ed4-a24d-ea78f9240d65" && objective.Phrase == "these materials");
        QuestDirectorStep arrow = Assert.Single(definition.Steps, step => step.Id == "recover-the-silver-tipped-arrow");
        Assert.Equal(26, arrow.Objectives.Count);
        Assert.Equal(1, arrow.RequiredObjectives);
        Assert.All(arrow.Objectives, objective => Assert.Equal("id", objective.Match));
        QuestDirectorStep pelt = Assert.Single(definition.Steps, step => step.Id == "take-a-hill-hound-pelt");
        Assert.Equal(32, pelt.Objectives.Count);
        Assert.Equal(1, pelt.RequiredObjectives);
        Assert.All(pelt.Objectives, objective => Assert.Equal("id", objective.Match));
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Match == "name");
        QuestDirectorStep skin = Assert.Single(definition.Steps, step => step.Id == "take-a-sea-folk-skin");
        Assert.Equal(1, skin.RequiredObjectives);
        Assert.Equal(78, skin.Objectives.Count);
        Assert.All(skin.Objectives, objective => Assert.Equal("id", objective.Match));
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4");
        Assert.DoesNotContain(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "8e1085bb-9b14-4bb4-986f-ee349cd75df4" && objective.ItemId == "hibernia_focus_epic_20_sea_skin");
        Assert.Equal(3, objectives.Count(objective => objective.Type == "deliver-item" && objective.Target == "ad7cac42-4af5-4ed4-a24d-ea78f9240d65"));
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_20_stolen_ore_ii_usable_40" && reward.ClassName == "40");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_20_stolen_ore_ii_usable_50" && reward.ClassName == "50");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_20_stolen_ore_ii_usable_44" && reward.ClassName == "44");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_20_stolen_ore_ii_usable_46" && reward.ClassName == "46");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Silvermine Mountains", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connla", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Slevin", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("powder", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("merrow", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Kaen Kedger", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nuada's Witness", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusStolenOreTwoDirectsPlayersToSlevinInShannonEstuary()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-20-stolen-ore-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-20-stolen-ore-ii.quest.xml"));
        string npcDialogue = string.Join(" ", definition.Steps
            .SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Select(action => action.Text));

        Assert.Contains("travel to Shannon Estuary and seek Slevin at his tower there", npcDialogue, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Slevin, the merchant at the tower on the road to Innis Carthaig", npcDialogue, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusNuadasSilverOneRestoresBransDividedMapBetrayal()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-25-secret-of-nuada-s-silver-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-25-secret-of-nuada-s-silver-i.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6", definition.StartNpcId);
        Assert.Equal("hibernia-focus-epic-30-secret-of-nuada-s-silver-ii", definition.NextQuestId);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6" && objective.Phrase == "geas");
        QuestDirectorStep irewoods = Assert.Single(definition.Steps, step => step.Id == "gather-four-irewood-saps");
        Assert.Single(irewoods.Objectives);
        Assert.Equal(1, irewoods.RequiredObjectives);
        QuestDirectorObjective youngIrewood = Assert.Single(irewoods.Objectives);
        Assert.Equal("kill", youngIrewood.Type);
        Assert.Equal("young irewood", youngIrewood.Target);
        Assert.Equal("name", youngIrewood.Match);
        Assert.Equal(4, youngIrewood.Count);
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "f228e1de-a055-4ea4-9102-911ddb465f93" && objective.ItemId == "hibernia_focus_epic_25_irewood_sap" && objective.Count == 4);
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6" && objective.ItemId == "hibernia_focus_epic_25_irewood_ale");
        QuestDirectorStep branAle = Assert.Single(definition.Steps, step => step.Id == "give-bran-the-ale");
        Assert.Contains(branAle.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.Emote && action.Value == "Cry");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "ad7cac42-4af5-4ed4-a24d-ea78f9240d65" && objective.ItemId == "hibernia_focus_epic_25_first_map_half");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "9e0c36f8-695b-4638-a9c3-b352fb75273f" && objective.ItemId == "hibernia_focus_epic_25_first_map_half");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "79852723-5344-4b1f-89d3-22cd5227c53d" && objective.ItemId == "hibernia_focus_epic_25_second_map_half");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b" && objective.Phrase == "There's an enchantment that guards the entrance and I know where Nuada's Silver Wrist is");
        Assert.Equal(5000000, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_25_runic_woven_cap" && reward.ClassName == "40");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_25_forest_walkers_vest" && reward.ClassName == "46");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_25_charred_scale_hauberk" && reward.ClassName == "44");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_25_archers_sleeves" && reward.ClassName == "50");
        QuestDirectorItemStats capStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_25_runic_woven_cap").Stats!;
        Assert.Equal(826, Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_25_runic_woven_cap").Model);
        Assert.Equal(15, capStats.SpeedAbs);
        Assert.Equal(4, capStats.Bonus4);
        Assert.Equal(196, capStats.Bonus4Type);
        Assert.Equal(29, capStats.Utility);
        Assert.Equal("40", capStats.AllowedClasses);
        QuestDirectorItemStats vestStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_25_forest_walkers_vest").Stats!;
        Assert.Equal(9, vestStats.Bonus3);
        Assert.Equal(7, vestStats.Bonus3Type);
        Assert.Equal("46", vestStats.AllowedClasses);
        QuestDirectorItemStats hauberkStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_25_charred_scale_hauberk").Stats!;
        Assert.Equal(15, hauberkStats.Bonus4Type);
        Assert.Equal("44", hauberkStats.AllowedClasses);
        QuestDirectorItemStats sleevesStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_25_archers_sleeves").Stats!;
        Assert.Equal(19, sleevesStats.SpeedAbs);
        Assert.Equal("50", sleevesStats.AllowedClasses);
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_irewood_sap"));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_irewood_ale"));
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_first_map_half"));
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_second_map_half"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_irewood_sap"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_irewood_ale"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_first_map_half"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_25_second_map_half"));
        string[] npcDialogue = definition.Steps
            .SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Where(action => action.Type == NpcDirectorActionType.SayToPlayer)
            .Select(action => action.Text)
            .ToArray();
        Assert.Equal(15, npcDialogue.Length);
        Assert.All(npcDialogue, text => Assert.True(text.Length >= 400, $"NPC dialogue was only {text.Length} characters."));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Cliffs of Moher", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connacht", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connla", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Valley of Bri Leith", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Howth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Innis Carthaig", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("standing stones", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sargoth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Consecrated Ward", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusNuadasSilverTwoRestoresTheGuardianBraceletCircuit()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-30-secret-of-nuada-s-silver-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = directory!.FullName;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-30-secret-of-nuada-s-silver-ii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("4313692f-df05-46a7-a3a7-b9d777d8403b", definition.StartNpcId);
        Assert.Equal("hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr", definition.NextQuestId);
        Assert.Equal(30, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("Talk with Chief Proinnsias about where the Guardian waits.", definition.Steps.Single(step => step.Id == "learn-the-guardians-road").Goal);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b" && objective.Phrase == "where the Guardian waits");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "epic-hibernia-focus-guardian");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "4313692f-df05-46a7-a3a7-b9d777d8403b" && objective.ItemId == "hibernia_focus_epic_30_silver_bracelet");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "ad7cac42-4af5-4ed4-a24d-ea78f9240d65" && objective.ItemId == "hibernia_focus_epic_30_silver_bracelet");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "e2396a2e-7841-4f39-9b5a-13d5d93af84f" && objective.ItemId == "hibernia_focus_epic_30_silver_bracelet");
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_30_secret_of_nuada_s_silver_ii_usable_44" && reward.ClassName == "44");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_30_silvered_recurve_bow" && reward.ClassName == "50");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_30_silvered_shield" && reward.ClassName == "46");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_focus_epic_30_silvered_staff" && reward.ClassName == "40");
        Assert.Contains(definition.Items, item => item.Id == "hibernia_focus_epic_30_secret_of_nuada_s_silver_ii_usable_44" && item.TemplateId == "Adroit Cailiocht Gauntlets");
        Assert.Contains(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_recurve_bow" && item.TemplateId == "runewood_great_recurve_bow");
        Assert.Contains(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_shield" && item.TemplateId == "Petrified_Wizened_Oak_Shield");
        Assert.Contains(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_staff" && item.TemplateId == "Grasping_Vine_Staff");
        QuestDirectorItemStats gauntletStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_30_secret_of_nuada_s_silver_ii_usable_44").Stats!;
        Assert.Equal(64, gauntletStats.DpsAf);
        Assert.Equal(27, gauntletStats.SpeedAbs);
        Assert.Equal(3, gauntletStats.Bonus1);
        Assert.Equal(40, gauntletStats.Bonus1Type);
        Assert.Equal(13, gauntletStats.Bonus2);
        Assert.Equal(1, gauntletStats.Bonus2Type);
        Assert.Equal("44", gauntletStats.AllowedClasses);
        QuestDirectorItemStats bowStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_recurve_bow").Stats!;
        Assert.Equal(105, bowStats.DpsAf);
        Assert.Equal(48, bowStats.SpeedAbs);
        Assert.Equal(13, bowStats.Bonus2);
        Assert.Equal(13, bowStats.Bonus3);
        Assert.Equal("50", bowStats.AllowedClasses);
        QuestDirectorItemStats shieldStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_shield").Stats!;
        Assert.Equal(9, shieldStats.Bonus1);
        Assert.Equal(9, shieldStats.Bonus2);
        Assert.Equal(8, shieldStats.Bonus3);
        Assert.Equal(17, shieldStats.Bonus3Type);
        Assert.Equal("46", shieldStats.AllowedClasses);
        QuestDirectorItemStats staffStats = Assert.Single(definition.Items, item => item.Id == "hibernia_focus_epic_30_silvered_staff").Stats!;
        Assert.Equal(24, staffStats.Bonus1);
        Assert.Equal(5, staffStats.Bonus1Type);
        Assert.Equal(26, staffStats.Bonus2);
        Assert.Equal(134, staffStats.Bonus2Type);
        Assert.Equal(32, staffStats.Bonus3);
        Assert.Equal(133, staffStats.Bonus3Type);
        Assert.Equal("40", staffStats.AllowedClasses);
        Assert.Equal(3, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_30_silver_bracelet"));
        Assert.Equal(1, definition.OnAbandon.Count(action => action.Type == "remove-item" && action.Value == "hibernia_focus_epic_30_silver_bracelet"));
        Assert.Equal(3, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == "hibernia_focus_epic_30_silver_bracelet"));
        QuestDirectorObjective whisper = Assert.Single(objectives, objective => objective.Type == "whisper-npc");
        Assert.Contains("[where the Guardian waits]", whisper.Prompt, StringComparison.Ordinal);
        Assert.True(whisper.Prompt.Length >= 400);
        string[] npcDialogue = definition.Steps
            .SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Where(action => action.Type == NpcDirectorActionType.SayToPlayer)
            .Select(action => action.Text)
            .ToArray();
        Assert.NotEmpty(npcDialogue);
        Assert.All(npcDialogue, text => Assert.True(text.Length >= 400, $"NPC dialogue was only {text.Length} characters."));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("hills southeast of Howth", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("deamhan creig", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alp luachra", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Emain Macha", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nuada's Witness", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyEnchantingWillowRestoresCiarAndLucansDeception()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-07-enchanting-willow.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string root = directory!.FullName;

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-07-enchanting-willow.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-11-wug-s-jug", definition.NextQuestId);
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e0f0ed38-0021-433f-b4ec-c8c7ab995b64" && npc.ClassName == "43");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "803bcbe4-3b3a-416e-b841-bdd12d1adbc0" && npc.ClassName == "47");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "6fe3d1de-4c0d-4b4d-a160-2fd0386a5959" && npc.ClassName == "42");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "3d0d3cb1-e2b4-4dcf-a008-62c04c1d48fd" && npc.ClassName == "55");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "13b9edcf-cc38-4948-a99e-3d9a42882bc6" && npc.ClassName == "56");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "f2a4ea82-abf2-41d4-8a6c-7eb572f2d2b8");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "dc9cba7d-b5c8-43d1-b2f8-f3fd67bf60f7");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "f2a4ea82-abf2-41d4-8a6c-7eb572f2d2b8");
        QuestDirectorStep confrontation = Assert.Single(definition.Steps, step => step.Id == "make-ciar-reveal-herself");
        Assert.Contains(confrontation.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action =>
            action.Type == NpcDirectorActionType.StartAttack && action.ResetAtTether);
        QuestDirectorStep defeatCiar = Assert.Single(definition.Steps, step => step.Id == "defeat-ciar");
        Assert.Contains(defeatCiar.OnComplete, action => action.Type == "give-item" && action.Value == "hibernia_harmony_epic_07_live_willow_branch");
        Assert.Contains(defeatCiar.OnComplete, action => action.Type == "start-quest" && action.Target == "hibernia-harmony-epic-07-dying-favor");
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_swordsmans_belt" && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_jewel_of_the_forest" && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_jewel_of_the_forest" && reward.Choice);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_nature_totem" && reward.ClassName == "47" && reward.Choice);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_stone_loop_mentalist" && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_pretty_pebble_ring" && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_07_enchanting_willow_usable_56" && reward.ClassName == "56");
        Assert.Contains(definition.Items, item => item.Id == "hibernia_harmony_epic_07_stone_loop_mentalist" && item.TemplateId == "ld_mystical_metal_band");
        string npcDialogue = string.Join(" ", definition.Steps
            .SelectMany(step => step.NpcBehaviors)
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Where(action => action.Type == NpcDirectorActionType.SayToPlayer)
            .Select(action => action.Text));
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))} {npcDialogue}";
        Assert.Contains("Mag Mell", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connacht", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Ardee", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shannon Estuary", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Connla", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Niamh", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Challenge Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cluricaun Trip", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);

        string subquestPath = Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "subquests", "hibernia-harmony-epic-07-dying-favor.quest.xml");
        QuestDirectorDefinition dyingFavor = QuestDirectorXmlLoader.LoadFile(subquestPath);
        Assert.Contains(dyingFavor.Steps.SelectMany(step => step.Objectives), objective =>
            objective.Type == "deliver-item" && objective.Target == "6eed4b68-a4fb-4903-930c-8ff39c985a77" && objective.ItemId == "hibernia_harmony_epic_07_live_willow_branch");
        Assert.Equal(1290, dyingFavor.Rewards.Experience);
        Assert.Contains(dyingFavor.Eligibility, condition => condition.Type == "has-item" && condition.Value == "hibernia_harmony_epic_07_live_willow_branch");
        string dyingFavorText = $"{dyingFavor.Story} {dyingFavor.Summary} {string.Join(" ", dyingFavor.Steps.Select(step => step.Description))}";
        Assert.Contains("Ardee", dyingFavorText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shannon Estuary", dyingFavorText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyWugsJugRestoresTheLuckyFootBargain()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-11-wug-s-jug.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = directory!.FullName;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-11-wug-s-jug.quest.xml"));
        NpcDirectorDefinition wug = NpcDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-harmony-wug.npc.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-15-cad-goddeau-i", definition.NextQuestId);
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "7889471d-a778-4194-b93e-a2c1b1a73fc6");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-hibernia-harmony-wug");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "badger" && objective.Match == "name");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "epic-hibernia-harmony-wug" && objective.ItemId == "hibernia_harmony_epic_11_lucky_rabbits_foot");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "7889471d-a778-4194-b93e-a2c1b1a73fc6" && objective.ItemId == "hibernia_harmony_epic_11_clay_jug");
        Assert.True(definition.Rewards.Experience >= 30000);
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_11_gloves_sure_grip" && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_11_idol_nature" && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_11_mentalist_charm" && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_11_cap_summer_brilliance" && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_11_cap_winter_solitude" && reward.ClassName == "56");
        Assert.Equal("Wug", wug.Name);
        Assert.Equal((ushort)241, wug.Spawn.RegionId);
        Assert.Equal(338800, wug.Spawn.X);
        Assert.Equal(538960, wug.Spawn.Y);
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Tir na mBeo", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Anrai", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Niamh", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Oath-Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Silvermine Mountains", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded Isles", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyCadGoddeauOneRestoresTheOriginalReawakening()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-15-cad-goddeau-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = directory!.FullName;
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-15-cad-goddeau-i.quest.xml"));
        NpcDirectorDefinition oldHermit = NpcDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-harmony-old-hermit-lough-gur.npc.xml"));
        NpcDirectorDefinition blademaster = NpcDirectorXmlLoader.LoadFile(Path.Combine(root, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-harmony-blademaster-lough-gur.npc.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-20-cad-goddeau-ii", definition.NextQuestId);
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "6eed4b68-a4fb-4903-930c-8ff39c985a77" && objective.Phrase == "Cad Goddeau");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "6eed4b68-a4fb-4903-930c-8ff39c985a77" && objective.Phrase == "began");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "6eed4b68-a4fb-4903-930c-8ff39c985a77" && objective.Phrase == "name");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "bb42d748-c373-462e-935d-cb736842af08" && objective.ItemId == "hibernia_harmony_epic_15_druid_plant");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "bb42d748-c373-462e-935d-cb736842af08" && objective.Phrase == "the Old Hermit's reawakening");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "96d93034-1717-4e8b-9997-e5316f4c4a67" && objective.Phrase == "Tale of Handreas");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "96d93034-1717-4e8b-9997-e5316f4c4a67" && objective.Phrase == "always there");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "a7bfb7b6-21dd-4216-b88b-d38104968b4b");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "528dc314-1f20-4a88-bf77-d20332ad4362" && objective.ItemId == "hibernia_harmony_epic_15_hermits_key");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "528dc314-1f20-4a88-bf77-d20332ad4362" && objective.Phrase == "fulfill the vows");
        Assert.Equal(2, objectives.Count(objective => objective.Type == "deliver-item" && objective.ItemId == "hibernia_harmony_epic_15_druid_plant"));
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_15_boots_deft_strider" && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_15_ring_nature_affinity" && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_15_necklace_energy_moon" && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_15_band_woven_grass" && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_15_cad_goddeau_i_usable_56" && reward.ClassName == "56");
        Assert.Equal("Old Hermit", oldHermit.Name);
        Assert.Equal("528dc314-1f20-4a88-bf77-d20332ad4362", oldHermit.Id);
        Assert.Equal((ushort)241, oldHermit.Spawn.RegionId);
        Assert.Equal(410459, oldHermit.Spawn.X);
        Assert.Equal(537987, oldHermit.Spawn.Y);
        Assert.Equal("e4326bc4-301c-43fa-8bf7-960016d40bc5", oldHermit.EquipmentTemplateID);
        Assert.Equal("Blademaster", blademaster.Name);
        Assert.Equal(411132, blademaster.Spawn.X);
        Assert.Equal(538050, blademaster.Spawn.Y);
        Assert.False(blademaster.Passive);
        Assert.Equal(0, blademaster.AggroLevel);
        Assert.Equal(0, blademaster.AggroRange);
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.Contains("Battle of the Trees", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connla", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ardee", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Chief Neasan", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Harper Brac", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Valley of Bri Leith", playerText, StringComparison.OrdinalIgnoreCase);
        string sourceText = File.ReadAllText(Path.Combine(root, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-15-cad-goddeau-i.quest.xml"));
        Assert.Contains("At level 20, find Druid Harkin", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Chieftain Ultan", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Saorla", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaFocusLevel45UnnaturalPowersDirectsPlayersToTorranceNearConnla()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-45-unnatural-powers-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-focus-epic-45-unnatural-powers-ii.quest.xml"));
        QuestDirectorStep torranceStep = Assert.Single(definition.Steps, step => step.Id == "01-torrance");
        Assert.Contains("Shannon Estuary", torranceStep.Description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ardee", torranceStep.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyCadGoddeauTwoRestoresHarkinAndCallough()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-20-cad-goddeau-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-20-cad-goddeau-ii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("c0982b15-d36d-442a-b3bc-da853a66ef59", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-25-cad-goddeau-iii", definition.NextQuestId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "c0982b15-d36d-442a-b3bc-da853a66ef59" && objective.Phrase == "the Old Hermit has awakened");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "8ef76f03-3635-4be4-97dc-2a9bd378e7e9" && objective.ItemId == "hibernia_harmony_epic_20_parched_scroll");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8ef76f03-3635-4be4-97dc-2a9bd378e7e9" && objective.Phrase == "some other");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8ef76f03-3635-4be4-97dc-2a9bd378e7e9" && objective.Phrase == "druid fought druid");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "8ef76f03-3635-4be4-97dc-2a9bd378e7e9" && objective.Phrase == "path of Cad Goddeau");
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill");
        Assert.True(definition.Rewards.Experience >= 6242307);
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-money" && action.Amount == 1000);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_20_cad_goddeau_ii_usable_43" && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_20_green_vine_necklace" && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_20_cad_goddeau_ii_usable_42" && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_20_light_gorse_robe" && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_20_light_heather_robe" && reward.ClassName == "56");
        string sourceText = File.ReadAllText(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-20-cad-goddeau-ii.quest.xml"));
        Assert.Contains("At level 25, find Cathbad beside the fire in Howth", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Tell him I walk the path of Cad Goddeau", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bas' Jewel", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Consecrated Ward", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Root-Thief Eochu", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Saorla", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyCadGoddeauThreeRestoresBasJewelVisionAndArmbandTrail()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-25-cad-goddeau-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-25-cad-goddeau-iii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        var actions = definition.Steps.SelectMany(step => step.NpcBehaviors).SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions).ToList();
        var completionActions = definition.Steps.SelectMany(step => step.OnComplete).ToList();

        Assert.Equal("cd649779-60b3-4e99-bb69-4fd66ded19be", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-30-cad-goddeau-iv", definition.NextQuestId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.Phrase == "I walk the path of Cad Goddeau");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.Phrase == "I need Bas' Jewel");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "528dc314-1f20-4a88-bf77-d20332ad4362" && objective.ItemId == "hibernia_harmony_epic_25_bas_jewel");
        Assert.Contains(actions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-harmony-druid-spirit");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "epic-hibernia-harmony-druid-spirit");
        Assert.DoesNotContain(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "f4e5729b-3d9c-489a-a25c-ad24ada3ace6" && objective.Phrase == "Riocard");
        Assert.Contains(completionActions, action => action.Type == "complete-quest");
        Assert.DoesNotContain(completionActions, action => action.Type == "remove-item" && action.Value == "hibernia_harmony_epic_25_decorative_armband");
        Assert.True(definition.Rewards.Experience >= 18578295);
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_25_scarred_vest" && reward.Choice && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_25_earthen_scale_gloves" && reward.Choice && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_25_staff_mental_domination" && reward.Choice && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_25_staff_natural_tendencies" && reward.Choice && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_25_master_valewalkers_necklace" && reward.Choice && reward.ClassName == "56");
        string sourceText = File.ReadAllText(path);
        Assert.Contains("Chief Neasan", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Merle the Old", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Moon Lake", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("At level 30", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Saorla", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("azure idolater", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Valley of Bri Leith", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyCadGoddeauFourRestoresRiocardAndReturnsBasJewelInValleyOfBriLeith()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-30-cad-goddeau-iv.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-30-cad-goddeau-iv.quest.xml");
        string riocardPath = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-harmony-riocard-connacht.npc.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        var actions = definition.Steps.SelectMany(step => step.NpcBehaviors).SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions).ToList();
        XDocument riocard = XDocument.Load(riocardPath);
        XElement spawn = Assert.Single(riocard.Descendants("spawn"));
        XElement riocardBehavior = Assert.Single(riocard.Descendants("behaviors").Elements());

        Assert.Equal("f4e5729b-3d9c-489a-a25c-ad24ada3ace6", definition.StartNpcId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "f4e5729b-3d9c-489a-a25c-ad24ada3ace6" && objective.Phrase == "Riocard");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "9cf7df67-0d7f-467a-8699-0d4efc2975b4");
        Assert.DoesNotContain(objectives, objective => objective.Type == "kill" && objective.Target == "epic-hibernia-harmony-riocard-druid-guard");
        Assert.Contains(actions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-harmony-riocard-druid-guard");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "528dc314-1f20-4a88-bf77-d20332ad4362" && objective.ItemId == "hibernia_harmony_epic_25_bas_jewel");
        Assert.Equal("241", spawn.Attribute("regionId")?.Value);
        Assert.Equal("403239", spawn.Attribute("x")?.Value);
        Assert.Equal("500324", spawn.Attribute("y")?.Value);
        Assert.Equal("3c5ec734-5cf2-482f-a724-67e609b6a624", riocard.Root?.Element("equiptemplate")?.Attribute("id")?.Value);
        Assert.Equal("aggressive", riocardBehavior.Name.LocalName);
        Assert.Equal("0", riocardBehavior.Attribute("aggroLevel")?.Value);
        Assert.Equal("0", riocardBehavior.Attribute("aggroRange")?.Value);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "f4e5729b-3d9c-489a-a25c-ad24ada3ace6" && objective.Phrase == "I walk the path of Cad Goddeau");
        Assert.True(definition.Rewards.Experience >= 157286400);
        Assert.True(definition.Rewards.Money > 0);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_30_resonant_gauntlets" && reward.Choice && reward.ClassName == "43");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_30_jagged_shield" && reward.Choice && reward.ClassName == "47");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_30_mindlords_crested_cap" && reward.Choice && reward.ClassName == "42");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_30_cap_autumnal_splendor" && reward.Choice && reward.ClassName == "55");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "hibernia_harmony_epic_30_cap_spring_awakenings" && reward.Choice && reward.ClassName == "56");
        string sourceText = File.ReadAllText(questPath);
        Assert.Contains("Another fool who walks the path of Cad Goddeau", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("At level 35", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("9cf7df67-0d7f-467a-8699-0d4efc2975b4", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Poet Saorla", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alp luachra", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Valley of Bri Leith", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyMorvensReturnRestoresArchivedSholtoAndHeirRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-40-morvens-return.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-40-morvens-return.quest.xml");
        string summonedLucanPath = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc", "epic", "encounters", "epic-hibernia-harmony-lucan-summoned.npc.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        string sourceText = File.ReadAllText(path);
        NpcDirectorDefinition summonedLucan = NpcDirectorXmlLoader.LoadFile(summonedLucanPath);

        Assert.Equal("epic-hibernia-harmony-harkin", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-43-last-heir-i", definition.NextQuestId);
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "8172bbb5-6b13-42b8-addd-85241983876d");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "100031204");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "6b05774f-9aaa-4d45-9abf-0f6b6541c913");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "6c10366b-334a-405e-8844-660002997cf1");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "778a547e-7a36-459a-890c-6b6618adeb88");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "cd649779-60b3-4e99-bb69-4fd66ded19be" && objective.ItemId == "harm40morven");
        QuestDirectorStep summonStep = Assert.Single(definition.Steps, step => step.Id == "05-enchantress");
        NpcDirectorActionDefinition lucanSummon = Assert.Single(summonStep.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action =>
            action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-hibernia-harmony-lucan-summoned");
        Assert.Equal(0, lucanSummon.SecondaryNumber);
        Assert.Equal((ushort)241, lucanSummon.Spawn!.RegionId);
        Assert.Equal(296638, lucanSummon.Spawn.X);
        Assert.Equal(453457, lucanSummon.Spawn.Y);
        Assert.Equal(7141, lucanSummon.Spawn.Z);
        QuestDirectorStep lucanStep = Assert.Single(definition.Steps, step => step.Id == "06-lucan");
        Assert.Contains(lucanStep.Objectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-hibernia-harmony-lucan-summoned");
        Assert.Contains(lucanStep.OnComplete, action => action.Type == "despawn-summons" && action.Target == "f228e1de-a055-4ea4-9102-911ddb465f93");
        Assert.Equal("Lucan", summonedLucan.Name);
        Assert.Equal((ushort)307, summonedLucan.Model);
        Assert.Equal((byte)7, summonedLucan.Level);
        Assert.Null(summonedLucan.Spawn);
        Assert.True(summonedLucan.Passive);
        string[] narrativeStepIds = { "01-harkin", "02-cathbad", "03-sholto", "05-enchantress", "06-lucan", "10-heads", "12-cathbad" };
        foreach (string narrativeStepId in narrativeStepIds)
        {
            QuestDirectorStep narrativeStep = Assert.Single(definition.Steps, step => step.Id == narrativeStepId);
            Assert.Contains(narrativeStep.NpcBehaviors
                .SelectMany(behavior => behavior.Events)
                .SelectMany(@event => @event.Actions), action =>
                action.Type == NpcDirectorActionType.SayToPlayer && action.Text.Length >= 400);
        }
        QuestDirectorStep headsStep = Assert.Single(definition.Steps, step => step.Id == "10-heads");
        Assert.Equal(3, headsStep.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Count(action => action.Type == NpcDirectorActionType.SayToPlayer));
        Assert.Equal(650428677, definition.Rewards.Experience);
        Assert.Equal(10000, definition.Rewards.Money);
        Assert.Contains("Sholto in Innis Carthaig", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Coruscating Mines", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dun Lamfhota", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cruachan Gorge", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dun Bolg", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Dun da Behnn", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Harper Brac", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ardagh", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("near Emain Macha", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyLastHeirLevel43RestoresTrainerToNiamhKimbaAndDonnchadhRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-43-last-heir-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-43-last-heir-i.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        string sourceText = File.ReadAllText(path);

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-45-last-heir-ii", definition.NextQuestId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e0f0ed38-0021-433f-b4ec-c8c7ab995b64" && npc.ClassName == "43");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "f4e5729b-3d9c-489a-a25c-ad24ada3ace6");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "82f38771-e16d-48f5-8957-d2f11182e0bd");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984");
        Assert.Equal(2, objectives.Count(objective => objective.Type == "kill" && objective.Target == "dullahan" && objective.Match == "name"));
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984" && objective.ItemId == "harm43sword");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984" && objective.ItemId == "harm43scabbard");
        Assert.Equal(3395758941, definition.Rewards.Experience);
        Assert.Contains("Tir na Nog", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Innis Carthaig", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Culraid", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Innis Parthanan Farm", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("south-west of Innis Carthaig", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Alainn Bin", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("s<rewards", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyLastHeirLevel45RestoresTrainerWraithAndBeastRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-45-last-heir-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-45-last-heir-ii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        string sourceText = File.ReadAllText(path);

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-47-last-heir-iii", definition.NextQuestId);
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e0f0ed38-0021-433f-b4ec-c8c7ab995b64" && npc.ClassName == "43");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "shrieking wraith" && objective.Match == "name");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984" && objective.Phrase == "Beast");
        Assert.DoesNotContain(objectives, objective => objective.Type == "interact-npc" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984");
        Assert.Equal(4706009088, definition.Rewards.Experience);
        Assert.Contains("Tir na Nog", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Shrieking Tree", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bog of Cullen", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Innis Parthanan Farm", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("23k,47k", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("21618,49922,4925", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("57k,26k", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("after dark", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Beast", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("startNpcId=\"5a9cb235-34c3-43f7-a131-06336a6fc984\"", sourceText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiberniaHarmonyLastHeirLevel47RoutesFromPookaToDevelinWithoutManius()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-47-last-heir-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-47-last-heir-iii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();
        string sourceText = File.ReadAllText(path);

        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", definition.StartNpcId);
        Assert.Equal("hibernia-harmony-epic-50-last-heir-iv", definition.NextQuestId);
        Assert.Equal(2, definition.Steps.Count);
        Assert.Equal(5, definition.OfferNpcs.Count);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e0f0ed38-0021-433f-b4ec-c8c7ab995b64" && npc.ClassName == "43");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "pooka" && objective.Match == "name");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "100030672");
        Assert.Contains(definition.Steps[0].OnComplete, action => action.Type == "give-item" && action.Value == "harm47hoof");
        Assert.Contains(definition.Steps[1].OnComplete, action => action.Type == "remove-item" && action.Value == "harm47hoof");
        Assert.Contains(definition.Steps[1].OnComplete, action => action.Type == "give-item" && action.Value == "harm47horn");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "harm47hoof");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "harm47horn");
        Assert.DoesNotContain(objectives, objective => objective.Type == "deliver-item");
        Assert.Contains("Tir na Nog", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lough Gur", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cursed Forest", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("3389a2f3-6e8f-455f-a584-9e542f25f559", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("after dark", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("pooka herd", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("28k,45k", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("29k,48k", sourceText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("startNpcId=\"5a9cb235-34c3-43f7-a131-06336a6fc984\"", sourceText, StringComparison.OrdinalIgnoreCase);

        string level50Path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-50-last-heir-iv.quest.xml");
        QuestDirectorDefinition level50 = QuestDirectorXmlLoader.LoadFile(level50Path);
        string level50Text = File.ReadAllText(level50Path);
        Assert.Equal("e0f0ed38-0021-433f-b4ec-c8c7ab995b64", level50.StartNpcId);
        Assert.Equal(5, level50.OfferNpcs.Count);
        Assert.Equal(new[] { "01-cailean", "02-horn", "03-niamh", "04-armor-merchant" }, level50.Steps.Select(step => step.Id));
        Assert.Contains("Morven's shadow", level50.Story, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Donnchadh at Innis Parthanan Farm", level50Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("horses outside", level50Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("resurrection ally", level50Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("separate, optional kindness", level50Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Talriese", level50Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(level50.Steps[0].Objectives, objective => objective.Type == "kill" && objective.Target == "e61473fc-2cfc-404f-9260-8a2f7b53c7bc");
        Assert.Contains(level50.Steps[1].Objectives, objective => objective.Type == "deliver-item" && objective.Target == "5a9cb235-34c3-43f7-a131-06336a6fc984" && objective.ItemId == "harm47horn");
        NpcDirectorEventDefinition hornResponse = Assert.Single(level50.Steps[1].NpcBehaviors.Single().Events);
        Assert.Equal(NpcDirectorEventType.ReceiveItem, hornResponse.Type);
        Assert.Equal("harm47horn", hornResponse.ItemId);
        Assert.Equal(NpcDirectorActionType.SayToPlayer, Assert.Single(hornResponse.Actions).Type);
        Assert.True(hornResponse.Actions[0].Text.Length >= 400);
        Assert.DoesNotContain("horses outside", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("resurrection ally", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Chieftess Niamh", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("letter", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Talriese", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("armor merchant", hornResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(level50.Steps[1].OnComplete, action => action.Type == "remove-item" && action.Value == "harm47horn");
        Assert.Contains(level50.Steps[1].OnComplete, action => action.Type == "start-quest" && action.Target == "hibernia-harmony-epic-50-revelin-ring");
        Assert.Equal(new[] { "remove-item", "give-item", "remove-item", "message" }, level50.OnAbandon.Select(action => action.Type));
        Assert.Equal("harm47horn", level50.OnAbandon[0].Value);
        Assert.Equal("harm47horn", level50.OnAbandon[1].Value);
        Assert.Equal("harm50letter", level50.OnAbandon[2].Value);
        Assert.Contains(level50.Steps[3].OnComplete, action => action.Type == "remove-item" && action.Value == "harm50letter");
        Assert.Contains(level50.Steps[2].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "f4e5729b-3d9c-489a-a25c-ad24ada3ace6");
        Assert.Contains(level50.Steps[2].OnComplete, action => action.Type == "give-item" && action.Value == "harm50letter");
        Assert.True(level50.Steps[2].NpcBehaviors.Single().Events.Single().Actions[0].Text.Length >= 400);
        Assert.Contains(level50.Steps[3].Objectives, objective => objective.Type == "deliver-item" && objective.Target == "e87390f6-dd86-4560-bf78-dd63894b94f9" && objective.ItemId == "harm50letter");
        NpcDirectorEventDefinition armorResponse = Assert.Single(level50.Steps[3].NpcBehaviors.Single().Events);
        Assert.Equal(NpcDirectorEventType.ReceiveItem, armorResponse.Type);
        Assert.Equal("harm50letter", armorResponse.ItemId);
        Assert.True(armorResponse.Actions[0].Text.Length >= 400);
        Assert.Contains("Morven", armorResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("six pieces", armorResponse.Actions[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(level50.Steps[3].OnComplete, action => action.Type == "remove-item" && action.Value == "harm50letter");
        Assert.Contains(level50.Steps[3].OnComplete, action => action.Type == "complete-quest");
        Assert.DoesNotContain(level50.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "epic-hibernia-harmony-revelin-parthanan-stable");
        Assert.DoesNotContain(level50.Items, item => item.Id == "harm50revelinsring");

        string ringQuestPath = Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "subquests", "hibernia-harmony-epic-50-revelin-ring.quest.xml");
        QuestDirectorDefinition ringQuest = QuestDirectorXmlLoader.LoadFile(ringQuestPath);
        Assert.Equal("hibernia-harmony-epic-50-revelin-ring", ringQuest.Id);
        Assert.Contains(ringQuest.Eligibility, condition => condition.Type == "quest-active" && condition.Value == "hibernia-harmony-epic-50-last-heir-iv");
        Assert.Contains(ringQuest.Eligibility, condition => condition.Type == "quest-step" && condition.Value == "hibernia-harmony-epic-50-last-heir-iv" && condition.Name == "03-niamh");
        Assert.Contains(ringQuest.Steps.Single().Objectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-hibernia-harmony-revelin-parthanan-stable");
        Assert.DoesNotContain(ringQuest.Steps.Single().OnComplete, action => action.Type == "give-item" && action.Value == "Revelin`s Ring");
        Assert.Contains(ringQuest.Rewards.Items, reward => reward.ItemId == "Revelin`s Ring" && reward.Count == 1 && !reward.Choice);
        Assert.Empty(ringQuest.Items);
        NpcDirectorEventDefinition ringResponse = Assert.Single(ringQuest.Steps.Single().NpcBehaviors.Single().Events);
        Assert.Equal(NpcDirectorEventType.Interact, ringResponse.Type);
        Assert.True(ringResponse.Actions[0].Text.Length >= 400);
        Assert.DoesNotContain(level50.Items, item => item.Id == "harm50gem");
    }

    [Fact]
    public void HiberniaHarmonyLastHeirLevel47AnimistAnnouncementUsesFuinshata()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-47-last-heir-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "hibernia", "hibernia-harmony-epic-47-last-heir-iii.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-director-animist-offer-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter
        {
            Level = 47,
            Realm = (int)eRealm.Hibernia,
            Class = (int)eCharacterClass.Animist,
            Race = (int)eRace.Celt
        });
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Animist));

        Assert.Equal(
            "3d0d3cb1-e2b4-4dcf-a008-62c04c1d48fd",
            QuestDirectorNpcBehaviorService.ResolveNextQuestGiverId(player, definition));
        Assert.DoesNotContain(
            QuestDirectorNpcBehaviorService.ResolveNextQuestGiverId(player, definition),
            definition.StartNpcId,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MysticTravelersWayUsesCanonicalRouteAndClassBranches()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml"));

        Assert.Equal("a72c50f4-a318-4a65-9d35-2f0ec385b4a3", definition.StartNpcId);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value.Split(',').Select(value => value.Trim()).Contains("27") && condition.Value.Split(',').Select(value => value.Trim()).Contains("29") && condition.Value.Split(',').Select(value => value.Trim()).Contains("30"));
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87" && npc.ClassName == "27");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e647a16f-00f3-4975-a0a9-7ec16848d02d" && npc.ClassName == "29");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "cc9007f7-3686-4899-ba6d-2bb45e0ea759" && npc.ClassName == "30");
        Assert.Equal(new[] { "meet-val", "collect-ant-legs", "return-ant-legs", "speak-with-lalida", "give-ruk-lalidas-greeting" }, definition.Steps.Select(step => step.Id));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.Phrase == "some time");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "army ant worker" && objective.Match == "name" && objective.Count == 3);
        Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.ItemId == "midgard_epic_07_traveler_s_way_army_ant_worker_legs");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_164029" && reward.ClassName == "27");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_164029" && reward.ClassName == "29");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_164029" && reward.ClassName == "30");
        Assert.Equal(2600, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Adriane", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sveck", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pireda", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MysticLevelElevenUsesVerifiedRunesRouteForBothClasses()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-mystic-epic-11-runes-of-darkness.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string midgard = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition runes = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "midgard-mystic-epic-11-runes-of-darkness.quest.xml"));
        QuestDirectorDefinition helen = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "midgard-mystic-epic-11-prove-kobold-helens-innocence.quest.xml"));
        QuestDirectorDefinition grenlock = QuestDirectorXmlLoader.LoadFile(Path.Combine(midgard, "midgard-mystic-epic-15-grenlock-clan.quest.xml"));

        Assert.Equal("e647a16f-00f3-4975-a0a9-7ec16848d02d", runes.StartNpcId);
        Assert.Contains(runes.Eligibility, condition => condition.Type == "class-any" && condition.Value.Split(',').Select(value => value.Trim()).Contains("29") && condition.Value.Split(',').Select(value => value.Trim()).Contains("30"));
        Assert.Equal(new[] { "speak-with-signa", "speak-with-skal", "speak-with-litenberg", "cut-the-willow-branch", "bring-the-branch-to-eirik" }, runes.Steps.Select(step => step.Id));
        Assert.Contains(runes.Steps[0].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "e647a16f-00f3-4975-a0a9-7ec16848d02d");
        Assert.Contains(runes.Steps[1].Objectives, objective => objective.Type == "interact-npc" && objective.Target == "cc9007f7-3686-4899-ba6d-2bb45e0ea759");
        Assert.Contains(runes.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "270717ca-ecf2-4ac7-b4bc-1932a0eb2b09" && objective.Phrase == "a branch" && objective.Prompt.Contains("[a branch]", StringComparison.Ordinal));
        Assert.Contains(runes.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "7bcbe051-9919-4ebf-9a70-8f6b9ef0cf4a");
        Assert.Contains(runes.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "d3527e2c-6977-42be-ab1f-d0c0e18efe8f");
        Assert.Contains(runes.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_11_runes_of_darkness_usable_29" && reward.ClassName == "29");
        Assert.Contains(runes.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_11_runes_of_darkness_usable_30" && reward.ClassName == "30");
        Assert.Equal(15928, runes.Rewards.Experience);
        Assert.Equal(0, runes.Rewards.Money);

        Assert.Equal("2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87", helen.StartNpcId);
        Assert.Contains(helen.OfferNpcs, npc => npc.NpcId == "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87" && npc.ClassName == "27");
        Assert.Contains(helen.Eligibility, condition => condition.Type == "class" && condition.Value == "27");
        Assert.Equal(new[] { "speak-with-dyre", "hear-sarrys-plea", "seek-litenbergs-permission", "hear-helens-defense", "unmask-the-dirge", "prove-helens-innocence", "receive-helens-thanks" }, helen.Steps.Select(step => step.Id));
        Assert.Contains(helen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "epic-midgard-kobold-helen");
        Assert.Contains(helen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "Kobold Dirge" && objective.Match == "name");
        Assert.DoesNotContain(helen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "dd66b81a-0f7a-4480-ab58-5519cfa6b612");
        Assert.Contains(helen.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "epic-midgard-helen-escort-sentry");
        Assert.Contains(helen.Rewards.Items, reward => reward.ItemId == "midgard_mystic_epic_11_prove_kobold_helens_innocence_spirit_staff" && reward.ClassName == "27");
        Assert.Equal(67584, helen.Rewards.Experience);
        Assert.Equal(0, helen.Rewards.Money);
        Assert.Contains(grenlock.Eligibility, condition => condition.Type == "quest-completed-any" && condition.Value.Contains(runes.Id) && condition.Value.Contains(helen.Id));
        string playerText = string.Join(" ", new[] { runes, helen }.Select(definition => $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}"));
        Assert.DoesNotContain("Prugor", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Runekeeper Svala", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VikingTravelersWayUsesCanonicalRouteAndAllLiveClassBranches()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml"));

        Assert.Equal("a72c50f4-a318-4a65-9d35-2f0ec385b4a3", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "a72c50f4-a318-4a65-9d35-2f0ec385b4a3" && npc.ClassName == "31");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "096204f0-1191-4141-a3e1-ca0c47118197" && npc.ClassName == "21");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "1c31f8b5-4e45-4371-98de-3bbab1db3eef" && npc.ClassName == "32");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "e506db4d-8fe4-4e98-a2b6-a8ff4e2eb92d" && npc.ClassName == "24");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "d8ba6e15-8f05-4e2a-b48d-6f83e31105a1" && npc.ClassName == "22");
        Assert.Equal(24, definition.OfferNpcs.Count);
        Assert.Equal(new[] { "meet-val", "collect-ant-legs", "return-ant-legs", "speak-with-lalida", "give-ruk-lalidas-greeting" }, definition.Steps.Select(step => step.Id));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.Phrase == "some time");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "army ant worker" && objective.Match == "name" && objective.Count == 3);
        Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.ItemId == "midgard_epic_07_traveler_s_way_army_ant_worker_legs");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "31");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "21");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "32");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "24");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "22");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Adriane", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sveck", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Pireda", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RedDaggerLevelTwentyPreservesKorbanAndTheSeithkonaScrollTrail()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-20-the-red-dagger-ii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-20-the-red-dagger-ii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("ceab9b84-0f01-473c-9164-9ca7cbd769f8", definition.StartNpcId);
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "bee45b97-cf50-4852-b25f-108eecae993a");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "b43c139e-b64d-4ea5-a3a6-35567d652181" && objective.ItemId == "midgard_viking_epic_20_scroll_of_the_seithkona");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "b43c139e-b64d-4ea5-a3a6-35567d652181" && objective.Phrase == "red daggers have the scroll of seithkona");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "30fae500-efe6-4c7e-9c8d-610fd43114c3" && objective.Phrase == "Thane's Blood");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "30fae500-efe6-4c7e-9c8d-610fd43114c3" && objective.Phrase == "defeat the Daggers");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Law-Speaker Hroald", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Oath-Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Priestess Araxia", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RedDaggerLevelFifteenPreservesTheDomrInvestigation()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-15-the-red-dagger-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-15-the-red-dagger-i.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("a72c50f4-a318-4a65-9d35-2f0ec385b4a3", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "096204f0-1191-4141-a3e1-ca0c47118197" && npc.ClassName == "31");
        Assert.Contains(definition.OfferNpcs, npc => npc.NpcId == "67e62fc5-4203-409d-8583-b2b7cf96b3d3" && npc.ClassName == "21");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "5d3a8617-de38-46dd-80ca-76d7cefd4773");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "d5b614c0-f16c-4d5f-a5a4-102cae4548cf");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "epic-midgard-joseph-domr");
        Assert.Contains(objectives, objective => objective.Type == "deliver-item" && objective.Target == "d5b614c0-f16c-4d5f-a5a4-102cae4548cf" && objective.ItemId == "midgard_viking_epic_15_red_dagger");
        Assert.Contains(objectives, objective => objective.Type == "interact-npc" && objective.Target == "30fae500-efe6-4c7e-9c8d-610fd43114c3");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "ceab9b84-0f01-473c-9164-9ca7cbd769f8" && objective.Phrase == "red daggers seek wisdom");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Challenge Sigil", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Rathis", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RedDaggerLevelTwentyFivePreservesTheSmithAndReagentTrail()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-25-the-red-dagger-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-25-the-red-dagger-iii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> objectives = definition.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("30fae500-efe6-4c7e-9c8d-610fd43114c3", definition.StartNpcId);
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "ceab9b84-0f01-473c-9164-9ca7cbd769f8" && objective.Phrase == "Thane's Blood");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "13f5c758-76a7-427c-9439-b193cbd87553" && objective.Phrase == "Thane's Blood");
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "2abd1e96-a6d1-4f0d-83a8-dd62ab59aa8b" && objective.Phrase == "Thane's Blood");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "cold light" && objective.Match == "name");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "chiseler" && objective.Match == "name");
        Assert.Contains(objectives, objective => objective.Type == "kill" && objective.Target == "flurry" && objective.Match == "name");
        Assert.Equal(3, objectives.Count(objective => objective.Type == "deliver-item" && objective.Target == "2abd1e96-a6d1-4f0d-83a8-dd62ab59aa8b"));
        Assert.Contains(objectives, objective => objective.Type == "whisper-npc" && objective.Target == "b43c139e-b64d-4ea5-a3a6-35567d652181" && objective.Phrase == "the Thane's Blood flows from many hands");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Hroderk", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Law-Speaker Hroald", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RogueWarOfOldPreservesArgyleAndSalurnCapturedChapters()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-15-a-war-of-old-i.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition argyle = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-15-a-war-of-old-i.quest.xml"));
        QuestDirectorDefinition salurn = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-20-a-war-of-old-ii.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> argyleObjectives = argyle.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> salurnObjectives = salurn.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("77015216-843b-4855-8746-06af6d2a1d66", argyle.StartNpcId);
        Assert.Contains(argyleObjectives, objective => objective.Type == "interact-npc" && objective.Target == "epic-midgard-masrim");
        Assert.DoesNotContain(argyleObjectives, objective => objective.Type is "give-item" or "deliver-item" or "remove-item");
        Assert.Contains(argyleObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-masrim" && objective.Phrase == "ready to begin");
        Assert.Contains(argyleObjectives, objective => objective.Type == "kill" && objective.Target == "d7187d48-ac6f-448d-adce-1fe644e100ef");
        Assert.Contains(argyleObjectives, objective => objective.Type == "kill" && objective.Target == "undead scout" && objective.Match == "name" && objective.Count == 2);
        Assert.Equal(2, argyleObjectives.Count(objective => objective.Type == "kill"));
        Assert.True(argyle.Rewards.Experience >= 860160);
        Assert.Contains(argyle.Rewards.Items, reward => reward.ItemId == "dbe_101919" && reward.ClassName == "23");

        Assert.Equal("327cdd73-38a3-41f4-a2ba-15216ad235a1", salurn.StartNpcId);
        Assert.Contains(salurnObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-keapi" && objective.Phrase == "Albion undead");
        Assert.Contains(salurnObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-keapi" && objective.Phrase == "find this group");
        Assert.Contains(salurnObjectives, objective => objective.Type == "kill" && objective.Target == "epic-midgard-lieutenant-salurn");
        Assert.True(salurn.Rewards.Experience >= 1892350);
        Assert.True(salurn.Rewards.Money >= 3000);
        string playerText = $"{argyle.Story} {argyle.Summary} {salurn.Story} {salurn.Summary}";
        Assert.DoesNotContain("Trail-Speaker Yrsa", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Howl", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Kelda", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EarlyMidgardRogueAndVikingEpicsUseClassSpecificClassicRoutes()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-07-traveler-s-way.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition travelersWay = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-07-traveler-s-way.quest.xml"));
        QuestDirectorDefinition dorga = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-11-masrim-s-spell.quest.xml"));
        QuestDirectorDefinition jewel = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-11-jewel-hunt.quest.xml"));
        QuestDirectorDefinition savage = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-viking-epic-11-hill-cat-hunt.quest.xml"));
        QuestDirectorDefinition thane = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-viking-epic-11-taldos-amulet.quest.xml"));
        QuestDirectorDefinition rasczel = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-viking-epic-11-rasczels-nose.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> travelerObjectives = travelersWay.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> dorgaObjectives = dorga.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> jewelObjectives = jewel.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> savageObjectives = savage.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("midgard-rogue-epic-07-traveler-s-way", travelersWay.Id);
        Assert.Equal("ea745aa6-7576-454f-89ba-cefb1e34ecab", travelersWay.StartNpcId);
        Assert.Contains(travelersWay.Eligibility, condition => condition.Type == "realm" && condition.Value == "Midgard");
        Assert.Contains(travelersWay.Eligibility, condition => condition.Type == "class-any" && condition.Value == "25,23");
        Assert.Equal("Speak with Singrid, your Hunter trainer, in Jordheim.", travelersWay.Steps[0].Goal);
        Assert.Equal("Speak with Elin, your Shadowblade trainer, in Jordheim.", travelersWay.Steps[1].Goal);
        Assert.Contains(travelerObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.Phrase == "some time");
        Assert.Contains(travelerObjectives, objective => objective.Type == "kill" && objective.Target == "army ant worker" && objective.Match == "name" && objective.Count == 3);
        Assert.Single(travelerObjectives, objective => objective.Type == "deliver-item" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.ItemId == "midgard_rogue_epic_07_army_ant_worker_legs");
        Assert.Contains(travelersWay.Rewards.Items, reward => reward.ItemId == "BT_Travelers_Way_Travelers_Cloak" && reward.ClassName == "25");
        Assert.Contains(travelersWay.Rewards.Items, reward => reward.ItemId == "BT_Travelers_Way_Ring_of_the_Stealthy" && reward.ClassName == "23");

        Assert.Contains(dorgaObjectives, objective => objective.Type == "kill" && objective.Target == "a2c3914d-e2c8-467f-8508-df44ed95ff78");
        Assert.Contains(dorga.Rewards.Items, reward => reward.ItemId == "dbe_106809");
        Assert.Contains(jewelObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "43a30238-993d-4b8d-9f6b-c9b541688cbe" && objective.Phrase == "Lalida is well");
        Assert.Contains(jewel.Rewards.Items, reward => reward.ItemId == "dbe_539753");
        Assert.Contains(savageObjectives, objective => objective.Type == "kill" && objective.Target == "hill cat" && objective.Count == 5);
        Assert.Contains(savageObjectives, objective => objective.Type == "kill" && objective.Target == "5d8e8093-5880-46ad-8476-3185ef1bbd35");
        Assert.Contains(savage.Rewards.Items, reward => reward.ItemId == "dbe_998637");
        Assert.Contains(thane.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "epic-midgard-arakane");
        Assert.Contains(rasczel.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "100005421");
    }

    [Fact]
    public void EarlySeerEpicsUseClassicTravelersWayBeforeTrealinesLaterChapter()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition travelersWay = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-epic-07-traveler-s-way.quest.xml"));
        QuestDirectorDefinition visions = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-seer-epic-11-darksong-s-dirge.quest.xml"));
        QuestDirectorDefinition rod = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-seer-epic-15-wisdom-of-time.quest.xml"));
        QuestDirectorDefinition darkness = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-seer-epic-20-visions-of-darkness.quest.xml"));
        QuestDirectorDefinition map = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-seer-epic-25-decoding-the-map.quest.xml"));
        QuestDirectorDefinition gashir = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-seer-epic-30-gashir.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> travelerObjectives = travelersWay.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> visionObjectives = visions.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> rodObjectives = rod.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> darknessObjectives = darkness.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> mapObjectives = map.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> gashirObjectives = gashir.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.EndsWith("Traveler's Way", travelersWay.Name);
        Assert.Contains(travelerObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852" && objective.Phrase == "some time");
        Assert.Contains(travelerObjectives, objective => objective.Type == "kill" && objective.Target == "army ant worker" && objective.Match == "name" && objective.Count == 3);
        Assert.Contains(travelerObjectives, objective => objective.Type == "deliver-item" && objective.Target == "18cc9e78-8a0c-428d-bb11-51b8dfa3f852");
        Assert.Contains(travelerObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "90d1d151-9b48-41d7-8d27-126b90f41012" && objective.Phrase == "Fort Atla");
        Assert.Contains(travelerObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "ce79e96a-598c-421b-89cb-57286f8cb566" && objective.Phrase == "Lalida says hello");
        Assert.DoesNotContain(travelerObjectives, objective => objective.Target.Contains("boobrie", StringComparison.OrdinalIgnoreCase));

        Assert.EndsWith("Darksong's Dirge", visions.Name);
        Assert.Contains(visionObjectives, objective => objective.Type == "kill" && objective.Target == "100005481");
        Assert.Contains(visionObjectives, objective => objective.Type == "deliver-item" && objective.Target == "4d19db9b-5e33-4a0c-989d-0cfc0a295dc9");
        Assert.Contains(visions.Rewards.Items, reward => reward.ItemId == "midgard_seer_epic_11_darksong_s_dirge_reward_26");

        Assert.EndsWith("Wisdom of Time: The Rod and the Scholar", rod.Name);
        Assert.Equal("947e56ad-4e01-46ad-b074-776e93b71b7a", rod.StartNpcId);
        Assert.Contains(rodObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "04023759-fe1c-4662-9366-c515c8520467" && objective.Phrase == "amazing story");
        Assert.Contains(rodObjectives, objective => objective.Type == "interact-npc" && objective.Target == "83b383c2-eb61-4a6e-a1ac-303631cee39e");
        Assert.Contains(rodObjectives, objective => objective.Type == "kill" && objective.Target == "d943a9cb-a74f-4370-847d-3424b0e81589");
        Assert.Contains(rodObjectives, objective => objective.Type == "deliver-item" && objective.Target == "c585ed88-58bd-4a8e-bd55-da866ba05609" && objective.ItemId == "midgard_seer_epic_15_book_of_lore");
        Assert.True(rod.Rewards.Experience >= 191520);

        Assert.Equal("04023759-fe1c-4662-9366-c515c8520467", darkness.StartNpcId);
        Assert.Contains(darknessObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "22f28ea4-1016-4b6e-b1cd-8066e6f96ccf" && objective.Phrase == "Rod of Mimir");
        Assert.Contains(darknessObjectives, objective => objective.Type == "interact-npc" && objective.Target == "8ee1d1e5-0c6f-41a8-a557-ceedb6ff0314");
        Assert.Contains(darknessObjectives, objective => objective.Type == "kill" && objective.Target == "8ee1d1e5-0c6f-41a8-a557-ceedb6ff0314");
        Assert.Contains(darknessObjectives, objective => objective.Type == "deliver-item" && objective.Target == "04023759-fe1c-4662-9366-c515c8520467" && objective.ItemId == "midgard_seer_epic_20_fressens_journal");
        Assert.Contains(darkness.Rewards.Items, reward => reward.ItemId == "dbe_39328" && reward.ClassName == "26");
        Assert.Contains(darkness.Rewards.Items, reward => reward.ItemId == "dbe_974018" && reward.ClassName == "28");

        Assert.Equal("04023759-fe1c-4662-9366-c515c8520467", map.StartNpcId);
        Assert.Contains(mapObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "c82fc4d9-f743-4b7e-9958-bd01b46d4af1" && objective.Phrase == "Inaksha");
        Assert.Contains(mapObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "773626eb-87cd-429b-829b-469ba93da9f6" && objective.Phrase == "Fressen's map");
        Assert.Contains(mapObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "773626eb-87cd-429b-829b-469ba93da9f6" && objective.Phrase == "brother's work");
        Assert.DoesNotContain(map.Steps, step => step.Id == "answer-for-fressens-death");
        QuestDirectorStep niswenChallenge = Assert.Single(map.Steps, step => step.Id == "question-niswen-about-the-map");
        IReadOnlyList<NpcDirectorActionDefinition> niswenResponses = niswenChallenge.NpcBehaviors
            .SelectMany(behavior => behavior.Events)
            .SelectMany(@event => @event.Actions)
            .Where(action => action.Type == NpcDirectorActionType.SayToPlayer)
            .ToList();
        Assert.Contains(niswenResponses, action => action.Text.Contains("brother's work", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(niswenResponses, action => action.Text.Contains("take it from me", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(mapObjectives, objective => objective.Type == "kill" && objective.Target == "773626eb-87cd-429b-829b-469ba93da9f6");
        Assert.Contains(mapObjectives, objective => objective.Type == "kill" && objective.Target == "epic-midgard-raslen");
        Assert.Equal(3, mapObjectives.Count(objective => objective.Type == "deliver-item"));
        Assert.Contains(map.Rewards.Items, reward => reward.ItemId == "dbe_375379" && reward.ClassName == "26");
        Assert.Contains(map.Rewards.Items, reward => reward.ItemId == "dbe_467897" && reward.ClassName == "28");

        Assert.Equal("04023759-fe1c-4662-9366-c515c8520467", gashir.StartNpcId);
        Assert.Contains(gashirObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "710d72d5-1c00-48cf-b403-b343540c5586" && objective.Phrase == "Gashir");
        Assert.Contains(gashirObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "710d72d5-1c00-48cf-b403-b343540c5586" && objective.Phrase == "ambush the camp");
        Assert.Contains(gashirObjectives, objective => objective.Type == "kill" && objective.Target == "firecat" && objective.Match == "name");
        Assert.Contains(gashirObjectives, objective => objective.Type == "kill" && objective.Target == "noxious hound" && objective.Match == "name");
        Assert.Contains(gashirObjectives, objective => objective.Type == "interact-npc" && objective.Target == "dfb72b7c-db6a-437b-bc8a-616ffd698603");
        Assert.Contains(gashirObjectives, objective => objective.Type == "kill" && objective.Target == "3b09bf93-c560-4756-a63d-11fd21599923");
        Assert.Equal(2, gashirObjectives.Count(objective => objective.Type == "deliver-item"));
        QuestDirectorStep furRecovery = Assert.Single(gashir.Steps, step => step.Id == "recover-firecat-fur");
        Assert.Equal(2, furRecovery.Objectives.Count);
        Assert.DoesNotContain(gashir.Steps, step => step.Id == "recover-noxious-hound-fur");
        QuestDirectorStep furDelivery = Assert.Single(gashir.Steps, step => step.Id == "deliver-firecat-fur");
        Assert.Equal(2, furDelivery.Objectives.Count(objective => objective.Type == "deliver-item"));
        Assert.DoesNotContain(gashir.Steps, step => step.Id == "deliver-noxious-fur");

        string playerText = $"{travelersWay.Story} {string.Join(" ", travelersWay.Steps.Select(step => step.Description))} {visions.Story} {string.Join(" ", visions.Steps.Select(step => step.Description))} {rod.Story} {string.Join(" ", rod.Steps.Select(step => step.Description))} {darkness.Story} {string.Join(" ", darkness.Steps.Select(step => step.Description))} {map.Story} {string.Join(" ", map.Steps.Select(step => step.Description))} {gashir.Story} {string.Join(" ", gashir.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Aegir", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Shrouded", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Mimir's Voice Runa", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TravelersWayRoutesEachLiveClassThroughItsTrainerAndConsumesOneBundle()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-epic-07-traveler-s-way.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        if (!File.Exists(Path.Combine(root, "midgard-seer-epic-07-traveler-s-way.quest.xml")))
        {
            string questPath = Path.Combine(root, "midgard-epic-07-traveler-s-way.quest.xml");
            XElement questXml = XDocument.Load(questPath).Root!;
            Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(questXml), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
            Assert.Equal(24, questXml.Element("offer-npcs")!.Elements("npc").Count());
            Assert.Equal(5, questXml.Element("steps")!.Elements("step").Count());
            Assert.All(questXml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"), element =>
                Assert.True(element.Value.Trim().Length >= 400, $"Short Traveler's Way dialogue at line {((System.Xml.IXmlLineInfo)element).LineNumber}: {element.Value.Length} characters."));
            Assert.All(questXml.Descendants("whisper-npc"), element =>
                Assert.True(((string?)element.Attribute("prompt") ?? string.Empty).Length >= 400, "Traveler's Way whisper prompt was shorter than 400 characters."));

            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
            Assert.Equal("midgard-epic-07-traveler-s-way", definition.Id);
            Assert.Equal(string.Empty, definition.NextQuestId);
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_164029" && reward.ClassName == "29");
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_88835" && reward.ClassName == "25");
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "midgard_epic_07_traveler_s_way_ring_of_health" && reward.ClassName == "26");
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_140792" && reward.ClassName == "22");
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_428866" && reward.ClassName == "23");

            QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
                condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "27");
            Assert.Equal("meet-val", runtime.CurrentStepId);
            Assert.Equal("collect-ant-legs", runtime.ApplyObjectiveSignal(new("whisper-npc", "18cc9e78-8a0c-428d-bb11-51b8dfa3f852", Phrase: "some time")).CurrentStepId);
            QuestDirectorProgressResult recovered = runtime.ApplyObjectiveSignal(new("kill", TargetName: "army ant worker", Amount: 3));
            Assert.True(recovered.StepCompleted);
            Assert.Equal("return-ant-legs", runtime.CurrentStepId);
            QuestDirectorProgressResult delivered = runtime.ApplyObjectiveSignal(new("deliver-item", "18cc9e78-8a0c-428d-bb11-51b8dfa3f852", ItemId: definition.Steps.Single(step => step.Id == "return-ant-legs").Objectives[0].ItemId));
            Assert.True(delivered.StepCompleted);
            Assert.Equal("speak-with-lalida", runtime.CurrentStepId);
            return;
        }

        (string file, string classId, string trainerId, string wrongTrainerId, string trainerStep, string rewardId, string nextQuestId, string nextNpcId)[] routes =
        {
            ("midgard-mystic-epic-07-traveler-s-way.quest.xml", "27", "2d7cfe23-58db-40e4-aa83-4a3ab8cf8c87", "e647a16f-00f3-4975-a0a9-7ec16848d02d", "speak-with-spiritmaster-trainer", "BT_Travelers_Way_Cap_of_Mindbending", "midgard-mystic-epic-11-runes-of-darkness", "e647a16f-00f3-4975-a0a9-7ec16848d02d"),
            ("midgard-rogue-epic-07-traveler-s-way.quest.xml", "25", "ea745aa6-7576-454f-89ba-cefb1e34ecab", "99582027-5af0-4f1b-bef5-17b92f0aaf72", "speak-with-hunter-trainer", "BT_Travelers_Way_Travelers_Cloak", "midgard-rogue-epic-11-masrim-s-spell", "77015216-843b-4855-8746-06af6d2a1d66"),
            ("midgard-seer-epic-07-traveler-s-way.quest.xml", "26", "947e56ad-4e01-46ad-b074-776e93b71b7a", "3f3fa60a-4522-47e6-810a-495ab86f25c3", "speak-with-healer-trainer", "BT_Travelers_Way_Ring_of_Health", "midgard-seer-epic-11-darksong-s-dirge", "f4543822-f778-45a6-ba26-fdf8384730cd"),
            ("midgard-viking-epic-07-traveler-s-way.quest.xml", "31", "a72c50f4-a318-4a65-9d35-2f0ec385b4a3", "096204f0-1191-4141-a3e1-ca0c47118197", "speak-with-berserker-trainer", "BT_Travelers_Way_Ruby_Studded_Jerkin", "midgard-viking-epic-11-dark-essence", "d8ba6e15-8f05-4e2a-b48d-6f83e31105a1")
        };

        foreach ((string file, string classId, string trainerId, string wrongTrainerId, string trainerStep, string rewardId, string nextQuestId, string nextNpcId) route in routes)
        {
            string questPath = Path.Combine(root, route.file);
            XElement questXml = XDocument.Load(questPath).Root!;
            Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(questXml), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
            Assert.All(questXml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue" or "complete-quest"), element =>
                Assert.True(element.Value.Trim().Length >= 400, $"Short Traveler's Way dialogue at line {((System.Xml.IXmlLineInfo)element).LineNumber}: {element.Value.Length} characters."));
            Assert.All(questXml.Descendants("whisper-npc"), element =>
                Assert.True(((string?)element.Attribute("prompt") ?? string.Empty).Length >= 400, "Traveler's Way whisper prompt was shorter than 400 characters."));
            foreach (XElement text in questXml.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message"))
            {
                Assert.DoesNotContain('[', text.Value);
                Assert.DoesNotContain(']', text.Value);
            }
            foreach (XAttribute attribute in questXml.DescendantsAndSelf().Attributes())
                if (attribute.Parent?.Name.LocalName != "whisper-npc" || attribute.Name.LocalName != "prompt")
                {
                    Assert.DoesNotContain('[', attribute.Value);
                    Assert.DoesNotContain(']', attribute.Value);
                }
            foreach (XElement text in questXml.Descendants().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "say-to-player" or "dialogue" or "complete-quest" or "prompt"))
                Assert.DoesNotMatch("(?i)whisper-npc|on-whisper|objective event|UUID|npcId|mobId|itemId|templateId|template ID|region ID|database terminology|XML terminology", text.Value);
            foreach (XElement objective in questXml.Descendants("whisper-npc"))
            {
                string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
                string prompt = (string?)objective.Attribute("prompt") ?? string.Empty;
                Assert.Contains($"[{phrase}]", prompt);
            }

            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
            Assert.Equal(route.nextQuestId, definition.NextQuestId);
            QuestDirectorDefinition next = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, route.nextQuestId + ".quest.xml"));
            Assert.Equal(11, next.MinLevel);
            Assert.Equal(route.nextNpcId, next.StartNpcId);
            Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == route.rewardId && reward.ClassName == route.classId);
            QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
                condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == route.classId);

            Assert.Equal(route.trainerStep, runtime.CurrentStepId);
            Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", route.wrongTrainerId)).Matched);
            Assert.Equal("offer-val-some-time", runtime.ApplyObjectiveSignal(new("interact-npc", route.trainerId)).CurrentStepId);
            Assert.Equal("collect-ant-legs", runtime.ApplyObjectiveSignal(new("whisper-npc", "18cc9e78-8a0c-428d-bb11-51b8dfa3f852", Phrase: "some time")).CurrentStepId);

            QuestDirectorProgressResult recovered = runtime.ApplyObjectiveSignal(new("kill", TargetName: "army ant worker", Amount: 3));
            Assert.True(recovered.StepCompleted);
            Assert.Contains(recovered.Actions, action => action.Type == "give-item" && action.Amount == 1);
            Assert.Equal("return-ant-legs", runtime.CurrentStepId);

            QuestDirectorProgressResult delivered = runtime.ApplyObjectiveSignal(new("deliver-item", "18cc9e78-8a0c-428d-bb11-51b8dfa3f852", ItemId: definition.Steps.Single(step => step.Id == "return-ant-legs").Objectives[0].ItemId));
            Assert.True(delivered.StepCompleted);
            Assert.DoesNotContain(delivered.Actions, action => action.Type == "remove-item");
            Assert.Equal("speak-with-lalida", runtime.CurrentStepId);
            Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Amount == 1);
        }
    }

    [Fact]
    public void RogueWarOfOldPreservesTheCapturedWitchAndPellinistraChapters()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-25-a-war-of-old-iii.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard");
        QuestDirectorDefinition witch = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-25-a-war-of-old-iii.quest.xml"));
        QuestDirectorDefinition pellinistra = QuestDirectorXmlLoader.LoadFile(Path.Combine(root, "midgard-rogue-epic-30-a-war-of-old-iv.quest.xml"));
        IReadOnlyList<QuestDirectorObjective> witchObjectives = witch.Steps.SelectMany(step => step.Objectives).ToList();
        IReadOnlyList<QuestDirectorObjective> pellinistraObjectives = pellinistra.Steps.SelectMany(step => step.Objectives).ToList();

        Assert.Equal("327cdd73-38a3-41f4-a2ba-15216ad235a1", witch.StartNpcId);
        Assert.Contains(witchObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-keapi" && objective.Phrase == "just come back");
        Assert.Contains(witchObjectives, objective => objective.Type == "kill" && objective.Target == "3d1303a8-28e8-4637-a9c6-e519525baa45");
        Assert.Contains(witchObjectives, objective => objective.Type == "deliver-item" && objective.Target == "epic-midgard-masrim" && objective.ItemId == "midgard_rogue_epic_25_merlins_treatise");
        Assert.True(witch.Rewards.Experience >= 2064514);

        Assert.Equal("327cdd73-38a3-41f4-a2ba-15216ad235a1", pellinistra.StartNpcId);
        Assert.Contains(pellinistraObjectives, objective => objective.Type == "whisper-npc" && objective.Target == "epic-midgard-masrim" && objective.Phrase == "Pellinistra");
        Assert.Contains(pellinistraObjectives, objective => objective.Type == "kill" && objective.Target == "61bfae72-2956-4732-9c9f-b50aedcdc9cf");
        Assert.Contains(pellinistraObjectives, objective => objective.Type == "deliver-item" && objective.Target == "epic-midgard-masrim" && objective.ItemId == "midgard_rogue_epic_30_pellinistras_wand");
        Assert.True(pellinistra.Rewards.Experience >= 6502402);
        Assert.Contains(pellinistra.Rewards.Items, reward => reward.ItemId == "dbe_94594" && reward.ClassName == "23");
        string playerText = $"{witch.Story} {witch.Summary} {pellinistra.Story} {pellinistra.Summary}";
        Assert.DoesNotContain("Trail-Speaker Yrsa", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Muspelheim", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sigil", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThanesBloodPreservesTheCapturedMuspelheimAxeRite()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-30-thane-s-blood.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-viking-epic-30-thane-s-blood.quest.xml"));

        Assert.Equal("b43c139e-b64d-4ea5-a3a6-35567d652181", definition.StartNpcId);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "2abd1e96-a6d1-4f0d-83a8-dd62ab59aa8b" && objective.Phrase == "Thane's Blood");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "08e67b99-6480-40c7-a2b9-771d4a4e516a");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "use-item" && objective.ItemId == "midgard_viking_epic_30_thanes_blood");
        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives).Count(objective => objective.Type == "deliver-item" && objective.Target == "8414a40d-a649-4938-867b-44e972dc198f"));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "b43c139e-b64d-4ea5-a3a6-35567d652181" && objective.Phrase == "been found");
        Assert.True(definition.Rewards.Experience >= 6812041);
        Assert.True(definition.Rewards.Money >= 10000);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_388296" && reward.ClassName == "22");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_314494" && reward.ClassName == "31");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "midgard_viking_epic_30_thane_s_blood_usable_24" && reward.ClassName == "24");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_871580" && reward.ClassName == "21");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "dbe_788591" && reward.ClassName == "32");
        string playerText = $"{definition.Story} {definition.Summary} {string.Join(" ", definition.Steps.Select(step => step.Description))}";
        Assert.DoesNotContain("Consecrated Ward", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sir Charles", playerText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Law-Speaker Hroald", playerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BlessedEnchantmentsExposesSharedWeaponChoicesToEveryEligibleClass()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        const string relativePath = "GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-40-blessed-enchantments.quest.xml";
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, relativePath)))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, relativePath));
        string[] sharedChoices = ["vik40sword", "vik40greatsword", "vik40ice", "vik40axe", "vik40greataxe", "vik40hammer", "vik40greathammer"];

        Assert.Equal(3, definition.Version);
        foreach (string itemId in sharedChoices)
        {
            QuestDirectorRewardItem reward = Assert.Single(definition.Rewards.Items, reward => reward.ItemId == itemId);
            Assert.True(reward.Choice);
            Assert.Empty(reward.ClassName);
        }
        Assert.DoesNotContain(definition.Rewards.Items, reward => reward.ClassName.Contains(','));
    }

    [Fact]
    public void DwarfRaidJournalGivesOneClearPlayerFacingInstruction()
    {
        const string xml = """
            <quest id="dwarf-raid" version="1" name="Dwarf Raid" startNpcId="epic-albion-defenders-marshal" minLevel="7" maxLevel="10">
              <summary>Investigate the raid.</summary><story>Marshal Edric needs your oath.</story>
              <steps><step id="oath"><title>Take the oath</title><description>Target Marshal Edric and whisper [I will follow the lake's unpaid debt].</description><objectives><whisper-npc npcId="epic-albion-defenders-marshal" phrase="I will follow the lake's unpaid debt" /></objectives><on-complete><dialogue>Marshal Edric accepts the oath.</dialogue></on-complete></step></steps>
              <rewards experience="1" />
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        string journal = QuestDirectorJournalService.BuildDescription(runtime);

        Assert.Equal("Target Marshal Edric and whisper [I will follow the lake's unpaid debt].", journal);
        Assert.DoesNotContain("epic-albion-defenders-marshal", journal);
    }

    [Fact]
    public void CurrentWhisperObjectiveProducesClickableNpcDialogue()
    {
        const string xml = """
            <quest id="legend-one" version="2" name="Legend of the Lake I" startNpcId="epic-albion-defenders-marshal" minLevel="15" maxLevel="19">
              <summary>Follow the drowned company.</summary><story>Marshal Edric recognizes the mark.</story>
              <steps><step id="learn-the-mark"><title>Learn the mark</title><description>Ask about [the mailed hand].</description><objectives><whisper-npc npcId="epic-albion-defenders-marshal" phrase="the mailed hand" prompt="The drowned company left one sign. Ask what I know of [the mailed hand]." /></objectives><on-complete><dialogue>Marshal Edric explains the mark.</dialogue></on-complete></step></steps>
              <rewards experience="1" />
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        string prompt = QuestDirectorNpcBehaviorService.FormatCurrentWhisperPrompt(
            runtime,
            ["epic-albion-defenders-marshal"]);

        Assert.Equal("The drowned company left one sign. Ask what I know of [the mailed hand].", prompt);
    }

    [Fact]
    public void CurrentWhisperObjectivesRemainSeparateForPacketSafeNpcDialogue()
    {
        const string xml = """
            <quest id="legend-two" version="1" name="Legend of the Lake II" startNpcId="epic-albion-defenders-marshal" minLevel="15" maxLevel="19">
              <summary>Follow the drowned company.</summary><story>Marshal Edric recognizes the mark.</story>
              <steps><step id="learn-the-mark"><title>Learn the mark</title><description>Ask about [the mailed hand] and [the drowned bell].</description><objectives>
                <whisper-npc npcId="epic-albion-defenders-marshal" phrase="the mailed hand" prompt="Ask what I know of [the mailed hand]." />
                <whisper-npc npcId="epic-albion-defenders-marshal" phrase="the drowned bell" prompt="Ask what I know of [the drowned bell]." />
              </objectives><on-complete><dialogue>Marshal Edric explains the mark.</dialogue></on-complete></step></steps>
              <rewards experience="1" />
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        IReadOnlyList<string> prompts = QuestDirectorNpcBehaviorService.FormatCurrentWhisperPrompts(
            runtime,
            ["epic-albion-defenders-marshal"]);

        Assert.Equal(
            ["Ask what I know of [the mailed hand].", "Ask what I know of [the drowned bell]."],
            prompts);
    }

    [Fact]
    public void WhisperPromptMustContainItsClickablePhrase()
    {
        string xml = Valid.Replace(
            "phrase=\"Oath\"",
            "phrase=\"Oath\" prompt=\"Tell me the password.\"");

        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));

        Assert.Contains("[Oath]", error.Message);
    }

    [Fact]
    public void WhisperObjectiveMustHaveAPlayerFacingResponse()
    {
        string xml = Valid.Replace(
            "<npc npcId=\"giver\"><on-interact><actions><say-to-player target=\"event-player\">Ask about the [Oath].</say-to-player></actions></on-interact><on-whisper phrase=\"Oath\"><actions><emote name=\"Bow\" /><say-to-player target=\"event-player\">You remembered.</say-to-player></actions></on-whisper></npc>",
            "<npc npcId=\"giver\"><on-interact><actions><say-to-player target=\"event-player\">Ask about the [Oath].</say-to-player></actions></on-interact></npc>");

        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));

        Assert.Contains("requires an immediate NPC response", error.Message);
    }

    [Fact]
    public void InteractionDialogueRunsBeforeObjectiveProgression()
    {
        List<string> events = new();

        bool handled = QuestDirectorNpcBehaviorService.RunInteractionPipeline(
            () => false,
            () => false,
            () => { events.Add("dialogue"); return true; },
            () => events.Add("progress"),
            () => false);

        Assert.True(handled);
        Assert.Equal(["dialogue", "progress"], events);
    }

    [Fact]
    public void AuthoredInteractionDialogueSuppressesTheAutomaticWhisperPrompt()
    {
        int prompts = 0;

        QuestDirectorNpcBehaviorService.RunInteractionPipeline(
            () => false,
            () => false,
            () => true,
            () => { },
            () => { prompts++; return true; });

        Assert.Equal(0, prompts);
    }

    [Fact]
    public void QuestInteractionSuppressesAmbientNpcDirectorDialogue()
    {
        int ambientLines = 0;

        bool handled = QuestDirectorNpcBehaviorService.RunNpcInteractionDispatch(
            () => true,
            () => ambientLines++);

        Assert.True(handled);
        Assert.Equal(0, ambientLines);
    }

    [Fact]
    public void KillTriggeredStepDialogueIsRoutedToPersistentChat()
    {
        QuestDirectorAction dialogue = new("dialogue", "", "", "The danger passes.", 1, 0);

        IReadOnlyList<QuestDirectorAction> actions = QuestDirectorNpcBehaviorService.RouteProgressDialogue(
            new QuestDirectorObjectiveSignal("kill", "Tweedle"),
            [dialogue]);

        QuestDirectorAction routed = Assert.Single(actions);
        Assert.Equal("message", routed.Type);
        Assert.Equal("The danger passes.", routed.Text);
    }

    [Fact]
    public void ConversationTriggeredStepDialogueRemainsAPopup()
    {
        QuestDirectorAction dialogue = new("dialogue", "", "", "The oath is answered.", 1, 0);

        IReadOnlyList<QuestDirectorAction> actions = QuestDirectorNpcBehaviorService.RouteProgressDialogue(
            new QuestDirectorObjectiveSignal("whisper-npc", "speaker", Phrase: "oath"),
            [dialogue]);

        Assert.Same(dialogue, Assert.Single(actions));
    }

    [Fact]
    public void InteractionObjectiveMustHaveAPlayerFacingResponse()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<interact-npc npcId=\"giver\" />")
            .Replace("<on-interact><actions><say-to-player target=\"event-player\">Ask about the [Oath].</say-to-player></actions></on-interact>", "<on-interact><actions><emote name=\"Bow\" /></actions></on-interact>")
            .Replace("<on-whisper phrase=\"Oath\"><actions><emote name=\"Bow\" /><say-to-player target=\"event-player\">You remembered.</say-to-player></actions></on-whisper>", "");

        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));

        Assert.Contains("Interaction objective requires an immediate NPC response", error.Message);
    }

    [Fact]
    public void WhisperPromptIsOnlySpokenByTheRequiredNpc()
    {
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(Valid));

        string prompt = QuestDirectorNpcBehaviorService.FormatCurrentWhisperPrompt(runtime, ["someone-else"]);

        Assert.Null(prompt);
    }

    [Fact]
    public void NextQuestAnnouncementNamesChapterLevelGiverAndLocation()
    {
        QuestDirectorDefinition next = QuestDirectorXmlLoader.Parse(Valid
            .Replace("name=\"Quest\"", "name=\"Wisdom\"")
            .Replace("minLevel=\"5\"", "minLevel=\"11\""));

        string announcement = QuestDirectorNpcBehaviorService.FormatNextQuestAnnouncement(
            next,
            "Marshal Edric",
            "Adribard's Retreat in Avalon Marsh");

        Assert.Equal(
            "Your next chapter, Wisdom, begins at level 11. Speak with Marshal Edric at Adribard's Retreat in Avalon Marsh.",
            announcement);
    }

    [Fact]
    public void NextQuestFallbackSelectsEligibleClassBranchWithSamePrerequisite()
    {
        QuestDirectorDefinition completed = QuestDirectorXmlLoader.Parse(Valid) with
        {
            NextQuestId = "runes"
        };
        QuestDirectorCondition prerequisite = new("quest-completed", "", completed.Id, 1, 0, false);
        QuestDirectorDefinition runes = QuestDirectorXmlLoader.Parse(Valid.Replace("id=\"q\"", "id=\"runes\"")) with
        {
            Eligibility = [prerequisite]
        };
        QuestDirectorDefinition helen = QuestDirectorXmlLoader.Parse(Valid.Replace("id=\"q\"", "id=\"helen\"")) with
        {
            Eligibility = [prerequisite]
        };

        QuestDirectorDefinition next = QuestDirectorNpcBehaviorService.FindEligibleContinuation(
            completed,
            [runes, helen],
            candidate => candidate.Id == helen.Id);

        Assert.Same(helen, next);
    }

    [Fact]
    public void QuestDestinationUsesSpecificNamedAreaInsteadOfOverlappingBindArea()
    {
        DbBindPoint bindPoint = new()
        {
            X = 100,
            Y = 100,
            Z = 0,
            Radius = 500
        };
        Area.BindArea bindArea = new("Camelot Bind Area", bindPoint);
        Area.Circle academy = new("The Academy", 100, 100, 0, 100);

        string location = QuestDirectorNavigationService.MostSpecificAreaDescription([bindArea, academy]);

        Assert.Equal("The Academy", location);
    }

    [Fact]
    public void QuestDestinationUsesSmallestOverlappingNamedArea()
    {
        Area.Circle district = new("Camelot", 100, 100, 0, 500);
        Area.Circle academy = new("The Academy", 100, 100, 0, 100);

        string location = QuestDirectorNavigationService.MostSpecificAreaDescription([district, academy]);

        Assert.Equal("The Academy", location);
    }

    [Fact]
    public void ParsesClassAnyEligibility()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            Valid.Replace("<state>", "<eligibility><class-any value=\"Armsman, Friar, 3\" /></eligibility><state>"));

        QuestDirectorCondition condition = Assert.Single(definition.Eligibility);
        Assert.Equal("class-any", condition.Type);
        Assert.Equal("Armsman, Friar, 3", condition.Value);
    }

    [Fact]
    public void CanonicalClassEligibilityMatchesGenderedRuntimeClassName()
    {
        Assert.True(QuestDirectorConditionEvaluator.MatchesClass(
            (int)eCharacterClass.Sorcerer,
            "Sorceress",
            "Mage",
            "Sorcerer"));
    }

    [Theory]
    [InlineData("44,46", true)]
    [InlineData("44,50,46", true)]
    [InlineData(" 44, 46 ", true)]
    [InlineData("44,50", false)]
    public void ClassMatchingSupportsCommaSeparatedClassLists(string value, bool expected)
    {
        Assert.Equal(expected, QuestDirectorConditionEvaluator.MatchesClass(
            (int)eCharacterClass.Warden,
            "Warden",
            "Naturalist",
            value));
    }

    [Fact]
    public void ParsesNextQuestHandoff()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            Valid.Replace("<quest ", "<quest nextQuestId=\"next-chapter\" "));

        Assert.Equal("next-chapter", definition.NextQuestId);
    }

    [Fact]
    public void CompletionNotificationIncludesTheAuthoredQuestConclusion()
    {
        const string conclusion = "Edric receives the shield and names the next road.";
        QuestDirectorProgressResult result = new(
            true,
            true,
            true,
            true,
            "return-shield",
            "return-shield",
            1,
            1,
            [new QuestDirectorAction("complete-quest", "", "", conclusion, 1, 0)]);

        Assert.Equal(conclusion, QuestDirectorNpcBehaviorService.GetCompletionDialogue(result));
    }

    [Fact]
    public void NameMatchedKillAcceptsAnySpawnWithTheConfiguredName()
    {
        const string xml = """
            <quest id="named-kill" version="2" name="Release the Soldier" startNpcId="marshal" minLevel="20" maxLevel="24">
              <summary>Release a bound soldier.</summary><story>Any summoned skeleton carries the false command.</story>
              <steps><step id="release"><title>Release the soldier</title><description>Defeat a summoned skeleton.</description><objectives><kill target="summoned skeleton" match="name" /></objectives></step></steps>
              <rewards experience="1" />
            </quest>
            """;
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        QuestDirectorReferenceRequirements references = QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition> { [runtime.BoundDefinition.Id] = runtime.BoundDefinition });

        QuestDirectorProgressResult wrong = runtime.ApplyObjectiveSignal(new("kill", "some-other-id", TargetName: "summoned centurion"));
        QuestDirectorProgressResult matching = runtime.ApplyObjectiveSignal(new("kill", "any-skeleton-id", TargetName: "summoned skeleton"));

        Assert.False(wrong.Matched);
        Assert.True(matching.Matched);
        Assert.True(matching.QuestCompleted);
        Assert.Contains("summoned skeleton", references.MobNames);
        Assert.DoesNotContain("summoned skeleton", references.Mobs);
    }

    [Fact]
    public void CompletedQuestObjectivesHydrateWhenAParentReachesTheGateLater()
    {
        const string xml = """
            <quest id="parent" version="1" name="Parent" startNpcId="maeve" minLevel="20" maxLevel="50">
              <summary>Wait for two promises.</summary><story>The parent waits for its children.</story>
              <steps><step id="gate" requiredObjectives="2"><title>Two promises</title><description>Finish both promises and return.</description>
                <npc-behaviors><npc npcId="maeve"><on-interact><actions><say-to-player target="event-player">The promises are settled.</say-to-player></actions></on-interact></npc></npc-behaviors>
                <objectives><quest-completed questId="child" /><interact-npc npcId="maeve" /></objectives>
              </step></steps>
              <rewards experience="1" />
            </quest>
            """;

        QuestDirectorRuntimeState runtime = new(
            QuestDirectorXmlLoader.Parse(xml),
            conditionEvaluator: condition => condition.Type == "quest-completed" && condition.Value == "child");

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", "maeve"));

        Assert.True(result.Matched);
        Assert.True(result.QuestCompleted);
    }

    [Fact]
    public void QuestCanDeclareAdditionalClassSpecificOfferNpcs()
    {
        const string xml = """
            <quest id="academy-wisdom" version="1" name="Wisdom" startNpcId="sorcerer-trainer" minLevel="11" maxLevel="14">
              <summary>Carry an ancient book to three sages.</summary><story>The Academy needs three translations.</story>
              <offer-npcs><npc npcId="minstrel-trainer" class="4" /><npc npcId="wizard-trainer" class="7" /></offer-npcs>
              <steps><step id="sage"><title>First sage</title><description>Speak to the sage.</description><objectives><interact-npc npcId="sage" /></objectives><on-complete><dialogue>The sage begins the translation.</dialogue></on-complete></step></steps>
              <rewards experience="1" />
            </quest>
            """;

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);

        Assert.Collection(definition.OfferNpcs,
            npc => Assert.Equal(new QuestDirectorOfferNpc("minstrel-trainer", "4"), npc),
            npc => Assert.Equal(new QuestDirectorOfferNpc("wizard-trainer", "7"), npc));
        QuestDirectorReferenceRequirements references = QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition> { [definition.Id] = definition });
        Assert.Contains("minstrel-trainer", references.Givers);
        Assert.Contains("wizard-trainer", references.Givers);
    }

    [Fact]
    public void WisdomUsesOnlyTheTrainerSageRiddleAndReturnRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-11-wisdom.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-11-wisdom.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        XDocument xml = XDocument.Load(path);

        Assert.Equal("albion-academy-epic-11-wisdom", definition.Id);
        Assert.Equal("Epic - Wisdom", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal(11, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("e0a4ea3f-d279-47ee-becf-d4e0db87256a", definition.StartNpcId);
        Assert.Equal("albion-academy-epic-15-scura-tragedia", definition.NextQuestId);
        Assert.Empty(definition.OnAccept);
        Assert.Equal(new[]
        {
            "speak-with-master-dubri", "speak-with-magess-cormac", "speak-with-master-grundelth",
            "sage-nelson", "sage-lissa", "sage-crystal", "answer-sage-crystals-riddle",
            "return-to-master-dubri", "return-to-magess-cormac", "return-to-master-grundelth"
        }, definition.Steps.Select(step => step.Id));
        Assert.Equal(new[] { "4", "8", "7" }, definition.Steps.Take(3).Select(step => step.Conditions.Single().Value));
        Assert.Equal(new[] { "4", "8", "7" }, definition.Steps.Skip(7).Select(step => step.Conditions.Single().Value));
        Assert.Equal(new[]
        {
            "9fb00784-644e-4773-924d-be327e04bdb7",
            "e0a4ea3f-d279-47ee-becf-d4e0db87256a",
            "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b"
        }, definition.Steps.Take(3).Select(step => step.Objectives.Single().Target));
        Assert.All(definition.Steps.Take(3), step =>
        {
            QuestDirectorObjective objective = Assert.Single(step.Objectives);
            Assert.Equal("whisper-npc", objective.Type);
            Assert.Equal("About that book", objective.Phrase);
            Assert.True(objective.Prompt.Length >= 400);
            QuestDirectorNpcBehavior behavior = Assert.Single(step.NpcBehaviors);
            Assert.Equal(7, behavior.Events.Count);
            Assert.Equal(
                new[] { NpcDirectorEventType.Interact, NpcDirectorEventType.Whisper, NpcDirectorEventType.Whisper, NpcDirectorEventType.Whisper, NpcDirectorEventType.Whisper, NpcDirectorEventType.Whisper, NpcDirectorEventType.Whisper },
                behavior.Events.Select(@event => @event.Type));
            Assert.Equal(
                new[] { "", "something to do", "Three sages", "ancient languages", "other two", "weather", "About that book" },
                behavior.Events.Select(@event => @event.Phrase ?? string.Empty));
            Assert.All(behavior.Events, @event => Assert.Single(@event.Actions, action => action.Type == NpcDirectorActionType.SayToPlayer));
        });
        string[] trainerOpeners = definition.Steps.Take(3)
            .Select(step => step.NpcBehaviors.Single().Events.Single(@event => @event.Type == NpcDirectorEventType.Interact).Actions.Single(action => action.Type == NpcDirectorActionType.SayToPlayer).Text)
            .ToArray();
        Assert.Equal(3, trainerOpeners.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("Minstrel", trainerOpeners[0], StringComparison.Ordinal);
        Assert.Contains("Sorcerer", trainerOpeners[1], StringComparison.Ordinal);
        Assert.Contains("Wizard", trainerOpeners[2], StringComparison.Ordinal);
        Assert.Equal(new[]
        {
            "09b27bcd-1c44-4d54-a1a0-eaf275c1e56a",
            "92066446-1b03-4826-ad5d-09f272b59fcc",
            "2383aacf-a1ce-4ec3-ad98-303fe1732f86"
        }, definition.Steps.Skip(3).Take(3).Select(step => step.Objectives.Single().Target));

        string bookId = "albion_academy_epic_11_ancient_book";
        Assert.Equal(3, definition.Steps.Take(3).SelectMany(step => step.OnComplete)
            .Count(action => action.Type == "give-item" && action.Value == bookId && action.Amount == 1));
        Assert.Equal(3, definition.Steps.Skip(3).Take(3).SelectMany(step => step.OnComplete)
            .Count(action => action.Type == "give-item" && action.Value == bookId && action.Amount == 1));
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == bookId && action.Amount == 1);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "message");

        QuestDirectorStep riddle = definition.Steps.Single(step => step.Id == "answer-sage-crystals-riddle");
        QuestDirectorObjective answer = Assert.Single(riddle.Objectives);
        Assert.Equal("whisper-npc", answer.Type);
        Assert.Equal("books", answer.Phrase);
        Assert.Contains("[books]", answer.Prompt, StringComparison.Ordinal);
        Assert.Contains("/whisper books", answer.Prompt, StringComparison.Ordinal);
        Assert.True(answer.Prompt.Length >= 400);
        Assert.Single(riddle.NpcBehaviors.Single().Events);

        Assert.Empty(xml.Root!.Descendants("step").Single(step => (string?)step.Attribute("id") == "sage-nelson")
            .Element("on-complete")!.Elements("say"));
        Assert.Empty(xml.Root.Descendants("step").Single(step => (string?)step.Attribute("id") == "sage-lissa")
            .Element("on-complete")!.Elements("say"));
        string crystalHandoff = xml.Root.Descendants("step").Single(step => (string?)step.Attribute("id") == "sage-crystal")
            .Element("on-complete")!.Element("say")!.Value;
        Assert.Contains("I have studied", crystalHandoff, StringComparison.Ordinal);
        Assert.DoesNotContain("Sage Crystal studies", crystalHandoff, StringComparison.Ordinal);
        Assert.DoesNotContain("[books]", crystalHandoff, StringComparison.Ordinal);

        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);
        Assert.Empty(xml.Descendants("message"));
        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player"), element =>
            Assert.True(element.Value.Length >= 400, $"Dialogue was {element.Value.Length} characters."));
        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("4", "speak-with-master-dubri", "return-to-master-dubri", "9fb00784-644e-4773-924d-be327e04bdb7")]
    [InlineData("8", "speak-with-magess-cormac", "return-to-magess-cormac", "e0a4ea3f-d279-47ee-becf-d4e0db87256a")]
    [InlineData("7", "speak-with-master-grundelth", "return-to-master-grundelth", "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b")]
    public void WisdomRuntimeRoutesEachClassThroughTheSharedSagesAndBackToItsTrainer(string classId, string trainerStepId, string returnStepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-11-wisdom.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-11-wisdom.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        string bookId = "albion_academy_epic_11_ancient_book";
        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("whisper-npc", trainerNpcId, Phrase: "About that book"));
        Assert.True(trainer.StepCompleted);
        Assert.Contains(trainer.Actions, action => action.Type == "give-item" && action.Value == bookId && action.Amount == 1);
        Assert.Equal("sage-nelson", runtime.CurrentStepId);

        string[] sages =
        {
            "09b27bcd-1c44-4d54-a1a0-eaf275c1e56a",
            "92066446-1b03-4826-ad5d-09f272b59fcc",
            "2383aacf-a1ce-4ec3-ad98-303fe1732f86"
        };
        foreach (string sageNpcId in sages)
        {
            QuestDirectorProgressResult handoff = runtime.ApplyObjectiveSignal(new("deliver-item", sageNpcId, ItemId: bookId));
            Assert.True(handoff.StepCompleted);
            if (sageNpcId != sages[^1])
                Assert.Contains(handoff.Actions, action => action.Type == "give-item" && action.Value == bookId && action.Amount == 1);
        }

        Assert.Equal("answer-sage-crystals-riddle", runtime.CurrentStepId);
        QuestDirectorProgressResult answer = runtime.ApplyObjectiveSignal(new("whisper-npc", sages[^1], Phrase: "books"));
        Assert.True(answer.StepCompleted);
        Assert.Equal(returnStepId, runtime.CurrentStepId);

        QuestDirectorProgressResult returned = runtime.ApplyObjectiveSignal(new("deliver-item", trainerNpcId, ItemId: bookId));
        Assert.True(returned.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void LegendOfTheLakePreservesShamanAslisRitualAndOriginalRewards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-20-legend-of-the-lake-ii.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName,
            "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-defenders-epic-20-legend-of-the-lake-ii.quest.xml"));
        Assert.Equal("99992215", definition.StartNpcId);
        Assert.Equal(["those long dead", "ways to speak", "fate"], definition.Steps.Take(3).SelectMany(step => step.Objectives).Select(objective => objective.Phrase));

        QuestDirectorStep ritual = definition.Steps.Single(step => step.Id == "challenge-shaman-aslis");
        QuestDirectorObjective collar = Assert.Single(ritual.Objectives);
        Assert.Equal("whisper-npc", collar.Type);
        Assert.Equal("5eeb884c-4237-4f1f-8f69-a1c9b0ed0321", collar.Target);
        Assert.Equal("collar", collar.Phrase);
        QuestDirectorNpcBehavior aslis = Assert.Single(ritual.NpcBehaviors);
        NpcDirectorActionDefinition[] actions = aslis.Events.SelectMany(@event => @event.Actions).ToArray();
        Assert.Contains(actions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-albion-aslis-summoned-skeleton" && action.Number == 2);
        Assert.Contains(actions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-albion-aslis-summoned-spirit");
        Assert.Contains(actions, action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-albion-aslis-summoned-centurion");
        Assert.Contains(aslis.Events.Single(@event => @event.Type == NpcDirectorEventType.Death).Actions, action => action.Type == NpcDirectorActionType.DespawnSummons);

        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "5eeb884c-4237-4f1f-8f69-a1c9b0ed0321");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "summoned skeleton");
        Assert.True(definition.Rewards.Experience >= 5055954);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_20_elemental_staff_of_wonders" && reward.ClassName == "5");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_20_soft_drake_hide_sleeves" && reward.ClassName == "10");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_20_necklace_of_fortitude" && reward.ClassName == "3");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_20_hardened_leggings" && reward.ClassName == "2");

        QuestDirectorItemDefinition staff = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_20_elemental_staff_of_wonders");
        Assert.Equal("dbe_791394", staff.TemplateId);
        Assert.Equal(127, staff.Stats!.Bonus1Type);
        Assert.Equal(196, staff.Stats.Bonus4Type);
        Assert.Equal(20, staff.Stats.LevelRequirement);
        Assert.Equal("5", staff.Stats.AllowedClasses);
        QuestDirectorItemDefinition sleeves = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_20_soft_drake_hide_sleeves");
        Assert.Equal(44, sleeves.Stats!.DpsAf);
        Assert.Equal(13, sleeves.Stats.BonusLevel);
        Assert.Equal("10", sleeves.Stats.AllowedClasses);
        QuestDirectorItemDefinition necklace = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_20_necklace_of_fortitude");
        Assert.Equal(19, necklace.Stats!.Bonus2Type);
        Assert.Equal(24, necklace.Stats.Bonus3);
        Assert.Equal("3", necklace.Stats.AllowedClasses);
        QuestDirectorItemDefinition leggings = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_20_hardened_leggings");
        Assert.Equal(13, leggings.Stats!.Bonus2Type);
        Assert.Equal(20, leggings.Stats.LevelRequirement);
        Assert.Equal("2,6", leggings.Stats.AllowedClasses);
    }

    [Fact]
    public void LegendOfTheLakeThreePreservesTheThreeRelicsAndCapturedPayout()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-25-legend-of-the-lake-iii.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-defenders-epic-25-legend-of-the-lake-iii.quest.xml"));

        Assert.Equal("albion-defenders-epic-25-legend-of-the-lake-iii", definition.Id);
        Assert.Equal("Epic - Legend of the Lake III", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal("99992215", definition.StartNpcId);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal("albion-defenders-epic-30-hands-of-fate", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "2, 10, 3, 5");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-defenders-epic-20-legend-of-the-lake-ii");

        Assert.Equal(new[] { "follow-fates-path", "recover-tome-of-the-dead", "recover-scrolls-of-fate", "return-the-three-relics" },
            definition.Steps.Select(step => step.Id));
        Assert.Equal(new[] { "99992215", "6e89201e-efe8-4d86-91b3-5cdbd67ddd2d", "8a0815d6-51a2-4320-b2df-a6b5670720a8", "99992215" },
            definition.Steps.SelectMany(step => step.Objectives).Select(objective => objective.Target));
        Assert.All(definition.Steps.SelectMany(step => step.Objectives), objective => Assert.Equal("interact-npc", objective.Type));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type is "whisper-npc" or "kill");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value == "albion_defenders_epic_25_scrolls_of_fate");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value == "albion_defenders_epic_25_tome_of_the_dead");
        Assert.Equal(new[] { "albion_defenders_epic_25_scrolls_of_fate", "albion_defenders_epic_25_tome_of_the_dead" },
            definition.OnAbandon.Where(action => action.Type == "remove-item").Select(action => action.Value));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item");
        Assert.True(definition.Rewards.Experience >= 17976711);
        Assert.Equal(10000, definition.Rewards.Money);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_25_zealots_staff_of_the_pious" && reward.ClassName == "10");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_25_wind_threaded_cloak" && reward.ClassName == "5");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_25_shadow_oak_longbow" && reward.ClassName == "3");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_defenders_epic_25_master_of_arms_platemail" && reward.ClassName == "2");

        QuestDirectorItemDefinition staff = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_25_zealots_staff_of_the_pious");
        Assert.Equal("dbe_435536", staff.TemplateId);
        Assert.Equal(92, staff.Stats!.DpsAf);
        Assert.Equal(31.70, staff.Stats.Utility);
        Assert.Equal("10", staff.Stats.AllowedClasses);
        QuestDirectorItemDefinition cloak = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_25_wind_threaded_cloak");
        Assert.Equal(51, cloak.Stats!.Bonus1Type);
        Assert.Equal(196, cloak.Stats.Bonus3Type);
        Assert.Equal(26, cloak.Stats.LevelRequirement);
        QuestDirectorItemDefinition bow = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_25_shadow_oak_longbow");
        Assert.Equal(168, bow.Stats!.Bonus3Type);
        Assert.Equal(25, bow.Stats.LevelRequirement);
        QuestDirectorItemDefinition platemail = Assert.Single(definition.Items, item => item.Id == "albion_defenders_epic_25_master_of_arms_platemail");
        Assert.Equal(13, platemail.Stats!.Bonus3Type);
        Assert.Equal(28, platemail.Stats.Bonus4);

        XElement quest = XDocument.Load(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-defenders-epic-25-legend-of-the-lake-iii.quest.xml")).Root!;
        foreach (XElement dialogue in quest.Descendants("say-to-player").Concat(quest.Descendants("say")).Concat(quest.Descendants("dialogue")))
            Assert.True(dialogue.Value.Trim().Length >= 400, $"Dialogue is too short: {dialogue.Value}");
        foreach (XElement playerText in quest.Descendants().Where(element =>
                     element.Name.LocalName is "title" or "summary" or "story" or "description" or "goal" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain("[", playerText.Value);
            Assert.DoesNotContain("]", playerText.Value);
            Assert.DoesNotContain("uuid", playerText.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("template", playerText.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("coordinate", playerText.Value, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void StonesOfPowerPreservesTheDocumentedTrainerLundegAndHiddenEyeRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-07-stones-of-power.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-07-stones-of-power.quest.xml"));

        Assert.Equal("albion-academy-epic-07-stones-of-power", definition.Id);
        Assert.Equal("Epic - Traveler's Way - Stones of Power", definition.Name);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("e0a4ea3f-d279-47ee-becf-d4e0db87256a", definition.StartNpcId); // Magess Cormac, Sorcerer trainer
        Assert.Equal("albion-academy-epic-11-wisdom", definition.NextQuestId);
        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-11-wisdom.quest.xml"));
        Assert.Equal("e0a4ea3f-d279-47ee-becf-d4e0db87256a", nextQuest.StartNpcId);
        Assert.Equal(11, nextQuest.MinLevel);
        Assert.Equal(new[] { "4", "8", "7" }, definition.OfferNpcs.Select(npc => npc.ClassName));
        Assert.Equal(new[]
        {
            "9fb00784-644e-4773-924d-be327e04bdb7",
            "e0a4ea3f-d279-47ee-becf-d4e0db87256a",
            "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b"
        }, definition.OfferNpcs.Select(npc => npc.NpcId));

        Assert.Equal(6, definition.Steps.Count);
        Assert.Equal(
            new[] { "speak-with-minstrel-trainer", "speak-with-sorcerer-trainer", "speak-with-wizard-trainer" },
            definition.Steps.Take(3).Select(step => step.Id));
        Assert.Equal("Speak with Master Dubri, your Minstrel trainer, in Camelot.", definition.Steps[0].Goal);
        Assert.Equal("Speak with Magess Cormac, your Sorcerer trainer, in Camelot.", definition.Steps[1].Goal);
        Assert.Equal("Speak with Master Grundelth, your Wizard trainer, in Camelot.", definition.Steps[2].Goal);
        Assert.All(definition.Steps.Take(3), step => Assert.True(step.Optional));
        Assert.Equal(new[] { "4", "8", "7" }, definition.Steps.Take(3).Select(step => step.Conditions.Single().Value));
        Assert.Equal(new[]
        {
            "9fb00784-644e-4773-924d-be327e04bdb7",
            "e0a4ea3f-d279-47ee-becf-d4e0db87256a",
            "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b"
        }, definition.Steps.Take(3).Select(step => step.Objectives.Single().Target));

        QuestDirectorStep speak = definition.Steps.Single(step => step.Id == "speak-with-lundeg");
        QuestDirectorStep recover = definition.Steps.Single(step => step.Id == "recover-the-hidden-eye");
        QuestDirectorStep returnStep = definition.Steps.Single(step => step.Id == "return-the-eye");
        Assert.Equal("f6994910-bfcd-4be7-9c66-6e8df1b6d46a", speak.Objectives.Single().Target); // Lundeg Tranyth
        Assert.Equal("f6994910-bfcd-4be7-9c66-6e8df1b6d46a", returnStep.Objectives.Single().Target);
        Assert.Equal("quest_hidden_eye", returnStep.Objectives.Single().ItemId);
        Assert.Equal(1, recover.RequiredObjectives);
        QuestDirectorObjective spider = Assert.Single(recover.Objectives);
        Assert.Equal("kill", spider.Type);
        Assert.Equal("giant spider", spider.Target);
        Assert.Equal("name", spider.Match);
        Assert.Contains("Defeat", recover.Goal, StringComparison.Ordinal);
        Assert.DoesNotContain(recover.Description, "boar", StringComparison.OrdinalIgnoreCase);

        QuestDirectorItemDefinition carriedEye = definition.Items.Single(item => item.Id == "quest_hidden_eye");
        Assert.Equal(110, carriedEye.Model);
        Assert.Single(recover.OnComplete, action => action.Type == "give-item" && action.Value == "quest_hidden_eye" && action.Amount == 1);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_hidden_eye" && action.Amount == 1);
        Assert.DoesNotContain(returnStep.OnComplete, action => action.Type == "remove-item");

        QuestDirectorItemDefinition svelte = definition.Items.Single(item => item.Id == "albion_academy_epic_07_svelte_armor_leggings");
        QuestDirectorItemDefinition eyeReward = definition.Items.Single(item => item.Id == "albion_academy_epic_07_hidden_eye_reward");
        Assert.Equal(32, svelte.Model);
        Assert.Equal(114, eyeReward.Model);
        Assert.Single(svelte.Stats.AllowedClasses.Split(','));
        Assert.Equal("4", svelte.Stats.AllowedClasses);
        Assert.Equal("7,8", eyeReward.Stats.AllowedClasses);
        Assert.Equal(18, svelte.Stats.DpsAf);
        Assert.Equal(10, svelte.Stats.SpeedAbs);
        Assert.Equal(49, svelte.Stats.Bonus1Type);
        Assert.Equal(8, svelte.Stats.Bonus4Type);
        Assert.Equal(196, eyeReward.Stats.Bonus1Type);
        Assert.Equal(5, eyeReward.Stats.Bonus3Type);
        Assert.Equal(32580, definition.Rewards.Experience);
        Assert.Equal(500, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == svelte.Id && reward.ClassName == "4");
        Assert.Equal(2, definition.Rewards.Items.Count(reward => reward.ItemId == eyeReward.Id));
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == eyeReward.Id && reward.ClassName == "8");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == eyeReward.Id && reward.ClassName == "7");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "say" && action.Text.Contains("heard a tale", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "say" && action.Text.Contains("glory of Avalon", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Archivist Elowen", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Sephucoth", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("4", "speak-with-minstrel-trainer", "9fb00784-644e-4773-924d-be327e04bdb7")]
    [InlineData("8", "speak-with-sorcerer-trainer", "e0a4ea3f-d279-47ee-becf-d4e0db87256a")]
    [InlineData("7", "speak-with-wizard-trainer", "78ca1b9f-e4af-4ad9-a998-f7bc0983b78b")]
    public void StonesOfPowerStartsWithTheMatchingClassTrainer(string classId, string trainerStepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-07-stones-of-power.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-07-stones-of-power.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));

        Assert.True(result.StepCompleted);
        Assert.Equal("speak-with-lundeg", runtime.CurrentStepId);
    }

    [Fact]
    public void StonesOfPowerUsesNaturalPlayerTextAndSubstantialLundegDialogue()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-07-stones-of-power.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-07-stones-of-power.quest.xml");
        XDocument xml = XDocument.Load(path);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!),
            issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement element in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', element.Value);
            Assert.DoesNotContain(']', element.Value);
            Assert.DoesNotContain("whisper", element.Value, StringComparison.OrdinalIgnoreCase);
        }

        XElement[] dialogue = xml.Descendants("say").ToArray();
        Assert.Equal(4, dialogue.Length);
        Assert.All(dialogue, line => Assert.True(line.Value.Length >= 400, $"Dialogue was {line.Value.Length} characters."));
    }

    [Fact]
    public void ScuraTragediaRoutesTheSpiritToTheCornwallLostTower()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-15-scura-tragedia.quest.xml"));

        QuestDirectorStep spiritStep = definition.Steps.Single(step => step.Id == "speak-the-incantation");
        Assert.Contains("Lost Tower", spiritStep.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Lost Tower", spiritStep.Goal, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nightfall", spiritStep.Description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nightfall", spiritStep.Goal, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("epic-albion-spirit-unspoken", spiritStep.Objectives.Select(objective => objective.Target));
        Assert.DoesNotContain("middle of the Roman fort", spiritStep.Description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("middle of the Roman fort", spiritStep.Goal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScuraTragediaPreservesArchiveIdentityRouteLifecycleAndRewards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);

        Assert.Equal("albion-academy-epic-15-scura-tragedia", definition.Id);
        Assert.Equal("Epic - Scura Tragedia", definition.Name);
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-academy-epic-20-la-morti-parla", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "4, 8, 7");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-academy-epic-11-wisdom");

        Assert.Equal(new[] { "receive-signet", "ask-eril", "ask-veral", "show-darren", "consult-olorustos", "speak-the-incantation", "ask-for-list", "answer-spirit", "return-scroll" }, definition.Steps.Select(step => step.Id));
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.Steps[0].Objectives[0].Target);
        Assert.Equal("129b46a0-c653-4276-a694-aad94c137353", definition.Steps[1].Objectives[0].Target);
        Assert.Equal("7f8d2499-568c-483e-a255-eebdaa09e8c0", definition.Steps[2].Objectives[0].Target);
        Assert.Equal("ee60c141-6512-4a0a-8ec7-caa54d58d4b7", definition.Steps[3].Objectives[0].Target);
        Assert.Equal("5a9b08ca-7514-40b5-898e-edd112e5e2c1", definition.Steps[4].Objectives[0].Target);
        Assert.All(definition.Steps.Skip(5).Take(3), step => Assert.Equal("epic-albion-spirit-unspoken", step.Objectives[0].Target));
        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.Steps[8].Objectives[0].Target);
        Assert.Equal(2, definition.Steps[8].Objectives.Count);
        Assert.Contains(definition.Steps[8].Objectives, objective => objective.Type == "deliver-item" && objective.ItemId == "albion_academy_epic_15_summoning_scroll");
        Assert.Contains(definition.Steps[8].Objectives, objective => objective.Type == "deliver-item" && objective.ItemId == "albion_academy_epic_15_gold_signet");

        Assert.DoesNotContain(definition.OnAccept, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_gold_signet");
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "albion_academy_epic_15_gold_signet" && action.Amount == 1);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "albion_academy_epic_15_summoning_scroll" && action.Amount == 1);
        Assert.Contains(definition.Steps[0].OnComplete, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_gold_signet");
        Assert.Contains(definition.Steps[3].OnComplete, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_gold_signet");
        Assert.Contains(definition.Steps[7].OnComplete, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_summoning_scroll");
        Assert.DoesNotContain(definition.Steps[8].OnComplete, action => action.Type == "remove-item" && action.Value == "albion_academy_epic_15_gold_signet");

        Assert.Equal(367680, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Contains(definition.Rewards.Items, reward => reward.ClassName == "4" && reward.ItemId == "albion_academy_epic_15_scura_tragedia_reward_4");
        Assert.Contains(definition.Rewards.Items, reward => reward.ClassName == "8" && reward.ItemId == "albion_academy_epic_15_scura_tragedia_reward_8");
        Assert.Contains(definition.Rewards.Items, reward => reward.ClassName == "7" && reward.ItemId == "albion_academy_epic_15_scura_tragedia_reward_7");
        Assert.Equal("Flute of Displacement", definition.Items.Single(item => item.Id.EndsWith("_reward_4", StringComparison.Ordinal)).Name);
        Assert.Equal("Bracelet of Matter Manipulation", definition.Items.Single(item => item.Id.EndsWith("_reward_8", StringComparison.Ordinal)).Name);
        Assert.Equal("Band of Earth", definition.Items.Single(item => item.Id.EndsWith("_reward_7", StringComparison.Ordinal)).Name);
        Assert.Equal(26.7, definition.Items.Single(item => item.Id.EndsWith("_reward_4", StringComparison.Ordinal)).Stats!.Utility);
        Assert.Equal(22, definition.Items.Single(item => item.Id.EndsWith("_reward_8", StringComparison.Ordinal)).Stats!.Utility);
    }

    [Fact]
    public void ScuraTragediaRuntimeAcceptsOnlyTheAuthoredNpcAndItemSequence()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition);

        Assert.DoesNotContain(runtime.BoundDefinition.OnAccept, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_gold_signet");
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-npc")).Matched);
        Assert.Equal("receive-signet", runtime.CurrentStepId);
        QuestDirectorProgressResult receive = runtime.ApplyObjectiveSignal(new("interact-npc", "4e4bf2e9-896a-49c8-a530-1f16e8604908"));
        Assert.Equal("ask-eril", receive.CurrentStepId);
        Assert.Contains(receive.Actions, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_gold_signet");
        Assert.Equal("ask-veral", runtime.ApplyObjectiveSignal(new("whisper-npc", "129b46a0-c653-4276-a694-aad94c137353", Phrase: "undead")).CurrentStepId);
        Assert.Equal("show-darren", runtime.ApplyObjectiveSignal(new("whisper-npc", "7f8d2499-568c-483e-a255-eebdaa09e8c0", Phrase: "necromancers")).CurrentStepId);
        Assert.Equal("consult-olorustos", runtime.ApplyObjectiveSignal(new("deliver-item", "ee60c141-6512-4a0a-8ec7-caa54d58d4b7", ItemId: "albion_academy_epic_15_gold_signet")).CurrentStepId);
        Assert.Equal("speak-the-incantation", runtime.ApplyObjectiveSignal(new("interact-npc", "5a9b08ca-7514-40b5-898e-edd112e5e2c1")).CurrentStepId);
        Assert.Equal("ask-for-list", runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-albion-spirit-unspoken", Phrase: "proximare spiritus nonorare")).CurrentStepId);
        Assert.Equal("answer-spirit", runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-albion-spirit-unspoken", Phrase: "list")).CurrentStepId);
        QuestDirectorProgressResult answer = runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-albion-spirit-unspoken", Phrase: "life becomes death"));
        Assert.Equal("return-scroll", answer.CurrentStepId);
        Assert.Contains(answer.Actions, action => action.Type == "give-item" && action.Value == "albion_academy_epic_15_summoning_scroll");
        QuestDirectorProgressResult scrollReturn = runtime.ApplyObjectiveSignal(new("deliver-item", "4e4bf2e9-896a-49c8-a530-1f16e8604908", ItemId: "albion_academy_epic_15_summoning_scroll"));
        Assert.False(scrollReturn.StepCompleted);
        Assert.Equal("return-scroll", runtime.CurrentStepId);
        QuestDirectorProgressResult complete = runtime.ApplyObjectiveSignal(new("deliver-item", "4e4bf2e9-896a-49c8-a530-1f16e8604908", ItemId: "albion_academy_epic_15_gold_signet"));
        Assert.True(complete.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void ScuraTragediaHasNoTechnicalPlayerTextOrShortDialogue()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        XDocument xml = XDocument.Load(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-15-scura-tragedia.quest.xml"));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("loc ", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        foreach (XElement dialogue in xml.Descendants("say").Concat(xml.Descendants("say-to-player")))
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was {dialogue.Value.Length} characters.");
        foreach (XElement objective in xml.Descendants("whisper-npc"))
            Assert.True(((string?)objective.Attribute("prompt") ?? string.Empty).Length >= 400, "Whisper prompt must be substantial.");
    }

    [Fact]
    public void LaMortiParlaPreservesTheOriginalCornwallFilidhAndFerowlRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-20-la-morti-parla.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-20-la-morti-parla.quest.xml"));

        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "skeletal legionnaire" && objective.Match == "name");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "filidh" && objective.Match == "name");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "devout filidh" && objective.Match == "name");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "druid");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "epic-albion-master-ferowl");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_leggings_of_comfort" && reward.ClassName == "4");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_invokers_robes" && reward.ClassName == "7");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_20_robes_of_scintillation" && reward.ClassName == "8");
        Assert.DoesNotContain("Archivist Elowen", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Heretical Hermit", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnimareIlMortiPreservesFaviusFiveWordsAndSummonedKnight()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-25-animare-il-morti.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-25-animare-il-morti.quest.xml"));

        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        QuestDirectorStep briefing = Assert.Single(definition.Steps, step => step.Id == "consult-master-vismer");
        Assert.Contains(briefing.OnComplete, action => action.Type == "give-item" && action.Value == "quest_summoning_spell_components");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "epic-albion-centurion-favius");
        QuestDirectorStep ritual = definition.Steps.Single(step => step.Id == "speak-the-five-words");
        QuestDirectorObjective phrase = Assert.Single(ritual.Objectives);
        Assert.Equal("whisper-npc", phrase.Type);
        Assert.Equal("epic-albion-spirit-unspoken", phrase.Target);
        Assert.Equal("abeo decido animus exspecto terra", phrase.Phrase);
        QuestDirectorNpcBehavior behavior = Assert.Single(ritual.NpcBehaviors);
        Assert.Contains(behavior.Events.SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-albion-roman-burning-knight");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_thought_threaded_cloak" && reward.ClassName == "8");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_fire_threaded_cloak" && reward.ClassName == "7");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_25_chain_shirt_of_comfort" && reward.ClassName == "4");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target.Contains("Roman Burning Knight", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Archivist Elowen", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cornwall hunter", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LegionePersoPreservesLunarisMorganaAndOriginalRewards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-academy-epic-30-legione-perso.quest.xml")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(
            directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion",
            "albion-academy-epic-30-legione-perso.quest.xml"));

        Assert.Equal("4e4bf2e9-896a-49c8-a530-1f16e8604908", definition.StartNpcId);
        QuestDirectorStep opening = definition.Steps.Single(step => step.Id == "find-lunaris");
        Assert.Equal(2, opening.Objectives.Count);
        Assert.Contains(opening.Objectives, objective => objective.Type == "whisper-npc" && objective.Target == definition.StartNpcId && objective.Phrase == "final target");
        Assert.Contains(opening.Objectives, objective => objective.Type == "whisper-npc" && objective.Target == definition.StartNpcId && objective.Phrase == "put to rest");
        Assert.Contains(opening.OnComplete, action => action.Type == "give-item" && action.Value == "quest_lunaris_spell_components");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "encounter" && objective.Target == "epic-albion-lunaris-primus-pilus");
        QuestDirectorStep spell = definition.Steps.Single(step => step.Id == "speak-the-spell");
        QuestDirectorObjective confrontation = Assert.Single(spell.Objectives);
        Assert.Equal("encounter", confrontation.Type);
        Assert.Equal("epic-albion-lunaris-primus-pilus", confrontation.Target);
        Assert.Single(spell.NpcBehaviors, behavior => behavior.NpcId == "epic-albion-lunaris-primus-pilus");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_30_glowing_adamantium_staff_fire_tempest" && reward.ClassName == "7");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_30_staff_of_compliance" && reward.ClassName == "8");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_academy_epic_30_shield_of_swirling_notes" && reward.ClassName == "4");
        Assert.DoesNotContain("Archivist Elowen", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Berik Liglim", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ChurchAidPreservesTheTrainerRyderCemmethAndPerKillSpriteToeRewards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml"));

        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "1" && npc.NpcId == "d72edf22-b0b0-4026-858e-2a9aef82b4d5");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "6" && npc.NpcId == "f7732987-a055-4f00-a88e-7996baaba927");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "6698c218-a664-4151-8975-8c9537d344ed" && objective.ItemId == "quest_church_letter");
        QuestDirectorStep spriteStep = definition.Steps.Single(step => step.Id == "defeat-river-sprites");
        QuestDirectorObjective spriteObjective = Assert.Single(spriteStep.Objectives);
        Assert.Equal("kill", spriteObjective.Type);
        Assert.Equal("river sprite", spriteObjective.Target);
        Assert.Equal("name", spriteObjective.Match);
        Assert.Equal(3, spriteObjective.Count);
        Assert.Contains(spriteStep.OnProgress, action => action.Type == "give-item" && action.Value == "quest_river_sprite_toe" && action.Amount == 1);
        Assert.Contains(spriteStep.OnProgress, action => action.Type == "message");
        QuestDirectorObjective toeDelivery = Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "9af6b5d7-401d-40c2-ad53-0ff65be19090" && objective.ItemId == "quest_river_sprite_toe");
        Assert.Equal(3, toeDelivery.Count);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_07_blessed_pendant" && reward.ClassName == "1");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_07_ring_of_rejuvenation" && reward.ClassName == "6");
        Assert.True(definition.Rewards.Experience >= 4032);
        string dialogue = string.Join("\n", definition.Steps.SelectMany(step => step.OnComplete).Where(action => action.Type == "say").Select(action => action.Text));
        Assert.Contains("riverbanks", dialogue, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("three true River Sprites", dialogue, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Target == "river spriteling");
        Assert.DoesNotContain("Canon Aldous", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("black wax", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ChurchAidPreservesIdentityOrderLifecycleAndArchiveRewardOverrides()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml"));

        Assert.Equal("albion-church-epic-07-church-aid", definition.Id);
        Assert.Equal("Epic - Traveler's Way - Church Aid", definition.Name);
        Assert.Equal(11, definition.Version);
        Assert.Equal(7, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Equal("albion-church-epic-11-list-of-denial", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Equal(
            new[]
            {
                "00-paladin-trainer", "00-cleric-trainer", "deliver-letter-to-ryder", "speak-with-cemmeth",
                "defeat-river-sprites", "deliver-river-sprite-toes"
            },
            definition.Steps.Select(step => step.Id));

        QuestDirectorStep paladin = definition.Steps.Single(step => step.Id == "00-paladin-trainer");
        QuestDirectorStep cleric = definition.Steps.Single(step => step.Id == "00-cleric-trainer");
        Assert.True(paladin.Optional);
        Assert.True(cleric.Optional);
        Assert.Contains("Lady Triss", paladin.Goal, StringComparison.Ordinal);
        Assert.Contains("Lady Winchell", cleric.Goal, StringComparison.Ordinal);
        Assert.Contains(paladin.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SayToPlayer);
        Assert.Contains(cleric.NpcBehaviors.SelectMany(behavior => behavior.Events).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SayToPlayer);

        QuestDirectorItemDefinition pendant = definition.Items.Single(item => item.Id == "albion_church_epic_07_blessed_pendant");
        Assert.Equal("BT_Shadowfire_Amulet500", pendant.TemplateId);
        Assert.Equal(100, pendant.Stats!.Quality);
        Assert.Equal(12, pendant.Stats.Weight);
        Assert.Equal(1, pendant.Stats.Bonus1);
        Assert.Equal(20, pendant.Stats.Bonus1Type);
        Assert.Equal(4, pendant.Stats.Bonus2);
        Assert.Equal(1, pendant.Stats.Bonus2Type);
        Assert.Equal(3, pendant.Stats.Bonus3);
        Assert.Equal(3, pendant.Stats.Bonus3Type);
        Assert.Equal(3, pendant.Stats.Bonus4);
        Assert.Equal(4, pendant.Stats.Bonus4Type);
        Assert.Equal("1", pendant.Stats.AllowedClasses);

        QuestDirectorItemDefinition ring = definition.Items.Single(item => item.Id == "albion_church_epic_07_ring_of_rejuvenation");
        Assert.Equal("BT_Whispering_Vow289", ring.TemplateId);
        Assert.Equal(9, ring.Stats!.Level);
        Assert.Equal(100, ring.Stats.Quality);
        Assert.Equal(10, ring.Stats.Weight);
        Assert.Equal(1, ring.Stats.Bonus1);
        Assert.Equal(42, ring.Stats.Bonus1Type);
        Assert.Equal(4, ring.Stats.Bonus4);
        Assert.Equal(6, ring.Stats.Bonus4Type);
        Assert.Equal("6", ring.Stats.AllowedClasses);

        Assert.Empty(definition.OnAccept);
        Assert.Contains(paladin.OnComplete, action => action.Type == "give-item" && action.Value == "quest_church_letter" && action.Amount == 1);
        Assert.Contains(cleric.OnComplete, action => action.Type == "give-item" && action.Value == "quest_church_letter" && action.Amount == 1);
        Assert.Equal(2, definition.Steps.SelectMany(step => step.OnComplete).Count(action => action.Type == "give-item" && action.Value == "quest_church_letter"));
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_church_letter" && action.Amount == 1);
        Assert.Contains(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_river_sprite_toe" && action.Amount == 3);
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value == "quest_river_sprite_toe");
        Assert.Equal(1, definition.Steps.SelectMany(step => step.OnProgress).Count(action => action.Type == "give-item" && action.Value == "quest_river_sprite_toe" && action.Amount == 1));
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "remove-item" && action.Value == "quest_river_sprite_toe");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-money" && action.Amount == 100);
        Assert.Equal(4600, definition.Rewards.Experience);
        Assert.Equal(0, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")]
    [InlineData("6", "00-cleric-trainer", "f7732987-a055-4f00-a88e-7996baaba927")]
    public void ChurchAidRoutesEachClassThroughItsTrainerThenToTheSharedCaptain(string classId, string trainerStepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "wrong-trainer")).Matched);
        QuestDirectorProgressResult trainer = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));
        Assert.True(trainer.StepCompleted);
        Assert.Contains(trainer.Actions, action => action.Type == "give-item" && action.Value == "quest_church_letter" && action.Amount == 1);
        Assert.Equal("deliver-letter-to-ryder", runtime.CurrentStepId);
    }

    [Fact]
    public void ChurchAidAwardsOneToeForEachOfThreeSpriteKillsBeforeTheThreeToeHandIns()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "1");

        Assert.Equal("00-paladin-trainer", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")).StepCompleted);
        Assert.Equal("deliver-letter-to-ryder", runtime.CurrentStepId);
        Assert.True(runtime.ApplyObjectiveSignal(new("deliver-item", "6698c218-a664-4151-8975-8c9537d344ed", ItemId: "quest_church_letter")).StepCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("interact-npc", "9af6b5d7-401d-40c2-ad53-0ff65be19090")).StepCompleted);

        Assert.Equal("defeat-river-sprites", runtime.CurrentStepId);
        for (int index = 0; index < 3; index++)
        {
            QuestDirectorProgressResult kill = runtime.ApplyObjectiveSignal(new("kill", $"river-sprite-{index}", TargetName: "river sprite"));
            Assert.True(kill.Matched);
            Assert.Equal(index + 1, kill.Progress);
            Assert.Contains(kill.Actions, action => action.Type == "give-item" && action.Value == "quest_river_sprite_toe" && action.Amount == 1);
            Assert.Equal(index == 2, kill.StepCompleted);
            Assert.Equal(index == 2, kill.ObjectiveCompleted);
            Assert.Equal(index < 2 ? "defeat-river-sprites" : "deliver-river-sprite-toes", runtime.CurrentStepId);
        }

        Assert.Equal("deliver-river-sprite-toes", runtime.CurrentStepId);
        for (int index = 0; index < 3; index++)
        {
            QuestDirectorProgressResult delivery = runtime.ApplyObjectiveSignal(new("deliver-item", "9af6b5d7-401d-40c2-ad53-0ff65be19090", ItemId: "quest_river_sprite_toe"));
            Assert.True(delivery.Matched);
            Assert.Equal(index + 1, delivery.Progress);
            Assert.Equal(index == 2, delivery.ObjectiveCompleted);
            Assert.Equal(index == 2, delivery.StepCompleted);
            if (index < 2)
                Assert.Equal("deliver-river-sprite-toes", runtime.CurrentStepId);
        }

        Assert.True(runtime.Status is QuestDirectorRuntimeStatus.RewardsPending or QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.Completed);
    }

    [Fact]
    public void ChurchAidHasNoTechnicalPlayerTextAndAllAuthoredDialogueIsSubstantial()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        XDocument xml = XDocument.Load(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-07-church-aid.quest.xml"));
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("match=", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(xml.Descendants("goal"), goal => Assert.True(goal.Value.Length <= 94, $"Goal was {goal.Value.Length} characters."));

        foreach (XElement dialogue in xml.Descendants("say").Concat(xml.Descendants("say-to-player")))
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was {dialogue.Value.Length} characters.");
    }

    [Fact]
    public void ListOfDenialPreservesWinchellTwoConvertGuardsAndScribeVeral()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-11-list-of-denial.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-11-list-of-denial.quest.xml"));

        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Single(definition.OfferNpcs, npc => npc.ClassName.Length == 0 && npc.NpcId == "f7732987-a055-4f00-a88e-7996baaba927");
        QuestDirectorObjective guards = Assert.Single(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "convert guard");
        Assert.Equal("name", guards.Match);
        Assert.Equal(2, guards.Count);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "f7732987-a055-4f00-a88e-7996baaba927" && objective.ItemId == "quest_battle_plans");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "7f8d2499-568c-483e-a255-eebdaa09e8c0");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target.Contains("Dwarven Priest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_11_helm_of_the_observant" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_11_bracer_of_the_stoic_defender" && reward.ClassName == "1");
        Assert.DoesNotContain("Canon Aldous", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("denial list", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AbolishmentOfSacrificePreservesBelefTowerGuardHarishSpawnWithoutShadeObjectiveAndTitheRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml"));

        Assert.Equal("albion-church-epic-15-abolishment-of-sacrifice", definition.Id);
        Assert.Equal("Epic - Abolishment of Sacrifice", definition.Name);
        Assert.Equal(10, definition.Version);
        Assert.Equal(15, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Equal("albion-church-epic-20-deserter-amano", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "1, 6");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "1" && npc.NpcId == "d72edf22-b0b0-4026-858e-2a9aef82b4d5");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "6" && npc.NpcId == "f7732987-a055-4f00-a88e-7996baaba927");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-07-church-aid");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-11-list-of-denial");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "6a32d4c9-ff15-4f9e-a286-261d7bfa9ec5");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "epic-albion-humberton-tower-guard" && objective.Phrase == "Harish");
        QuestDirectorStep harish = definition.Steps.Single(step => step.Id == "defeat-sacrificer-harish");
        Assert.Contains(harish.Objectives, objective => objective.Type == "kill" && objective.Target == "8936a73c-c65f-4252-bd10-60d24ca0ce6d");
        Assert.Contains(harish.NpcBehaviors.SelectMany(behavior => behavior.Events).Where(@event => @event.Type == NpcDirectorEventType.Death).SelectMany(@event => @event.Actions), action => action.Type == NpcDirectorActionType.SpawnNpcDirector && action.Value == "epic-albion-shade-of-harish");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "epic-albion-shade-of-harish");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value == "quest_humberton_tithe");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.ItemId == "quest_humberton_tithe");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_15_redoubled_leggings" && reward.ClassName == "1");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_15_faithbound_shield" && reward.ClassName == "6");
        Assert.True(definition.Rewards.Experience > 0);
        Assert.True(definition.Rewards.Money > 0);
        Assert.Equal("1", definition.Items.Single(item => item.Id == "albion_church_epic_15_redoubled_leggings").Stats.AllowedClasses);
        QuestDirectorItemDefinition shield = definition.Items.Single(item => item.Id == "albion_church_epic_15_faithbound_shield");
        Assert.Equal("6", shield.Stats.AllowedClasses);
        Assert.Equal(4, shield.Stats.Bonus1);
        Assert.Equal(7, shield.Stats.Bonus2);
        Assert.Equal(7, shield.Stats.Bonus3);
        Assert.Equal(2, shield.Stats.Bonus4);
        Assert.Equal(196, shield.Stats.Bonus4Type);
        Assert.Equal(16.00, shield.Stats.Utility);
        Assert.Single(definition.OnAbandon, action => action.Type == "remove-item" && action.Value == "quest_humberton_tithe" && action.Amount == 1);
        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives).Count(objective => objective.Type == "deliver-item" && objective.ItemId == "quest_humberton_tithe"));
        Assert.Equal("d72edf22-b0b0-4026-858e-2a9aef82b4d5", definition.Steps.Single(step => step.Id == "return-the-tithe-paladin").Objectives.Single().Target);
        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.Steps.Single(step => step.Id == "return-the-tithe").Objectives.Single().Target);
        Assert.DoesNotContain(definition.Steps, step => step.Id == "defeat-the-shade");
        QuestDirectorDefinition nextQuest = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml"));
        Assert.Equal(20, nextQuest.MinLevel);
        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", nextQuest.StartNpcId);
        Assert.DoesNotContain("Canon Aldous", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("denial list", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1", "speak-with-lady-triss", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")]
    [InlineData("6", "speak-with-lady-winchell", "f7732987-a055-4f00-a88e-7996baaba927")]
    public void AbolishmentOfSacrificeStartsWithTheMatchingTrainer(string classId, string trainerStepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        QuestDirectorProgressResult wrongTrainer = runtime.ApplyObjectiveSignal(new("interact-npc", classId == "1" ? "f7732987-a055-4f00-a88e-7996baaba927" : "d72edf22-b0b0-4026-858e-2a9aef82b4d5"));
        Assert.False(wrongTrainer.Matched);
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId));

        Assert.True(result.StepCompleted);
        Assert.Equal("speak-with-belef", runtime.CurrentStepId);
    }

    [Fact]
    public void AbolishmentOfSacrificeHasNaturalTextAndCompleteLifecycle()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-15-abolishment-of-sacrifice.quest.xml");
        XDocument xml = XDocument.Load(path);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "notes" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(xml.Descendants("say").Concat(xml.Descendants("say-to-player")), dialogue =>
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was only {dialogue.Value.Length} characters."));
        Assert.All(xml.Descendants("whisper-npc"), objective =>
            Assert.True(((string?)objective.Attribute("prompt") ?? string.Empty).Length >= 400, "Whisper prompt must be substantial."));

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "1");
        Assert.Equal("speak-with-lady-triss", runtime.CurrentStepId);
        Assert.Equal("speak-with-belef", runtime.ApplyObjectiveSignal(new("interact-npc", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")).CurrentStepId);
        Assert.Equal("ask-the-tower-guard", runtime.ApplyObjectiveSignal(new("interact-npc", "6a32d4c9-ff15-4f9e-a286-261d7bfa9ec5")).CurrentStepId);
        Assert.Equal("defeat-sacrificer-harish", runtime.ApplyObjectiveSignal(new("whisper-npc", "epic-albion-humberton-tower-guard", Phrase: "Harish")).CurrentStepId);
        Assert.Equal("return-to-belef", runtime.ApplyObjectiveSignal(new("kill", "8936a73c-c65f-4252-bd10-60d24ca0ce6d")).CurrentStepId);
        QuestDirectorProgressResult optionalShade = runtime.ApplyObjectiveSignal(new("kill", "epic-albion-shade-of-harish"));
        Assert.False(optionalShade.Matched);
        Assert.Equal("return-to-belef", optionalShade.CurrentStepId);
        QuestDirectorProgressResult tithe = runtime.ApplyObjectiveSignal(new("interact-npc", "6a32d4c9-ff15-4f9e-a286-261d7bfa9ec5"));
        Assert.Equal("return-the-tithe-paladin", tithe.CurrentStepId);
        Assert.Contains(tithe.Actions, action => action.Type == "give-item" && action.Value == "quest_humberton_tithe");
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("deliver-item", "d72edf22-b0b0-4026-858e-2a9aef82b4d5", ItemId: "quest_humberton_tithe"));
        Assert.True(completed.StepCompleted);
        Assert.False(completed.QuestCompleted);
        Assert.Contains(completed.Actions, action => action.Type == "remove-item" && action.Value == "quest_humberton_tithe" && action.Amount == 1);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
    }

    [Fact]
    public void DeserterAmanoPreservesAdribardAmanoAndCrystolosReport()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml"));

        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Equal("albion-church-epic-20-deserter-amano", definition.Id);
        Assert.Equal("Epic - Deserter Amano", definition.Name);
        Assert.Equal(11, definition.Version);
        Assert.Equal(20, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-church-epic-25-point-of-reason", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "1, 6");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-15-abolishment-of-sacrifice");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "1" && npc.NpcId == "d72edf22-b0b0-4026-858e-2a9aef82b4d5");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "6" && npc.NpcId == "f7732987-a055-4f00-a88e-7996baaba927");
        Assert.Equal(new[]
        {
            "00-paladin-trainer", "00-cleric-trainer", "speak-with-lord-adribard", "defeat-amano",
            "report-to-lord-adribard", "ask-crystolos-about-amano", "tell-crystolos-amano-is-dead"
        }, definition.Steps.Select(step => step.Id));
        Assert.Contains("Lady Triss", definition.Steps.Single(step => step.Id == "00-paladin-trainer").Goal, StringComparison.Ordinal);
        Assert.Contains("Lady Winchell", definition.Steps.Single(step => step.Id == "00-cleric-trainer").Goal, StringComparison.Ordinal);
        Assert.Equal(2, definition.Steps.SelectMany(step => step.Objectives).Count(objective => objective.Type == "interact-npc" && objective.Target == "3680816c-e53e-42ba-a918-b8f85de98009"));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "a52afa24-c342-40f7-8c44-c97d45cdb3f6");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && (objective.Target == "goblin scout" || objective.Target == "goblin shaman"));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "9e2b7e18-a680-4be1-907d-ca3b7b921538" && objective.Phrase == "Amano");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc" && objective.Target == "9e2b7e18-a680-4be1-907d-ca3b7b921538" && objective.Phrase == "He is dead");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_20_vambraces_of_the_defender" && reward.ClassName == "1");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_20_vest_of_the_valiant" && reward.ClassName == "6");
        Assert.Equal(2583696, definition.Rewards.Experience);
        Assert.Equal(6000, definition.Rewards.Money);
        Assert.Equal(0, definition.Rewards.RealmPoints);
        Assert.Equal(0, definition.Rewards.BountyPoints);
        Assert.Equal("dbe_651830", definition.Items.Single(item => item.Id == "albion_church_epic_20_vambraces_of_the_defender").TemplateId);
        Assert.Equal("dbe_367664", definition.Items.Single(item => item.Id == "albion_church_epic_20_vest_of_the_valiant").TemplateId);
        Assert.Equal("1", definition.Items.Single(item => item.Id == "albion_church_epic_20_vambraces_of_the_defender").Stats!.AllowedClasses);
        Assert.Equal("6", definition.Items.Single(item => item.Id == "albion_church_epic_20_vest_of_the_valiant").Stats!.AllowedClasses);
        QuestDirectorItemStats vestStats = definition.Items.Single(item => item.Id == "albion_church_epic_20_vest_of_the_valiant").Stats!;
        Assert.Equal(100, vestStats.Quality);
        Assert.Equal(80, vestStats.Weight);
        Assert.Equal(6, vestStats.Bonus1);
        Assert.Equal(4, vestStats.Bonus2);
        Assert.Equal(4, vestStats.Bonus3);
        Assert.Equal(20, vestStats.Bonus4);
        Assert.Equal(13, vestStats.BonusLevel);
        Assert.Equal(20, vestStats.LevelRequirement);
        Assert.Equal(25.00, vestStats.Utility);
        QuestDirectorItemStats vambracesStats = definition.Items.Single(item => item.Id == "albion_church_epic_20_vambraces_of_the_defender").Stats!;
        Assert.Equal(100, vambracesStats.Quality);
        Assert.Equal(50, vambracesStats.Weight);
        Assert.Equal(10, vambracesStats.Bonus1);
        Assert.Equal(7, vambracesStats.Bonus2);
        Assert.Equal(20, vambracesStats.Bonus3);
        Assert.Equal(2, vambracesStats.Bonus4);
        Assert.Equal(13, vambracesStats.BonusLevel);
        Assert.Equal(20, vambracesStats.LevelRequirement);
        Assert.Equal(16.30, vambracesStats.Utility);
        Assert.DoesNotContain("Canon Aldous", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lidmann Halsey", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dead voice", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1", "00-paladin-trainer", "d72edf22-b0b0-4026-858e-2a9aef82b4d5")]
    [InlineData("6", "00-cleric-trainer", "f7732987-a055-4f00-a88e-7996baaba927")]
    public void DeserterAmanoRoutesEachClassThroughOnlyItsVerifiedTrainer(string classId, string trainerStepId, string trainerNpcId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(trainerStepId, runtime.CurrentStepId);
        string wrongTrainerId = classId == "1" ? "f7732987-a055-4f00-a88e-7996baaba927" : "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerId)).Matched);
        Assert.Equal("speak-with-lord-adribard", runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).CurrentStepId);
    }

    [Fact]
    public void DeserterAmanoHasNaturalClickableDialogueAndCompleteRuntimeFlow()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-20-deserter-amano.quest.xml");
        XDocument xml = XDocument.Load(path);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(xml.Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        foreach (XElement text in xml.Root!.DescendantsAndSelf().Where(element => element.Name.LocalName is "title" or "description" or "goal" or "summary" or "story" or "message" or "complete-quest"))
        {
            Assert.DoesNotContain('[', text.Value);
            Assert.DoesNotContain(']', text.Value);
            Assert.DoesNotContain("whisper-npc", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("on-whisper", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("npcId", text.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mobId", text.Value, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(xml.Descendants("say").Concat(xml.Descendants("say-to-player")), dialogue =>
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue was only {dialogue.Value.Length} characters."));
        Assert.All(xml.Descendants("whisper-npc"), objective =>
        {
            string phrase = (string?)objective.Attribute("phrase") ?? string.Empty;
            string prompt = (string?)objective.Attribute("prompt") ?? string.Empty;
            Assert.True(prompt.Length >= 400, "Whisper prompt must be substantial.");
            Assert.Contains($"[{phrase}]", prompt, StringComparison.Ordinal);
        });

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == "6");
        Assert.Equal("00-cleric-trainer", runtime.CurrentStepId);
        Assert.Equal("speak-with-lord-adribard", runtime.ApplyObjectiveSignal(new("interact-npc", "f7732987-a055-4f00-a88e-7996baaba927")).CurrentStepId);
        Assert.Equal("defeat-amano", runtime.ApplyObjectiveSignal(new("interact-npc", "3680816c-e53e-42ba-a918-b8f85de98009")).CurrentStepId);
        Assert.Equal("report-to-lord-adribard", runtime.ApplyObjectiveSignal(new("kill", "a52afa24-c342-40f7-8c44-c97d45cdb3f6")).CurrentStepId);
        Assert.Equal("ask-crystolos-about-amano", runtime.ApplyObjectiveSignal(new("interact-npc", "3680816c-e53e-42ba-a918-b8f85de98009")).CurrentStepId);
        Assert.Equal("tell-crystolos-amano-is-dead", runtime.ApplyObjectiveSignal(new("whisper-npc", "9e2b7e18-a680-4be1-907d-ca3b7b921538", Phrase: "Amano")).CurrentStepId);
        QuestDirectorProgressResult completed = runtime.ApplyObjectiveSignal(new("whisper-npc", "9e2b7e18-a680-4be1-907d-ca3b7b921538", Phrase: "He is dead"));
        Assert.True(completed.StepCompleted);
        Assert.False(completed.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Empty(definition.OnAbandon);
    }

    [Fact]
    public void PointOfReasonUsesVerifiedClassTrainersAndTheCanonicalLiveRoute()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string questPath = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(questPath);
        Assert.DoesNotContain(QuestDirectorEpicStructureValidator.Validate(XDocument.Load(questPath).Root!), issue => issue.Severity == QuestDirectorStructureSeverity.Error);

        Assert.Equal("albion-church-epic-25-point-of-reason", definition.Id);
        Assert.Equal("Epic - Point of Reason", definition.Name);
        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Equal(25, definition.MinLevel);
        Assert.Equal(50, definition.MaxLevel);
        Assert.Equal(1, definition.RepeatLimit);
        Assert.Equal("albion-church-epic-30-chains-of-death", definition.NextQuestId);
        Assert.Contains(definition.Eligibility, condition => condition.Type == "realm" && condition.Value == "Albion");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "class-any" && condition.Value == "6, 1");
        Assert.Contains(definition.Eligibility, condition => condition.Type == "quest-completed" && condition.Value == "albion-church-epic-20-deserter-amano");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "1" && npc.NpcId == "d72edf22-b0b0-4026-858e-2a9aef82b4d5");
        Assert.Contains(definition.OfferNpcs, npc => npc.ClassName == "6" && npc.NpcId == "f7732987-a055-4f00-a88e-7996baaba927");
        Assert.Equal(new[]
        {
            "speak-with-lady-triss", "speak-with-lady-winchell", "speak-with-sir-benitt",
            "return-map-to-lady-triss", "return-map-to-lady-winchell", "speak-with-sir-gwyn",
            "return-from-sir-gwyn-to-lady-triss", "return-from-sir-gwyn-to-lady-winchell",
            "speak-with-sar-aldar", "defeat-aricoer", "return-chest-to-lady-triss",
            "return-chest-to-lady-winchell"
        }, definition.Steps.Select(step => step.Id));
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "d72edf22-b0b0-4026-858e-2a9aef82b4d5" && objective.ItemId == "albion_church_epic_25_scout_map");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "f7732987-a055-4f00-a88e-7996baaba927" && objective.ItemId == "albion_church_epic_25_scout_map");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "5c337c93-2ec0-4e42-889c-dd5f91a66847");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "2fa89236-6d37-47ca-baf5-785db5f42137");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "5727ef87-4521-495b-9022-8f39815a5c2f" && objective.Match == "id");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "whisper-npc");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_25_hammer_of_wrath" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_25_blade_stopper" && reward.ClassName == "1");
        Assert.Equal(11010048, definition.Rewards.Experience);
        Assert.Equal(10000, definition.Rewards.Money);
        Assert.Equal("BT_Bramblestrike_Warclub654", definition.Items.Single(item => item.Id == "albion_church_epic_25_hammer_of_wrath").TemplateId);
        Assert.Equal("BT_Keltois_Aegis43", definition.Items.Single(item => item.Id == "albion_church_epic_25_blade_stopper").TemplateId);
        Assert.DoesNotContain("Caer Ulfwych", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tumbled Tower", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("1", "speak-with-lady-triss", "d72edf22-b0b0-4026-858e-2a9aef82b4d5", "return-map-to-lady-triss", "return-from-sir-gwyn-to-lady-triss", "return-chest-to-lady-triss")]
    [InlineData("6", "speak-with-lady-winchell", "f7732987-a055-4f00-a88e-7996baaba927", "return-map-to-lady-winchell", "return-from-sir-gwyn-to-lady-winchell", "return-chest-to-lady-winchell")]
    public void PointOfReasonRoutesEachClassThroughOnlyItsOwnTrainer(
        string classId, string firstStepId, string trainerNpcId, string mapStepId, string reportStepId, string chestStepId)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml"));
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type.Equals("class", StringComparison.OrdinalIgnoreCase) && condition.Value == classId);

        Assert.Equal(firstStepId, runtime.CurrentStepId);
        string wrongTrainerNpcId = classId == "1" ? "f7732987-a055-4f00-a88e-7996baaba927" : "d72edf22-b0b0-4026-858e-2a9aef82b4d5";
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", wrongTrainerNpcId)).Matched);
        Assert.Equal("speak-with-sir-benitt", runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).CurrentStepId);

        QuestDirectorProgressResult benitt = runtime.ApplyObjectiveSignal(new("interact-npc", "5c8055d3-f1fc-4380-bb1f-10bc8c21df1d"));
        Assert.Equal(mapStepId, benitt.CurrentStepId);
        Assert.Contains(benitt.Actions, action => action.Type == "give-item" && action.Value == "albion_church_epic_25_scout_map");
        Assert.False(runtime.ApplyObjectiveSignal(new("deliver-item", wrongTrainerNpcId, ItemId: "albion_church_epic_25_scout_map")).Matched);
        QuestDirectorProgressResult map = runtime.ApplyObjectiveSignal(new("deliver-item", trainerNpcId, ItemId: "albion_church_epic_25_scout_map"));
        Assert.Equal("speak-with-sir-gwyn", map.CurrentStepId);
        Assert.Contains(map.Actions, action => action.Type == "remove-item" && action.Value == "albion_church_epic_25_scout_map" && action.Amount == 1);

        QuestDirectorProgressResult gwyn = runtime.ApplyObjectiveSignal(new("interact-npc", "5c337c93-2ec0-4e42-889c-dd5f91a66847"));
        Assert.Equal(reportStepId, gwyn.CurrentStepId);
        Assert.Equal("speak-with-sar-aldar", runtime.ApplyObjectiveSignal(new("interact-npc", trainerNpcId)).CurrentStepId);
        Assert.Equal("defeat-aricoer", runtime.ApplyObjectiveSignal(new("interact-npc", "2fa89236-6d37-47ca-baf5-785db5f42137")).CurrentStepId);
        QuestDirectorProgressResult kill = runtime.ApplyObjectiveSignal(new("kill", "5727ef87-4521-495b-9022-8f39815a5c2f"));
        Assert.Equal(chestStepId, kill.CurrentStepId);
        Assert.Contains(kill.Actions, action => action.Type == "give-item" && action.Value == "albion_church_epic_25_aricoer_chest");
        QuestDirectorProgressResult chest = runtime.ApplyObjectiveSignal(new("deliver-item", trainerNpcId, ItemId: "albion_church_epic_25_aricoer_chest"));
        Assert.True(chest.StepCompleted);
        Assert.Contains(chest.Actions, action => action.Type == "remove-item" && action.Value == "albion_church_epic_25_aricoer_chest" && action.Amount == 1);
        Assert.Contains(chest.Actions, action => action.Type == "complete-quest");
    }

    [Fact]
    public void PointOfReasonDialogueIsSubstantialAndPlayerTextHasNoTechnicalMarkup()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        XDocument xml = XDocument.Load(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-25-point-of-reason.quest.xml"));

        Assert.All(xml.Descendants().Where(element => element.Name.LocalName is "say" or "say-to-player" or "dialogue"), dialogue =>
            Assert.True(dialogue.Value.Length >= 400, $"Dialogue is only {dialogue.Value.Length} characters."));
        Assert.DoesNotContain(xml.Descendants().Where(element => element.Name.LocalName is not "say" and not "say-to-player" and not "dialogue"), element => element.Value.Contains('[') || element.Value.Contains(']'));
        Assert.DoesNotContain(xml.Descendants().Where(element => element.Name.LocalName is "goal" or "description" or "summary" or "story"), element =>
            Regex.IsMatch(element.Value, "whisper-npc|on-whisper|objective event|UUID|template ID|region ID", RegexOptions.IgnoreCase));
    }

    [Fact]
    public void ChainsOfDeathPreservesTheCapturedTwoFigurineDeceptionAndSeparateAwards()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-30-chains-of-death.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-30-chains-of-death.quest.xml"));

        Assert.Equal("f7732987-a055-4f00-a88e-7996baaba927", definition.StartNpcId);
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "85b3468b-5b92-4c69-80fa-790bf0ae3d22" && objective.ItemId == "albion_church_epic_30_bone_figurine");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "interact-npc" && objective.Target == "e3e32ca3-d761-4cde-a6bf-f3f50162cb0e");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "35ce1739-2385-4e8a-8643-d81bcd621170" && objective.ItemId == "albion_church_epic_30_bone_figurine");
        Assert.Contains(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "deliver-item" && objective.Target == "35ce1739-2385-4e8a-8643-d81bcd621170" && objective.ItemId == "quest_blessed_figurine");
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.Objectives), objective => objective.Type == "kill" && objective.Target == "35ce1739-2385-4e8a-8643-d81bcd621170");
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-experience" && action.Amount == 115017637);
        Assert.Contains(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "grant-money" && action.Amount == 9000);
        Assert.True(definition.Rewards.Experience >= 28754409);
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_30_symbol_of_faith" && reward.ClassName == "6");
        Assert.Contains(definition.Rewards.Items, reward => reward.ItemId == "albion_church_epic_30_blessed_vindicators" && reward.ClassName == "1");
        Assert.DoesNotContain("Canon Aldous", definition.Story, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lidmann Halsey", definition.Story, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GenericEnemiesAcrossCheckedInQuestsUseNameMatching()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string questDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest");
        HashSet<string> nameMatchedKills = Directory
            .GetFiles(questDirectory, "*.quest.xml", SearchOption.AllDirectories)
            .Select(QuestDirectorXmlLoader.LoadFile)
            .SelectMany(quest => quest.Steps)
            .SelectMany(step => step.Objectives)
            .Where(objective => objective.Type == "kill" && objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase))
            .Select(objective => objective.Target)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] expectedGenericEnemies =
        [
            "hobgoblin prankster", "lair guard", "forgotten promise",
            "Executioner", "Savant", "Whisperer", "Vendo Snake Charmer", "goblin advisor",
            "Vendo Savager"
        ];

        Assert.All(expectedGenericEnemies, enemy => Assert.Contains(enemy, nameMatchedKills));
    }

    [Fact]
    public void AllCheckedInQuestDirectorXmlFilesParseAndHaveUniqueIds()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string questDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest");
        string[] paths = Directory.GetFiles(questDirectory, "*.quest.xml", SearchOption.AllDirectories);
        QuestDirectorDefinition[] definitions = paths.Select(QuestDirectorXmlLoader.LoadFile).ToArray();

        Assert.NotEmpty(definitions);
        Assert.Equal(definitions.Length, definitions.Select(definition => definition.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void ScriptOwnedQuestNpcBehaviorsCanOmitRedundantDirectorIds()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null &&
               (!Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")) ||
                !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "npc"))))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string directorRoot = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director");
        HashSet<string> directorIds = Directory
            .GetFiles(Path.Combine(directorRoot, "npc"), "*.npc.xml", SearchOption.AllDirectories)
            .Select(path => (string?)XDocument.Load(path).Root?.Attribute("id"))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        int scriptedBehaviorCount = 0;
        int redundantDirectorIdCount = 0;
        foreach (string path in Directory.GetFiles(Path.Combine(directorRoot, "quest"), "*.quest.xml", SearchOption.AllDirectories))
        {
            XDocument document = XDocument.Load(path);
            foreach (XElement npc in document.Descendants("npc-behaviors").Elements("npc"))
            {
                string? npcId = (string?)npc.Attribute("npcId");
                if (string.IsNullOrWhiteSpace(npcId) || !directorIds.Contains(npcId))
                    continue;

                scriptedBehaviorCount++;
                string? directorId = (string?)npc.Attribute("directorId");
                Assert.True(string.IsNullOrWhiteSpace(directorId) || string.Equals(npcId, directorId, StringComparison.OrdinalIgnoreCase));
                if (string.Equals(npcId, directorId, StringComparison.OrdinalIgnoreCase))
                    redundantDirectorIdCount++;
            }
        }

        Assert.NotEqual(0, scriptedBehaviorCount);
        Assert.Equal(0, redundantDirectorIdCount);
    }

    [Fact]
    public void ScriptOwnedQuestNpcBehaviorInfersDirectorIdWhenRegistryMatches()
    {
        QuestDirectorNpcBehavior behavior = new("scripted-npc", string.Empty, Array.Empty<NpcDirectorEventDefinition>());

        Assert.Equal("scripted-npc", QuestDirectorCompiledDefinition.ResolveDirectorId(behavior, id => id == "scripted-npc"));
        Assert.Empty(QuestDirectorCompiledDefinition.ResolveDirectorId(behavior, _ => false));
    }

    [Fact]
    public void RealmDirectorChainsRunFromLevelOneToLevelFiftyWithConsistentHandoffs()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string questDirectory = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest");
        Dictionary<string, QuestDirectorDefinition> definitions = Directory
            .GetFiles(questDirectory, "*.quest.xml", SearchOption.AllDirectories)
            .Select(QuestDirectorXmlLoader.LoadFile)
            .ToDictionary(definition => definition.Id, StringComparer.OrdinalIgnoreCase);

        AssertChain("learn-to-dig-albion", "albion-50-judgment-western-march");
        AssertChain("learn-to-dig-midgard", "midgard-50-roads-answer-back");
        AssertChain("learn-to-dig-hibernia", "hibernia-50-hall-half-geas");

        void AssertChain(string firstId, string finalId)
        {
            QuestDirectorDefinition current = definitions[firstId];
            Assert.Equal(1, current.MinLevel);
            HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);

            while (!string.IsNullOrWhiteSpace(current.NextQuestId))
            {
                Assert.True(visited.Add(current.Id), $"Quest chain contains a cycle at '{current.Id}'.");
                Assert.True(definitions.TryGetValue(current.NextQuestId, out QuestDirectorDefinition? next),
                    $"Quest '{current.Id}' points to missing next quest '{current.NextQuestId}'.");
                Assert.True(next.MinLevel >= current.MinLevel,
                    $"Quest '{next.Id}' unlocks below its predecessor '{current.Id}'.");
                Assert.Contains(next.Eligibility, eligibility =>
                    eligibility.Type.Equals("quest-completed", StringComparison.OrdinalIgnoreCase) &&
                    eligibility.Value.Equals(current.Id, StringComparison.OrdinalIgnoreCase) ||
                    eligibility.Type.Equals("quest-completed-any", StringComparison.OrdinalIgnoreCase) &&
                    eligibility.Value.Split(',', StringSplitOptions.TrimEntries).Contains(current.Id, StringComparer.OrdinalIgnoreCase));
                Assert.Equal(50, current.MaxLevel);
                current = next;
            }

            Assert.Equal(finalId, current.Id);
            Assert.Equal(50, current.MinLevel);
            Assert.Equal(50, current.MaxLevel);
        }
    }

    [Fact]
    public void EpicProloguesContinueThroughTheirClassicLevelFiftyChapter()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue");
        string[] paths = Directory.GetFiles(root, "*.quest.xml", SearchOption.AllDirectories);

        foreach (string path in paths)
        {
            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
            Assert.InRange(definition.MinLevel, 7, 50);
            if (definition.MinLevel == 30)
                Assert.False(string.IsNullOrWhiteSpace(definition.NextQuestId));
            if (definition.MinLevel == 50)
                Assert.True(string.IsNullOrWhiteSpace(definition.NextQuestId));
        }
    }

    [Fact]
    public void EveryConfiguredContinuationAcceptsItsPredecessor()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string root = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest");
        Dictionary<string, QuestDirectorDefinition> definitions = Directory
            .GetFiles(root, "*.quest.xml", SearchOption.AllDirectories)
            .Select(QuestDirectorXmlLoader.LoadFile)
            .ToDictionary(definition => definition.Id, StringComparer.OrdinalIgnoreCase);

        foreach (QuestDirectorDefinition predecessor in definitions.Values)
        {
            if (string.IsNullOrWhiteSpace(predecessor.NextQuestId)) continue;
            Assert.True(definitions.TryGetValue(predecessor.NextQuestId, out QuestDirectorDefinition? continuation),
                $"Quest '{predecessor.Id}' points to missing next quest '{predecessor.NextQuestId}'.");
            Assert.Contains(continuation.Eligibility, condition =>
                condition.Type.Equals("quest-completed", StringComparison.OrdinalIgnoreCase) &&
                condition.Value.Equals(predecessor.Id, StringComparison.OrdinalIgnoreCase) ||
                condition.Type.Equals("quest-completed-any", StringComparison.OrdinalIgnoreCase) &&
                condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Contains(predecessor.Id, StringComparer.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void EpicQuestPlayerTextIsCompleteAndContainsNoImplementationDetails()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string[] paths = Directory.GetFiles(
            Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic"),
            "*.quest.xml",
            SearchOption.AllDirectories);
        Assert.Equal(134, paths.Length); // 123 classic chapters plus eleven distinct or nested quest definitions.

        Regex implementationDetail = new(
            @"\b(?:Blackthorn|Quest Director|NPC Director|adaptation|institution(?:al)?|npcId|mobId|areaId)\b|\bepic-(?:albion|midgard|hibernia)-|\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (string path in paths)
        {
            QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
            Assert.False(string.IsNullOrWhiteSpace(definition.Summary), $"{path} has no player-facing summary.");
            Assert.False(string.IsNullOrWhiteSpace(definition.Story), $"{path} has no player-facing story.");
            Assert.NotEmpty(definition.Steps);
            Assert.All(definition.Steps, step =>
            {
                Assert.False(string.IsNullOrWhiteSpace(step.Title), $"{path} step '{step.Id}' has no title.");
                Assert.False(string.IsNullOrWhiteSpace(step.Description), $"{path} step '{step.Id}' has no description.");
                Assert.False(string.IsNullOrWhiteSpace(step.Goal), $"{path} step '{step.Id}' has no short goal.");
                Assert.True(step.Goal.Length <= 94, $"{path} step '{step.Id}' has a goal longer than 94 characters before the 'Goal: ' prefix.");
                Assert.DoesNotContain(step.Goal.Trim(), step.Description, StringComparison.OrdinalIgnoreCase);
            });

            XDocument document = XDocument.Load(path);
            IEnumerable<XText> playerText = document.DescendantNodes().OfType<XText>()
                .Where(node => !node.Ancestors("notes").Any())
                .Where(node => !string.IsNullOrWhiteSpace(node.Value));
            foreach (XText text in playerText)
                Assert.False(implementationDetail.IsMatch(text.Value), $"{path} leaks an implementation detail in player text: '{text.Value.Trim()}'");
        }
    }

    [Fact]
    public void EpicDirectorContentNeverPlacesActorsInShroudedIsles()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string directorRoot = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director");
        string[] roots =
        [
            Path.Combine(directorRoot, "quest", "epic"),
            Path.Combine(directorRoot, "npc", "epic")
        ];
        HashSet<string> shroudedIslesRegionIds = ["51", "151", "181"];
        HashSet<string> removedShroudedIslesNpcIds =
        [
            "05c51f29-69c6-4f2c-b29a-fd096e949941", "599cc449-7e45-4b53-828f-dc3cde6e12ed",
            "90ecf445-60aa-4a33-acf2-3f5eab52a7ea", "db432e47-4e04-44a7-b0c3-2cec37c683d3",
            "65c7786c-a0aa-4506-8192-bccc4643ee8d", "ce6b19ab-325d-4ac4-adde-154d6858728c",
            "7a12324f-6ea6-42ac-80e6-a403be684b90", "7fdb6833-9101-4ae9-a43b-bab344636b85",
            "79852723-5344-4b1f-89d3-22cd5227c53d", "ecba2238-7966-410a-be82-2ae2e3610385",
            "0e464505-384d-43d0-9fc0-0ee78b2fe7c7", "1572ff47-2ab2-4038-ab07-282a8452554a",
            "2e3fbeea-83e1-42ad-86f2-96756d4d340d", "109f2fb1-67ee-40f9-8f9f-5042be973567",
            "100030893"
        ];
        Regex shroudedIslesPlace = new(
            @"\b(?:Shrouded Isles|Gothwaite|Caer Gothwaite|Wearyall|Avalon Isle|Dales of Devwy|Caldey|Gwyddneau|Caer Sidi|Aegirhamn|Aegir's Landing|Dellingstad|Bjarken|Hagall|Gripklosa|Faraheim|Iarnwood|Modernagrav|Trollheim|Tuscaran|Domnann|Necht|Droighaid|Aalid Feie|Valley of Bri Leith|Bri Leith|Caille|Treibh Caillte|World's End|Hy Brasil|Galladoria)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (string path in roots.SelectMany(root => Directory.GetFiles(root, "*.xml", SearchOption.AllDirectories)))
        {
            XDocument document = XDocument.Load(path);
            foreach (XAttribute regionId in document.Root!.DescendantsAndSelf().Attributes("regionId"))
                Assert.DoesNotContain(regionId.Value, shroudedIslesRegionIds);

            foreach (XAttribute reference in document.Root.DescendantsAndSelf().Attributes())
                Assert.DoesNotContain(reference.Value, removedShroudedIslesNpcIds);

            foreach (XElement spawn in document.Descendants("spawn").Where(element => (string?)element.Attribute("regionId") == "241"))
            {
                int x = (int)spawn.Attribute("x")!;
                int y = (int)spawn.Attribute("y")!;
                bool insideBriLeith = x >= 385024 && x < 450560 && y >= 483328 && y < 548864;
                Assert.False(insideBriLeith, $"{path} places an actor inside the Valley of Bri Leith bounds ({x}, {y}).");
            }

            document.Root?.Element("notes")?.Remove();
            Assert.False(shroudedIslesPlace.IsMatch(document.ToString()), $"{path} references a Shrouded Isles location.");
        }
    }

    [Fact]
    public void EpicProloguesDoNotRegressToTheGenericEvidenceLoop()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string[] paths = Directory.GetFiles(
            Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue"),
            "*.quest.xml",
            SearchOption.AllDirectories);
        Assert.Equal(134, paths.Length); // 123 classic chapters plus eleven distinct or nested quest definitions.

        List<string> objectivePatterns = [];
        foreach (string path in paths)
        {
            XDocument document = XDocument.Load(path);
            string playerText = string.Join(" ", document.DescendantNodes().OfType<XText>().Select(text => text.Value));
            Assert.DoesNotContain("Make the Proof Answer", playerText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Evidence yields its secret", playerText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Evidence</item>", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);

            string pattern = string.Join(">", document
                .Descendants("objectives")
                .SelectMany(objectives => objectives.Elements())
                .Select(objective => objective.Name.LocalName));
            objectivePatterns.Add(pattern);
        }

        Assert.True(objectivePatterns.Distinct(StringComparer.Ordinal).Count() >= 6,
            "Epic prologues must retain multiple adventure structures instead of one universal objective loop.");
    }

    [Fact]
    public void EveryEpicWhisperObjectiveHasDistinctAuthoredNpcDialogue()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !Directory.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        string[] paths = Directory.GetFiles(
            Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic"),
            "*.quest.xml",
            SearchOption.AllDirectories);
        List<string> prompts = [];

        foreach (string path in paths)
        {
            XDocument document = XDocument.Load(path);
            foreach (XElement objective in document.Descendants("whisper-npc"))
            {
                string phrase = (string)objective.Attribute("phrase") ?? string.Empty;
                string prompt = (string)objective.Attribute("prompt") ?? string.Empty;
                Assert.False(string.IsNullOrWhiteSpace(prompt), $"{path} does not teach whisper phrase '[{phrase}]' in NPC dialogue.");
                Assert.Contains($"[{phrase}]", prompt, StringComparison.OrdinalIgnoreCase);
                prompts.Add(prompt);
            }
        }

        Assert.NotEmpty(prompts);
        Assert.Equal(prompts.Count, prompts.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void NpcDirectorKillsUseTheStableDefinitionIdForQuestCredit()
    {
        GameNPC npc = new();
        npc.SetOwnBrain(new NpcDirectorBrain(new NpcDirectorDefinition { Id = "epic-scripted-boss" }));

        Assert.Equal("epic-scripted-boss", QuestDirectorNpcBehaviorService.GetKillObjectiveTarget(npc));
    }

    [Fact]
    public void AlbionFriarMatchesNamedRealmAndClassEligibility()
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-director-eligibility-test", Language = "EN", Characters = [] }
        };
        DbCoreCharacter character = new() { Level = 7, Realm = (int)eRealm.Albion, Class = (int)eCharacterClass.Friar, Race = (int)eRace.Briton };
        GamePlayer player = new(client, character);
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Friar));

        Assert.True(QuestDirectorConditionEvaluator.Matches(player, new QuestDirectorCondition("realm", "", "Albion", 0, 0, false)));
        Assert.True(QuestDirectorConditionEvaluator.Matches(player, new QuestDirectorCondition("class-any", "", "Armsman, Friar, Scout, Theurgist", 0, 0, false)));
    }

    [Fact]
    public void LevelConditionMatchesPlayersAboveTheRequestedLevel()
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-director-level-condition-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter { Level = 50, Realm = (int)eRealm.Midgard, Class = (int)eCharacterClass.Runemaster, Race = (int)eRace.Dwarf });

        Assert.True(QuestDirectorConditionEvaluator.Matches(player, new QuestDirectorCondition("level", "", "20", 0, 0, false)));
    }

    [Fact]
    public void QuestStepEligibilityMatchesOnlyTheRequestedActiveStep()
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-step-eligibility-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter { Level = 15, Realm = (int)eRealm.Midgard, Class = (int)eCharacterClass.Runemaster, Race = (int)eRace.Dwarf });
        QuestDirectorDefinition parent = QuestDirectorXmlLoader.Parse("""
            <quest id="grenlock" version="1" name="Grenlock" startNpcId="giver" minLevel="15" maxLevel="50">
              <summary>Parent.</summary><story>Parent.</story>
              <steps>
                <step id="first"><description>First.</description><objectives><timer duration="00:00:01" /></objectives></step>
                <step id="second"><description>Second.</description><objectives><timer duration="00:00:01" /></objectives></step>
              </steps>
              <rewards experience="1" />
            </quest>
            """);
        QuestDirectorRuntimeState runtime = new(parent);
        QuestDirectorNpcBehaviorService.Attach(player, runtime);

        QuestDirectorCondition condition = new("quest-step", "second", "grenlock", 0, 0, false);
        Assert.False(QuestDirectorConditionEvaluator.Matches(player, condition));
        Assert.True(runtime.TrySetCurrentStep("second"));
        Assert.True(QuestDirectorConditionEvaluator.Matches(player, condition));
        Assert.True(runtime.TrySetCurrentStep("first"));
        Assert.False(QuestDirectorConditionEvaluator.Matches(player, condition));

        QuestDirectorNpcBehaviorService.Detach(player, runtime);
    }

    [Fact]
    public void AttachingQuestRuntimeUsesOnlyEventsValidForAPlayer()
    {
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-director-attach-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter { Level = 7, Realm = (int)eRealm.Albion, Class = (int)eCharacterClass.Friar, Race = (int)eRace.Briton });
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(Valid));

        Exception exception = Record.Exception(() => QuestDirectorNpcBehaviorService.Attach(player, runtime));

        Assert.Null(exception);
        QuestDirectorNpcBehaviorService.Detach(player, runtime);
    }

    [Fact] public void OfferResponseHooksParseAndAcceptStateRunsBeforeTheFirstStep()
    {
        string xml = Valid.Replace(
            "<state>",
            "<on-accept><set-state target=\"accepted\" value=\"yes\" /><message>Welcome.</message></on-accept><on-decline><message>Perhaps later.</message></on-decline><state>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(2, definition.OnAccept.Count);
        Assert.Single(definition.OnDecline);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Equal("yes", runtime.Variables["accepted"]);
    }

    [Theory]
    [InlineData("on-accept", "complete-quest")]
    [InlineData("on-accept", "fail-quest")]
    [InlineData("on-decline", "set-state")]
    [InlineData("on-decline", "start-timer")]
    [InlineData("on-decline", "abandon-quest")]
    public void RejectsInvalidOfferResponseActions(string hook, string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<state>", $"<{hook}><{action} /></{hook}><state>")));

    [Fact] public void CollectsDatabaseReferencesAcrossQuestAndInlineNpcLogic()
    {
        string xml = Valid
            .Replace("<state>", "<eligibility><quest-completed questId=\"previous\" /><quest-step questId=\"step-parent\" stepId=\"gate\" /><has-item itemId=\"key\" /><in-area value=\"keep\" /><near-npc value=\"scout\" /></eligibility><state>")
            .Replace("<on-interact><actions>", "<on-interact><conditions><db-path-exists pathId=\"patrol-a\" /></conditions><actions><cast spellId=\"42\" /><spawn-npc-template templateId=\"77\" /><follow-db-path pathId=\"patrol-b\" />")
            .Replace("<on-whisper phrase=\"Oath\">", "<on-receive-item itemId=\"token\">")
            .Replace("</on-whisper>", "</on-receive-item>");
        xml = xml.Replace("</on-complete>", "<dialogue>The oath is recorded.</dialogue></on-complete>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorReferenceRequirements required = QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition>(StringComparer.OrdinalIgnoreCase) { [definition.Id] = definition });

        Assert.Contains("giver", required.Givers);
        Assert.Contains("scout", required.Npcs);
        Assert.Contains("key", required.Items);
        Assert.Contains("step-parent", required.Quests);
        Assert.Contains("token", required.Items);
        Assert.Contains("reward", required.Items);
        Assert.Contains("keep", required.Areas);
        Assert.Contains("previous", required.Quests);
        Assert.Contains("patrol-a", required.Paths);
        Assert.Contains("patrol-b", required.Paths);
        Assert.Contains(42, required.Spells);
        Assert.Contains(77, required.NpcTemplates);
    }

    [Fact] public void RejectsDuplicateQuestItemDefinitions() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("</items>", "<item id=\"hobgoblin_whisker\" model=\"394\" name=\"Duplicate\" /></items>")));

    [Fact] public void RejectsDuplicateRewardItems() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("</rewards>", "<item itemId=\"reward\" count=\"2\" choice=\"true\" /></rewards>")));

    [Fact]
    public void AllowsTheSameFixedRewardForDifferentClasses()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "itemId=\"reward\" count=\"1\"",
            "itemId=\"reward\" count=\"1\" class=\"8\" /><item itemId=\"reward\" count=\"1\" class=\"7\""));

        Assert.Equal(2, definition.Rewards.Items.Count);
    }

    [Fact]
    public void ParsesClassFilteredFixedRewards()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(
            Valid.Replace("itemId=\"reward\" count=\"1\"", "itemId=\"reward\" count=\"1\" class=\"2\""));

        QuestDirectorRewardItem reward = Assert.Single(definition.Rewards.Items);
        Assert.Equal("2", reward.ClassName);
        Assert.False(reward.Choice);
    }

    [Fact]
    public void ParsesClassFilteredChoiceRewards()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace(
            "itemId=\"reward\" count=\"1\"",
            "itemId=\"reward\" count=\"1\" choice=\"true\" class=\"2\""));

        QuestDirectorRewardItem reward = Assert.Single(definition.Rewards.Items);
        Assert.Equal("2", reward.ClassName);
        Assert.True(reward.Choice);
    }

    [Fact] public void ParsesAndAppliesQuestAbandonCleanup()
    {
        string xml = Valid.Replace(
            "<rewards experience=\"100\">",
            "<on-abandon><set-state target=\"cleanup\" value=\"done\" /><remove-item itemId=\"hobgoblin_whisker\" count=\"1\" /><message>The oath is released.</message></on-abandon><rewards experience=\"100\">");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(3, definition.OnAbandon.Count);
        Assert.Contains("hobgoblin_whisker", QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition> { [definition.Id] = definition }).Items);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.True(runtime.Abandon());
        Assert.Equal(QuestDirectorRuntimeStatus.Abandoned, runtime.Status);
        Assert.Equal("done", runtime.Variables["cleanup"]);
    }

    [Theory]
    [InlineData("complete-quest")]
    [InlineData("fail-quest")]
    [InlineData("abandon-quest")]
    public void RejectsRecursiveTerminalActionsInAbandonHook(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<rewards experience=\"100\">", $"<on-abandon><{action} /></on-abandon><rewards experience=\"100\">")));

    [Fact] public void NamedTimerActionsDriveOnlyTheirMatchingTimerObjective()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<timer target=\"ambush-delay\" duration=\"00:00:02\" />")
            .Replace("<objectives>", "<on-start><start-timer target=\"ambush-delay\" value=\"00:00:02\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorAction timer = Assert.Single(definition.Steps[0].OnStart);
        Assert.Equal("ambush-delay", timer.Target);
        Assert.Equal("00:00:02", timer.Value);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.False(runtime.ApplyObjectiveSignal(new("timer", "different", Amount: 2000)).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("timer", "ambush-delay", Amount: 2000)).ObjectiveCompleted);
    }

    [Theory]
    [InlineData("<start-timer value=\"00:00:02\" />")]
    [InlineData("<start-timer target=\"delay\" value=\"nope\" />")]
    [InlineData("<start-timer target=\"delay\" value=\"00:00:00\" />")]
    public void RejectsMalformedNamedTimers(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<objectives>", $"<on-start>{action}</on-start><objectives>", StringComparison.Ordinal)));

    [Fact] public void AbandonCompletionActionStillAppliesRootCleanup()
    {
        string xml = Valid
            .Replace("<set-state target=\"choice\" value=\"sworn\" />", "<abandon-quest />")
            .Replace("<rewards experience=\"100\">", "<on-abandon><set-state target=\"cleanup\" value=\"done\" /></on-abandon><rewards experience=\"100\">");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.True(result.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.Abandoned, runtime.Status);
        runtime.ApplyAbandonCleanup();
        Assert.Equal("done", runtime.Variables["cleanup"]);
    }

    [Fact] public void UnknownBlockHasLineAwareDiagnostic()
    {
        QuestDirectorLoadException ex = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<teleport x=\"1\" />"), "bad.quest.xml"));
        Assert.Contains("bad.quest.xml(", ex.Message); Assert.True(ex.Line > 0);
    }

    [Theory]
    [InlineData("<whisper-npc npcId=\"giver\" />")]
    [InlineData("<collect-item count=\"1\" />")]
    [InlineData("<use-command />")]
    [InlineData("<deliver-item npcId=\"giver\" />")]
    [InlineData("<enter-area />")]
    [InlineData("<timer />")]
    [InlineData("<timer duration=\"00:00:00\" />")]
    public void RejectsObjectivesMissingRequiredContractFields(string objective) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", objective)));

    [Theory]
    [InlineData("<level />")]
    [InlineData("<level value=\"51\" />")]
    [InlineData("<state-is value=\"ready\" />")]
    [InlineData("<has-item count=\"0\" />")]
    public void RejectsConditionsMissingRequiredContractFields(string condition) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<state>", $"<eligibility>{condition}</eligibility><state>")));

    [Theory]
    [InlineData("<say>Hello.</say>")]
    [InlineData("<give-item count=\"1\" />")]
    [InlineData("<set-state target=\"phase\" />")]
    [InlineData("<clear-state />")]
    [InlineData("<follow-db-path pathId=\"route\" />")]
    public void RejectsActionsMissingRequiredContractFields(string action) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace("<set-state target=\"choice\" value=\"sworn\" />", action)));

    [Theory]
    [InlineData("</story>", "<story>Duplicate.</story>")]
    [InlineData("</objectives>", "<objectives><timer duration=\"00:00:01\" /></objectives>")]
    [InlineData("</on-complete>", "<on-complete><message>Duplicate.</message></on-complete>")]
    public void RejectsDuplicateSingletonContainers(string marker, string duplicate) =>
        Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(
            Valid.Replace(marker, marker + duplicate, StringComparison.Ordinal)));

    [Fact] public void RejectsRawMovementCoordinates() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<quest id=", "<quest x=\"1\" id=")));

    [Fact] public void RejectsUnsupportedAmbientQuestNpcEvents() => Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<on-interact>", "<on-spawn>").Replace("</on-interact>", "</on-spawn>")));

    [Fact] public void ParsesGenericKillObjectiveWithoutMobId()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill count=\"3\" />");
        QuestDirectorObjective objective = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].Objectives);
        Assert.Equal("kill", objective.Type);
        Assert.Empty(objective.Target);
        Assert.Equal(3, objective.Count);
    }

    [Fact] public void ParsesAndProgressesUseCommandObjective()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<use-command command=\"dig\" />");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorObjective objective = Assert.Single(definition.Steps[0].Objectives);
        Assert.Equal("use-command", objective.Type);
        Assert.Equal("dig", objective.Target);

        QuestDirectorRuntimeState runtime = new(definition);
        Assert.False(runtime.ApplyObjectiveSignal(new("use-command", "search")).Matched);
        Assert.True(runtime.ApplyObjectiveSignal(new("use-command", "dig")).QuestCompleted);
    }

    [Fact] public void ParsesPlayEffectQuestAction()
    {
        string xml = Valid.Replace("<set-state target=\"choice\" value=\"sworn\" />", "<play-effect target=\"giver\" effectId=\"7011\" />");
        QuestDirectorAction action = Assert.Single(QuestDirectorXmlLoader.Parse(xml).Steps[0].OnComplete);
        Assert.Equal("play-effect", action.Type);
        Assert.Equal("giver", action.Target);
        Assert.Equal("7011", action.Value);
    }

    [Fact] public void ParsesNpcDirectorReferenceWithOptionalInlineLogic()
    {
        QuestDirectorDefinition referenced = QuestDirectorXmlLoader.Parse(Valid.Replace("<npc npcId=\"giver\">", "<npc npcId=\"giver\" directorId=\"village-sage\">"));
        Assert.Equal("village-sage", Assert.Single(referenced.Steps[0].NpcBehaviors).DirectorId);

        QuestDirectorDefinition referenceOnly = QuestDirectorXmlLoader.Parse(Valid
            .Replace("<npc npcId=\"giver\"><on-interact><actions><say-to-player target=\"event-player\">Ask about the [Oath].</say-to-player></actions></on-interact><on-whisper phrase=\"Oath\"><actions><emote name=\"Bow\" /><say-to-player target=\"event-player\">You remembered.</say-to-player></actions></on-whisper></npc>", "<npc npcId=\"giver\" directorId=\"village-sage\" />")
            .Replace("</on-complete>", "<dialogue>The referenced sage answers.</dialogue></on-complete>"));
        Assert.Empty(Assert.Single(referenceOnly.Steps[0].NpcBehaviors).Events);
    }

    [Fact] public void RejectsDelayedQuestNpcActionsUntilPlayerScopedTicksExist()
    {
        QuestDirectorLoadException ex = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(Valid.Replace("<say-to-player target=\"event-player\">Ask", "<start-attack target=\"event-player\" delay=\"1s\" /><say-to-player target=\"event-player\">Ask")));
        Assert.Contains("cannot use delay", ex.Message);
    }

    [Fact] public void RuntimeStepChangeControlsTheImplicitNpcBehaviorScope()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid.Replace("</steps>", "<step id=\"later\"><description>Later.</description><objectives><timer duration=\"00:00:01\" /></objectives></step></steps>"));
        QuestDirectorRuntimeState runtime = new(definition);
        Assert.Single(definition.Steps[0].NpcBehaviors); Assert.Equal("talk", runtime.CurrentStepId);
        Assert.True(runtime.TrySetCurrentStep("later")); Assert.Equal("later", runtime.CurrentStepId); Assert.Empty(definition.Steps[1].NpcBehaviors);
    }

    [Fact] public void RuntimeProgressesCountedObjectivesAndCarriesOrderedStepActions()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf\" count=\"2\" />")
            .Replace("</steps>", "<step id=\"return\"><title>Return</title><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-start><message>Return to the giver.</message></on-start><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult ignored = runtime.ApplyObjectiveSignal(new("kill", "boar"));
        Assert.False(ignored.Matched);
        Assert.Equal("talk", runtime.CurrentStepId);

        QuestDirectorProgressResult first = runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        Assert.True(first.Matched); Assert.False(first.ObjectiveCompleted); Assert.Equal(1, first.Progress); Assert.Equal(2, first.Required);

        QuestDirectorProgressResult second = runtime.ApplyObjectiveSignal(new("kill", "wolf"));
        Assert.True(second.StepCompleted); Assert.False(second.QuestCompleted); Assert.Equal("talk", second.PreviousStepId); Assert.Equal("return", second.CurrentStepId);
        Assert.Contains(second.Actions, action => action.Type == "set-state");
        Assert.Equal("sworn", runtime.Variables["choice"]);
        Assert.Contains(second.Actions, action => action.Type == "message" && action.Text == "Return to the giver.");

        QuestDirectorProgressResult finish = runtime.ApplyObjectiveSignal(new("interact-npc", "giver"));
        Assert.True(finish.QuestCompleted); Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);
        Assert.True(runtime.CompleteRewardDelivery()); Assert.Equal(QuestDirectorRuntimeStatus.Completed, runtime.Status);
        Assert.False(runtime.ApplyObjectiveSignal(new("interact-npc", "giver")).Matched);
    }

    [Fact] public void RuntimeMatchesWhispersCaseInsensitivelyAndTimersByMilliseconds()
    {
        QuestDirectorRuntimeState whisper = new(QuestDirectorXmlLoader.Parse(Valid));
        Assert.True(whisper.ApplyObjectiveSignal(new("whisper-npc", "GIVER", Phrase: "oath")).QuestCompleted);

        QuestDirectorDefinition timerDefinition = QuestDirectorXmlLoader.Parse(Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<timer duration=\"00:00:02\" />"));
        QuestDirectorRuntimeState timer = new(timerDefinition);
        Assert.False(timer.ApplyObjectiveSignal(new("timer", Amount: 750)).ObjectiveCompleted);
        QuestDirectorProgressResult completed = timer.ApplyObjectiveSignal(new("timer", Amount: 1250));
        Assert.True(completed.QuestCompleted); Assert.Equal(2000, completed.Progress);
    }

    [Fact] public void RuntimeRequiresEveryObjectiveBeforeCompletingTheStep()
    {
        string xml = Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<kill mobId=\"wolf\" count=\"2\" /><collect-item itemId=\"token\" count=\"1\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult collected = runtime.ApplyObjectiveSignal(new("collect-item", ItemId: "token"));
        Assert.True(collected.ObjectiveCompleted);
        Assert.False(collected.StepCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.Active, runtime.Status);
        Assert.False(runtime.ApplyObjectiveSignal(new("kill", "wolf")).ObjectiveCompleted);
        Assert.True(runtime.ApplyObjectiveSignal(new("kill", "wolf")).QuestCompleted);
    }

    [Fact]
    public void RuntimeCanRequireAnyTwoOfFourQuestBranches()
    {
        string xml = Valid.Replace(
            "<step id=\"talk\">",
            "<step id=\"talk\" requiredObjectives=\"2\">").Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<quest-completed questId=\"wizard-lost\" /><quest-completed questId=\"barbaric-tales\" /><quest-completed questId=\"lisreens-plight\" /><quest-completed questId=\"forged-excellence\" />");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorStep step = Assert.Single(definition.Steps);
        Assert.Equal(2, step.RequiredObjectives);
        Assert.All(step.Objectives, objective => Assert.Equal("quest-completed", objective.Type));

        QuestDirectorRuntimeState runtime = new(definition);
        QuestDirectorProgressResult first = runtime.ApplyObjectiveSignal(new("quest-completed", "wizard-lost"));
        Assert.True(first.ObjectiveCompleted);
        Assert.False(first.StepCompleted);
        QuestDirectorProgressResult duplicate = runtime.ApplyObjectiveSignal(new("quest-completed", "wizard-lost"));
        Assert.True(duplicate.ObjectiveCompleted);
        Assert.False(duplicate.StepCompleted);
        QuestDirectorProgressResult second = runtime.ApplyObjectiveSignal(new("quest-completed", "lisreens-plight"));
        Assert.True(second.QuestCompleted);
        Assert.Contains("Complete any 2", new QuestDirectorRuntimeState(definition).GetPlayerStatusText());

        QuestDirectorReferenceRequirements references = QuestDirectorReferenceRequirements.Collect(
            new Dictionary<string, QuestDirectorDefinition> { [definition.Id] = definition });
        Assert.Contains("wizard-lost", references.Quests);
        Assert.Contains("forged-excellence", references.Quests);
    }

    [Fact]
    public void LoaderRejectsImpossibleRequiredObjectiveThreshold()
    {
        string xml = Valid.Replace("<step id=\"talk\">", "<step id=\"talk\" requiredObjectives=\"2\">");
        QuestDirectorLoadException ex = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));
        Assert.Contains("requiredObjectives", ex.Message);
    }

    [Fact] public void RuntimeBuildsAPlayerFacingStatusWithCountedProgress()
    {
        string xml = Valid.Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf-nipper\" count=\"5\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "wolf-nipper", Amount: 2));

        string status = runtime.GetPlayerStatusText();
        Assert.Contains("Quest — Swear the oath", status);
        Assert.Contains("Talk.", status);
        Assert.Contains("Defeat wolf-nipper (2/5).", status);
    }

    [Fact] public void RuntimeSkipsOptionalStepsWhoseConditionsDoNotMatch()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"secret\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"other\" /></conditions><description>Secret.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.True(result.StepCompleted);
        Assert.False(result.QuestCompleted);
        Assert.Equal("return", result.CurrentStepId);
    }

    [Fact] public void RuntimeEntersOptionalStepWhenItsConditionsMatch()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"secret\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"sworn\" /></conditions><description>Secret.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step></steps>");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.Equal("secret", result.CurrentStepId);
    }

    [Fact] public void RuntimeSkipsAnIneligibleOptionalFirstStepAtCreation()
    {
        string xml = Valid
            .Replace("<step id=\"talk\">", "<step id=\"talk\" optional=\"true\"><conditions><state-is name=\"choice\" value=\"already-sworn\" /></conditions>")
            .Replace("</steps>", "<step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-start><set-state target=\"entered\" value=\"return\" /></on-start><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step></steps>");

        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        Assert.Equal("return", runtime.CurrentStepId);
        Assert.Equal("return", runtime.Variables["entered"]);
    }

    [Fact] public void RuntimeUsesTheWorldConditionAdapterForOptionalSteps()
    {
        string xml = Valid
            .Replace("</steps>", "<step id=\"area-route\" optional=\"true\"><conditions><in-area value=\"fort-atla\" /></conditions><description>Area route.</description><objectives><timer duration=\"00:00:01\" /></objectives></step><step id=\"return\"><description>Return.</description><objectives><interact-npc npcId=\"giver\" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step></steps>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition, conditionEvaluator: condition =>
            condition.Type == "in-area" && condition.Value == "fort-atla");

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.Equal("area-route", result.CurrentStepId);
    }

    [Fact] public void RuntimeChoosesTheFirstMatchingConditionalTransitionBeforeFallback()
    {
        string branches = """
            <transitions>
              <transition to="bold"><conditions><state-is name="choice" value="sworn" /></conditions></transition>
              <transition to="safe" />
            </transitions>
            """;
        string tail = """
            <step id="bold"><title>Bold route</title><description>Take the bold route.</description><objectives><timer duration="00:00:01" /></objectives><transitions><transition to="finish" /></transitions></step>
            <step id="safe"><title>Safe route</title><description>Take the safe route.</description><objectives><timer duration="00:00:01" /></objectives><transitions><transition to="finish" /></transitions></step>
            <step id="finish"><title>Return</title><description>Return.</description><objectives><interact-npc npcId="giver" /></objectives><on-complete><dialogue>The giver accepts your report.</dialogue></on-complete></step>
            """;
        string xml = Valid.Replace("</on-complete></step></steps>", $"</on-complete>{branches}</step>{tail}</steps>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        Assert.Equal(2, definition.Steps[0].Transitions.Count);

        QuestDirectorRuntimeState matching = new(definition);
        Assert.Equal("bold", matching.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath")).CurrentStepId);

        string fallbackXml = xml.Replace(
            "<state-is name=\"choice\" value=\"sworn\" />",
            "<state-is name=\"choice\" value=\"never\" />");
        QuestDirectorRuntimeState fallback = new(QuestDirectorXmlLoader.Parse(fallbackXml));
        Assert.Equal("safe", fallback.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath")).CurrentStepId);
    }

    [Theory]
    [InlineData("<transitions><transition to=\"missing\" /></transitions>", "missing step")]
    [InlineData("<transitions><transition to=\"talk\" /></transitions>", "cycle")]
    [InlineData("<transitions><transition to=\"bold\"><conditions><state-is name=\"choice\" value=\"sworn\" /></conditions></transition></transitions>", "fallback")]
    public void StrictTransitionContractRejectsUnsafeGraphs(string transitions, string expected)
    {
        string extra = expected == "fallback"
            ? "<step id=\"bold\"><description>Bold.</description><objectives><timer duration=\"00:00:01\" /></objectives></step>"
            : string.Empty;
        string xml = Valid.Replace("</on-complete></step></steps>", $"</on-complete>{transitions}</step>{extra}</steps>");
        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));
        Assert.Contains(expected, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void RuntimePersistsAValidatedOptionalRewardChoiceBeforeCompletion()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            "<item itemId=\"sword\" count=\"1\" choice=\"true\" /><item itemId=\"staff\" count=\"1\" choice=\"true\" />");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition);

        QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        Assert.False(result.QuestCompleted);
        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.False(runtime.TryChooseReward("not-a-choice", out _));
        Assert.True(runtime.TryChooseReward("staff", out QuestDirectorRewardItem selected));
        Assert.Equal("staff", selected.ItemId);
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, runtime.Status);

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.Equal("staff", restored.SelectedRewardItemId);
        Assert.Equal("staff", restored.GetSelectedRewardChoice().ItemId);
        Assert.True(restored.CompleteRewardDelivery());
        Assert.Equal(QuestDirectorRuntimeStatus.Completed, restored.Status);
    }

    [Fact]
    public void RuntimeOnlyPresentsAndAcceptsRewardChoicesForThePlayersClass()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            $"<item itemId=\"friar-staff\" count=\"1\" choice=\"true\" class=\"{(int)eCharacterClass.Friar}\" />" +
            $"<item itemId=\"scout-bow\" count=\"1\" choice=\"true\" class=\"{(int)eCharacterClass.Scout}\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        GameClient client = new(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "quest-director-reward-test", Language = "EN", Characters = [] }
        };
        GamePlayer player = new(client, new DbCoreCharacter
        {
            Level = 40,
            Realm = (int)eRealm.Albion,
            Class = (int)eCharacterClass.Friar,
            Race = (int)eRace.Briton
        });
        Assert.True(player.SetCharacterClass((int)eCharacterClass.Friar));

        runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        QuestDirectorRewardItem available = Assert.Single(runtime.GetRewardChoices(player));
        Assert.Equal("friar-staff", available.ItemId);
        Assert.False(runtime.TryChooseReward("friar-staff", out _));
        Assert.False(runtime.TryChooseReward(player, "scout-bow", out _));
        Assert.True(runtime.TryChooseReward(player, "friar-staff", out QuestDirectorRewardItem selected));
        Assert.Equal("friar-staff", selected.ItemId);
    }

    [Fact]
    public void ClassFilteredRewardChoicesOnlyPauseCompletionForTheEligibleClass()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            "<item itemId=\"druid-choice\" count=\"1\" choice=\"true\" class=\"47\" />");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState druid = new(definition, conditionEvaluator: condition =>
            condition.Type == "class" && condition.Value == "47");
        QuestDirectorRuntimeState blademaster = new(definition, conditionEvaluator: condition =>
            condition.Type == "class" && condition.Value == "43");

        druid.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));
        blademaster.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, druid.Status);
        Assert.Equal(QuestDirectorRuntimeStatus.RewardsPending, blademaster.Status);
    }

    [Fact] public void RuntimeAppliesInitialStepStateActionsAtCreation()
    {
        string xml = Valid.Replace("<objectives>", "<on-start><set-state target=\"arrival\" value=\"announced\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        Assert.Equal("announced", runtime.Variables["arrival"]);
        Assert.Contains(runtime.GetCurrentStepStartActions(), action => action.Type == "set-state");
    }

    [Fact] public void RuntimeSnapshotRestoresProgressWithoutReplayingStartActions()
    {
        string xml = Valid
            .Replace("<whisper-npc npcId=\"giver\" phrase=\"Oath\" />", "<kill mobId=\"wolf\" count=\"2\" />")
            .Replace("<objectives>", "<on-start><set-state target=\"arrival\" value=\"first\" /></on-start><objectives>", StringComparison.Ordinal);
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState original = new(definition);
        Assert.False(original.ApplyObjectiveSignal(new("kill", "wolf")).ObjectiveCompleted);
        original.Variables["arrival"] = "changed-after-start";

        QuestDirectorRuntimeSnapshot snapshot = original.CreateSnapshot();
        QuestDirectorRuntimeState restored = new(definition, snapshot);
        Assert.Equal("changed-after-start", restored.Variables["arrival"]);
        Assert.Equal(1, restored.ObjectiveProgress["talk:0"]);
        Assert.True(restored.ApplyObjectiveSignal(new("kill", "wolf")).QuestCompleted);
    }

    [Fact] public void RuntimeSnapshotPreservesAndConsumesScheduledActionsExactlyOnce()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeState runtime = new(definition);
        QuestDirectorAction delayed = new("message", "", "", "The stones awaken.", 0, 2500);
        QuestDirectorScheduledAction scheduled = runtime.ScheduleAction(delayed, 123456789);

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.True(restored.HasScheduledActions);
        Assert.Single(restored.ScheduledActions);
        Assert.Equal(0, restored.ScheduledActions[0].Action.DelayMs);
        Assert.True(restored.TryTakeScheduledAction(scheduled.Id, out QuestDirectorAction action));
        Assert.Equal("The stones awaken.", action.Text);
        Assert.False(restored.TryTakeScheduledAction(scheduled.Id, out _));
        Assert.False(restored.HasScheduledActions);
    }

    [Theory]
    [InlineData("set-state", " target=\"flag\" value=\"yes\"")]
    [InlineData("clear-state", " target=\"flag\"")]
    [InlineData("complete-quest", "")]
    [InlineData("fail-quest", "")]
    [InlineData("abandon-quest", "")]
    public void AtomicStateActionsRejectDelay(string action, string attributes)
    {
        string xml = Valid.Replace(
            "<set-state target=\"choice\" value=\"sworn\" />",
            $"<{action}{attributes} delay=\"00:00:01\">Reason</{action}>");
        QuestDirectorLoadException error = Assert.Throws<QuestDirectorLoadException>(() => QuestDirectorXmlLoader.Parse(xml));
        Assert.Contains("changes quest state atomically", error.Message);
    }

    [Fact] public void FailureReasonSurvivesSnapshotsAndAppearsInPlayerStatus()
    {
        string xml = Valid.Replace(
            "<set-state target=\"choice\" value=\"sworn\" />",
            "<fail-quest>The oath stone shattered.</fail-quest>");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(xml);
        QuestDirectorRuntimeState runtime = new(definition);
        runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        Assert.Equal(QuestDirectorRuntimeStatus.Failed, runtime.Status);
        Assert.Equal("The oath stone shattered.", runtime.TerminalReason);
        Assert.Contains("The oath stone shattered.", runtime.GetPlayerStatusText());

        QuestDirectorRuntimeState restored = new(definition, runtime.CreateSnapshot());
        Assert.Equal("The oath stone shattered.", restored.TerminalReason);
        Assert.Contains("The oath stone shattered.", restored.GetPlayerStatusText());
    }

    [Fact] public void NativeJournalDescriptionTracksCurrentObjectiveProgress()
    {
        string xml = Valid.Replace(
            "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
            "<kill mobId=\"wolf-nipper\" count=\"5\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("kill", "wolf-nipper", Amount: 2));

        string description = QuestDirectorJournalService.BuildDescription(runtime);
        Assert.Contains("Talk.", description);
        Assert.Contains("Defeat wolf-nipper (2/5).", description);
        Assert.True(QuestDirectorJournalService.IsVisible(runtime.Status));
    }

    [Fact] public void NativeJournalKeepsFinalStepDescriptionWhileAwaitingRewardChoiceAndHidesTerminalQuests()
    {
        string xml = Valid.Replace(
            "<item itemId=\"reward\" count=\"1\" />",
            "<item itemId=\"sword\" count=\"1\" choice=\"true\" />");
        QuestDirectorRuntimeState runtime = new(QuestDirectorXmlLoader.Parse(xml));
        runtime.ApplyObjectiveSignal(new("whisper-npc", "giver", Phrase: "Oath"));

        Assert.Equal(QuestDirectorRuntimeStatus.AwaitingRewardChoice, runtime.Status);
        Assert.Equal("Talk.", QuestDirectorJournalService.BuildDescription(runtime));
        Assert.True(QuestDirectorJournalService.IsVisible(runtime.Status));
        runtime.TryChooseReward("sword", out _);
        runtime.CompleteRewardDelivery();
        Assert.False(QuestDirectorJournalService.IsVisible(runtime.Status));
    }

    [Fact] public void RuntimeSnapshotRejectsADeletedActiveStep()
    {
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeSnapshot snapshot = new(
            definition.Id, definition.Version, "deleted-step", QuestDirectorRuntimeStatus.Active,
            new Dictionary<string, string>(), new Dictionary<string, int>());
        Assert.Throws<InvalidOperationException>(() => new QuestDirectorRuntimeState(definition, snapshot));
    }

    [Fact] public void RuntimeRebindPreservesProgressAndRejectsMissingStep()
    {
        QuestDirectorDefinition oldDefinition = QuestDirectorXmlLoader.Parse(Valid);
        QuestDirectorRuntimeState runtime = new(oldDefinition); runtime.ObjectiveProgress["talk:whisper"] = 1;
        QuestDirectorDefinition compatible = QuestDirectorXmlLoader.Parse(Valid.Replace("version=\"2\"", "version=\"3\""));
        Assert.True(runtime.TryRebind(compatible, out _)); Assert.Equal(1, runtime.ObjectiveProgress["talk:whisper"]); Assert.Equal(3, runtime.BoundVersion);
        QuestDirectorDefinition incompatible = QuestDirectorXmlLoader.Parse(Valid.Replace("id=\"talk\"", "id=\"renamed\""));
        Assert.False(runtime.TryRebind(incompatible, out _)); Assert.Same(compatible, runtime.BoundDefinition);
    }

    [Fact] public void OrdinaryItemObjectivesDoNotProtectBoughtCopies()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-ordinary-items-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            string questXml = Valid.Replace(
                "<items><item id=\"hobgoblin_whisker\" model=\"393\" name=\"Hobgoblin's Whisker\" /></items>",
                "<items><item id=\"hobgoblin_whisker\" model=\"393\" name=\"Hobgoblin's Whisker\" /><item id=\"reward\" model=\"394\" name=\"Reward\" /><item id=\"ordinary_handoff\" model=\"395\" name=\"Ordinary Handoff\" /></items>")
                .Replace(
                    "<whisper-npc npcId=\"giver\" phrase=\"Oath\" />",
                    "<collect-item itemId=\"battlegrounds_necklace\" /><equip-item itemId=\"battlegrounds_necklace\" /><collect-item itemId=\"hobgoblin_whisker\" />")
                .Replace(
                    "<set-state target=\"choice\" value=\"sworn\" />",
                    "<give-item itemId=\"ordinary_handoff\" questItem=\"false\" />");
            File.WriteAllText(Path.Combine(directory, "q.quest.xml"), questXml);
            Assert.True(QuestDirectorRegistry.Initialize(directory));

            Assert.False(QuestDirectorRegistry.IsQuestItemId("battlegrounds_necklace"));
            Assert.True(QuestDirectorRegistry.IsOrdinaryItemId("battlegrounds_necklace"));
            Assert.True(QuestDirectorRegistry.IsQuestItemId("hobgoblin_whisker"));
            Assert.False(QuestDirectorRegistry.IsOrdinaryItemId("hobgoblin_whisker"));
            Assert.False(QuestDirectorRegistry.IsQuestItemId("reward"));
            Assert.True(QuestDirectorRegistry.IsRewardItemId("reward"));
            Assert.True(QuestDirectorRegistry.IsOrdinaryItemId("reward"));
            Assert.False(QuestDirectorRegistry.IsQuestItemId("ordinary_handoff"));
            Assert.True(QuestDirectorRegistry.IsOrdinaryItemId("ordinary_handoff"));

            DbInventoryItem medallion = new() { Id_nb = "battlegrounds_necklace", IsQuestItem = true, IsLocked = true };
            Assert.True(QuestItemProtection.UnmarkOrdinary(medallion));
            Assert.False(medallion.IsQuestItem); Assert.False(medallion.IsLocked);
            Assert.False(QuestItemProtection.IsProtected(medallion));

            DbInventoryItem reward = new() { Id_nb = "reward" };
            Assert.False(QuestItemProtection.Mark(reward));
            Assert.False(reward.IsQuestItem);
            Assert.True(QuestItemProtection.Mark(reward, explicitQuestItem: true));
            Assert.True(QuestItemProtection.IsProtected(reward));

            DbInventoryItem oldReward = new() { Id_nb = "reward", IsQuestItem = true, IsLocked = true };
            Assert.True(QuestItemProtection.UnmarkOrdinary(oldReward));
            Assert.False(oldReward.IsQuestItem); Assert.False(oldReward.IsLocked);
            Assert.False(QuestItemProtection.IsProtected(oldReward));

            DbInventoryItem whisker = new() { Id_nb = "hobgoblin_whisker", IsQuestItem = true, IsLocked = true };
            Assert.False(QuestItemProtection.UnmarkOrdinary(whisker));
            Assert.True(QuestItemProtection.IsProtected(whisker));
        }
        finally { QuestDirectorRegistry.Initialize(directory); Directory.Delete(directory, true); }
    }

    [Fact] public void InvalidQuestFileIsRemovedWithoutRejectingRegistryReload()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            string file = Path.Combine(directory, "q.quest.xml"); File.WriteAllText(file, Valid);
            Assert.True(QuestDirectorRegistry.Initialize(directory)); Assert.True(QuestDirectorRegistry.TryGet("q", out _));
            File.WriteAllText(file, Valid.Replace("<whisper-npc", "<unknown"));
            Assert.True(QuestDirectorRegistry.Reload(null, true, out string message)); Assert.Contains("Skipped 1 invalid quest file", message);
            Assert.False(QuestDirectorRegistry.TryGet("q", out _));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact] public void RegistryLoadsValidQuestWhenAnotherQuestFailsReferenceValidation()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-isolation-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "a-good.quest.xml"), Valid.Replace("id=\"q\"", "id=\"good\""));
            File.WriteAllText(Path.Combine(directory, "z-bad.quest.xml"), Valid.Replace("id=\"q\"", "id=\"bad\""));

            Assert.True(QuestDirectorRegistry.Initialize(directory, new RejectOneValidator()));
            Assert.True(QuestDirectorRegistry.TryGet("good", out _));
            Assert.False(QuestDirectorRegistry.TryGet("bad", out _));
            Assert.Contains("Skipped 1 invalid quest file", QuestDirectorRegistry.LastDiagnostic);
            Assert.Contains("deliberately invalid quest", QuestDirectorRegistry.LastDiagnostic);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("DOL.GS.ExploratonAreaControllerNPC")]
    [InlineData("DOL.GS.ExplorationAreaControllerNPC")]
    public void DatabaseReferenceValidatorAcceptsRuntimeAreaControllers(string classType)
    {
        Assert.True(QuestDirectorDatabaseReferenceValidator.IsAreaController(classType));
        Assert.False(QuestDirectorDatabaseReferenceValidator.IsAreaController("DOL.GS.GameNPC"));
    }

    [Fact]
    public void DatabaseReferenceValidatorAcceptsOnlyRegisteredScriptedMobNames()
    {
        Assert.True(QuestDirectorDatabaseReferenceValidator.IsKnownScriptedMobName("demonic minion"));
        Assert.True(QuestDirectorDatabaseReferenceValidator.IsKnownScriptedMobName("DEMONIC MINION"));
        Assert.True(QuestDirectorDatabaseReferenceValidator.IsKnownScriptedMobName("Sister Blythe"));
        Assert.False(QuestDirectorDatabaseReferenceValidator.IsKnownScriptedMobName("misspelled minion"));
    }

    [Fact] public void ReloadAndValidateReuseTheValidatorConfiguredAtStartup()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-validator-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "q.quest.xml"), Valid);
            CountingValidator validator = new();
            Assert.True(QuestDirectorRegistry.Initialize(directory, validator));
            Assert.Equal(1, validator.Calls);
            validator.Reject = true;
            Assert.False(QuestDirectorRegistry.Validate(null, out string validationMessage));
            Assert.Contains("deliberate validator rejection", validationMessage);
            Assert.False(QuestDirectorRegistry.Reload(null, true, out string reloadMessage));
            Assert.Contains("deliberate validator rejection", reloadMessage);
            Assert.Equal(3, validator.Calls);
            Assert.True(QuestDirectorRegistry.TryGet("q", out _));
        }
        finally { QuestDirectorRegistry.Initialize(directory); Directory.Delete(directory, true); }
    }

    [Fact] public void RegistryIndexesSharedQuestGiversDeterministically()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-giver-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "z.quest.xml"), Valid.Replace("id=\"q\"", "id=\"z\"").Replace("name=\"Quest\"", "name=\"Zulu Quest\""));
            File.WriteAllText(Path.Combine(directory, "a.quest.xml"), Valid.Replace("id=\"q\"", "id=\"a\"").Replace("name=\"Quest\"", "name=\"Alpha Quest\""));
            Assert.True(QuestDirectorRegistry.Initialize(directory));

            IReadOnlyList<QuestDirectorDefinition> offers = QuestDirectorRegistry.GetByGiver("GIVER");
            Assert.Equal(new[] { "a", "z" }, new[] { offers[0].Id, offers[1].Id });
            Assert.Empty(QuestDirectorRegistry.GetByGiver("missing"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void RegistryDoesNotOfferDraftOrArchivedQuests()
    {
        string directory = Path.Combine(Path.GetTempPath(), "quest-director-visibility-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "live.quest.xml"), Valid.Replace("id=\"q\"", "id=\"live\""));
            File.WriteAllText(Path.Combine(directory, "draft.quest.xml"), Valid.Replace("<quest ", "<quest visibility=\"draft\" ").Replace("id=\"q\"", "id=\"draft\""));
            File.WriteAllText(Path.Combine(directory, "archived.quest.xml"), Valid.Replace("<quest ", "<quest visibility=\"archived\" ").Replace("id=\"q\"", "id=\"archived\""));

            Assert.True(QuestDirectorRegistry.Initialize(directory));

            QuestDirectorDefinition offered = Assert.Single(QuestDirectorRegistry.GetByGiver("giver"));
            Assert.Equal("live", offered.Id);
            Assert.True(QuestDirectorRegistry.TryGet("draft", out _));
            Assert.True(QuestDirectorRegistry.TryGet("archived", out _));
        }
        finally
        {
            QuestDirectorRegistry.Initialize(directory);
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void MidgardRogueWarContinuesReturnsTheBoneWhiteSkullAfterGunnolfHandoff()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-40-the-war-continues.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        string path = Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "midgard", "midgard-rogue-epic-40-the-war-continues.quest.xml");
        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(path);
        QuestDirectorStep gunnolf = Assert.Single(definition.Steps, step => step.Id == "03-gunnolf");

        Assert.Contains(gunnolf.Objectives, objective => objective.Type == "deliver-item" && objective.Target == "bfa1ec0f-e469-4547-8cf0-2252ffadee2c" && objective.ItemId == "rog40skull");
        Assert.Contains(gunnolf.OnComplete, action => action.Type == "remove-item" && action.Value == "rog40skull");
        Assert.Contains(gunnolf.OnComplete, action => action.Type == "give-item" && action.Value == "rog40skull");
    }

    [Fact]
    public void HandsOfFateDoesNotContainTheZeroSecondWaitStep()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-30-hands-of-fate.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-30-hands-of-fate.quest.xml"));
        Assert.DoesNotContain(definition.Steps, step => step.Id == "endure-the-fifth-hand");
        Assert.DoesNotContain(definition.Steps, step => step.Goal.Contains("Wait for 0 seconds", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FeastOfTheDecadentDeliversSixArmorPiecesForEachDefenderClass()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-50-feast-of-the-decadent-iv.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-defenders-epic-50-feast-of-the-decadent-iv.quest.xml"));
        Assert.Equal(24, definition.Rewards.Items.Count);
        Assert.Equal(new[] { 6, 6, 6, 6 }, definition.Rewards.Items.GroupBy(item => item.ClassName).Select(group => group.Count()).OrderBy(count => count).ToArray());
        Assert.DoesNotContain(definition.Steps.SelectMany(step => step.OnComplete), action => action.Type == "give-item" && action.Value.StartsWith("d50", StringComparison.Ordinal));
    }

    [Fact]
    public void PassageToEternityUsesProductionPaladinEpicAppearanceModels()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-50-passage-to-eternity-iv.quest.xml")))
            directory = directory.Parent;
        Assert.NotNull(directory);

        QuestDirectorDefinition definition = QuestDirectorXmlLoader.LoadFile(Path.Combine(directory!.FullName, "GameServer", "blackthorn", "director", "quest", "epic", "prologue", "albion", "albion-church-epic-50-passage-to-eternity-iv.quest.xml"));
        Assert.Equal(1290, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_hounskull").Model);
        Assert.Equal(713, definition.Items.Single(item => item.Id == "albion_church_epic_50_cleric_hauberk").Model);
        Assert.Equal(717, definition.Items.Single(item => item.Id == "albion_church_epic_50_cleric_boots").Model);
        Assert.Equal(1290, definition.Items.Single(item => item.Id == "albion_church_epic_50_cleric_coif").Model);
        Assert.Equal(696, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_gauntlets").Model);
        Assert.Equal(694, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_greaves").Model);
        Assert.Equal(695, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_spaulders").Model);
        Assert.Equal(697, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_sabaton").Model);
        Assert.Equal(693, definition.Items.Single(item => item.Id == "albion_church_epic_50_paladin_curiass").Model);
    }
}
