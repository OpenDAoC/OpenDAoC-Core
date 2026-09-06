using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class GameLabNpcRewardTests
{
    [Fact]
    public void Disposing_a_world_restores_the_previous_server_database()
    {
        using (GameLabWorld.Start())
        {
        }

        IObjectDatabase? previousDatabase = DOL.GS.GameServer.Instance?.IDatabase;

        using (GameLabWorld game = GameLabWorld.Start())
        {
            game.CreateItemTemplate("temporary_item", "Temporary Item");
            Assert.NotSame(previousDatabase, DOL.GS.GameServer.Instance!.IDatabase);
        }

        Assert.Same(previousDatabase, DOL.GS.GameServer.Instance!.IDatabase);
    }

    [Fact]
    public void Player_spec_sets_and_observes_gameplay_identity_and_position()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer(new GameLabPlayerSpec(
            "Skadi",
            eRealm.Midgard,
            Level: 42,
            Position: new GameLabPosition(1, 12_345, 23_456, 789, 1024)));

        GameLabPlayerObservation observation = game.Observe(player);

        Assert.Equal("Skadi", observation.Name);
        Assert.Equal(eRealm.Midgard, observation.Realm);
        Assert.Equal(42, observation.Level);
        Assert.Equal(new GameLabPosition(1, 12_345, 23_456, 789, 1024), observation.Position);
    }

    [Fact]
    public void Spawned_objects_are_addressable_in_the_isolated_region()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(() => new GameNPC(), "Target", near: player);

        Assert.NotEqual(0, player.Value.ObjectID);
        Assert.NotEqual(0, npc.Value.ObjectID);
        Assert.Same(player.Value, player.Value.CurrentRegion.GetObject(player.Value.ObjectID));
        Assert.Same(npc.Value, player.Value.CurrentRegion.GetObject(npc.Value.ObjectID));
    }

    [Fact]
    public void Packet_driver_reaches_the_same_npc_interaction_path()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("packet_relic", "Packet Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new ItemRewardNpc(relic),
            "Protocol Keeper",
            near: player);

        GameLabActionResult result = game
            .Act(player, GameLabDriver.Packet)
            .InteractWith(npc);

        Assert.True(result.Succeeded, $"Errors: {string.Join(" | ", game.Report.Errors.Select(error => error.Detail))}; messages: {string.Join(" | ", game.Observe(player).Messages.Select(message => message.Text))}; target OID: {npc.Value.ObjectID}");
        Assert.Equal("packet", result.Driver);
        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "packet_relic");
    }

    [Fact]
    public void Packet_driver_exposes_the_real_out_of_range_rejection()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("distant_relic", "Distant Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new ItemRewardNpc(relic),
            "Distant Keeper",
            near: player);
        ushort npcObjectId = npc.Value.ObjectID;
        game.Place(npc, new GameLabPosition(1, 30_000, 30_000, 0, 0));

        GameLabActionResult result = game
            .Act(player, GameLabDriver.Packet)
            .InteractWith(npc);
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.False(result.Succeeded);
        Assert.DoesNotContain(observation.Inventory, item => item.TemplateId == "distant_relic");
        Assert.Contains(npcObjectId, observation.DeletedObjectIds);
    }

    [Fact]
    public void Unsupported_packet_actions_fail_instead_of_silently_using_the_direct_driver()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate pelt = game.CreateItemTemplate("packet_pelt", "Packet Pelt");
        DbItemTemplate reward = game.CreateItemTemplate("packet_reward", "Packet Reward");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        game.GiveItem(player, pelt);
        GameLabNpc npc = game.SpawnNpc(() => new ItemTurnInNpc("packet_pelt", reward), "Hunter", near: player);

        GameLabActionResult result = game.Act(player, GameLabDriver.Packet).GiveItemTo(npc, "packet_pelt");

        Assert.False(result.Succeeded);
        Assert.Equal("packet", result.Driver);
        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "packet_pelt");
        Assert.DoesNotContain(game.Observe(player).Inventory, item => item.TemplateId == "packet_reward");
        Assert.Contains(game.Report.Errors, error => error.Type == typeof(NotSupportedException).FullName);
    }

    [Fact]
    public void Player_receives_item_when_interacting_with_reward_npc()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("cool_relic", "Ancient Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        Assert.IsType<BTPlayer>(player.Value);
        GameLabNpc npc = game.SpawnNpc(
            () => new ItemRewardNpc(relic),
            "Relic Keeper",
            near: player);

        GameLabActionResult result = game.Act(player).InteractWith(npc);
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.True(result.Succeeded);
        Assert.Contains(result.Delta.InventoryAdded, item => item.TemplateId == "cool_relic" && item.Count == 1);
        Assert.Contains(observation.Inventory, item => item.TemplateId == "cool_relic" && item.Count == 1);
        Assert.Contains(observation.Messages, message => message.Text.Contains("Ancient Relic", StringComparison.Ordinal));
        Assert.True(observation.Vitals.IsAlive);
        Assert.Contains(observation.Client.InventoryUpdates, update => update.Slots.Count > 0);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Full_backpack_prevents_the_reward_from_being_added()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("cool_relic", "Ancient Relic");
        DbItemTemplate filler = game.CreateItemTemplate("backpack_filler", "Backpack Filler");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        game.FillBackpack(player, filler);
        GameLabNpc npc = game.SpawnNpc(
            () => new ItemRewardNpc(relic),
            "Relic Keeper",
            near: player);

        GameLabActionResult result = game.Act(player).InteractWith(npc);
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.False(result.Succeeded);
        Assert.DoesNotContain(observation.Inventory, item => item.TemplateId == "cool_relic");
        Assert.Equal(40, observation.Inventory.Count);
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Dialog_choice_is_explicit_and_its_result_is_observable()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("cool_relic", "Ancient Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new DialogRewardNpc(relic),
            "Relic Keeper",
            near: player);

        game.Act(player).InteractWith(npc);
        GameLabPlayerObservation beforeChoice = game.Observe(player);

        Assert.DoesNotContain(beforeChoice.Inventory, item => item.TemplateId == "cool_relic");
        Assert.Contains(beforeChoice.Dialogs, dialog => dialog.Text == "Accept the Ancient Relic?" && dialog.Response is null);

        GameLabActionResult choice = game.Act(player).ChooseDialog(1);
        GameLabPlayerObservation afterChoice = game.Observe(player);

        Assert.True(choice.Succeeded);
        Assert.Contains(afterChoice.Inventory, item => item.TemplateId == "cool_relic");
        Assert.Contains(afterChoice.Dialogs, dialog => dialog.Response == 1);
    }

    [Fact]
    public void Whisper_action_uses_the_real_npc_whisper_path()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("cool_relic", "Ancient Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new WhisperRewardNpc(relic),
            "Relic Keeper",
            near: player);

        GameLabActionResult result = game.Act(player).WhisperTo(npc, "relic");
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.True(result.Succeeded);
        Assert.Contains(observation.Inventory, item => item.TemplateId == "cool_relic");
        Assert.Equal("whisper", game.Report.Actions.Single().Action);
    }

    [Fact]
    public void Created_item_templates_are_available_through_the_server_database()
    {
        using GameLabWorld game = GameLabWorld.Start();
        game.CreateItemTemplate("cool_relic", "Ancient Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new DatabaseRewardNpc("cool_relic"),
            "Relic Keeper",
            near: player);

        GameLabActionResult result = game.Act(player).InteractWith(npc);

        Assert.True(result.Succeeded);
        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "cool_relic");
        Assert.Empty(game.Report.Errors);
    }

    [Fact]
    public void Seeded_randomness_makes_random_gameplay_reproducible()
    {
        using GameLabWorld game = GameLabWorld.Start(seed: 12345);
        DbItemTemplate moonRelic = game.CreateItemTemplate("moon_relic", "Moon Relic");
        DbItemTemplate sunRelic = game.CreateItemTemplate("sun_relic", "Sun Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new RandomRewardNpc(moonRelic, sunRelic),
            "Keeper of Chances",
            near: player);

        game.Act(player).InteractWith(npc);

        Assert.Equal(12345, game.Report.Seed);
        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "moon_relic");
        Assert.DoesNotContain(game.Observe(player).Inventory, item => item.TemplateId == "sun_relic");
    }

    [Fact]
    public void Identical_seed_produces_identical_semantic_results_over_twenty_runs()
    {
        var results = new List<string>();

        for (int run = 0; run < 20; run++)
        {
            using GameLabWorld game = GameLabWorld.Start(seed: 9876);
            DbItemTemplate first = game.CreateItemTemplate("first_relic", "First Relic");
            DbItemTemplate second = game.CreateItemTemplate("second_relic", "Second Relic");
            GameLabPlayer player = game.SpawnPlayer("Tester");
            GameLabNpc npc = game.SpawnNpc(() => new RandomRewardNpc(first, second), "Keeper", near: player);

            GameLabActionResult action = game.Act(player).InteractWith(npc);
            results.Add(string.Join(",", action.Delta.InventoryAdded.Select(item => $"{item.TemplateId}:{item.Count}")));
        }

        Assert.Single(results.Distinct(StringComparer.Ordinal));
    }

    [Fact]
    public void Advancing_time_runs_real_server_timers_without_sleeping()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("timed_relic", "Timed Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new TimedRewardNpc(relic),
            "Keeper of Time",
            near: player);

        game.Act(player).InteractWith(npc);
        game.AdvanceBy(TimeSpan.FromMilliseconds(4_999));
        Assert.DoesNotContain(game.Observe(player).Inventory, item => item.TemplateId == "timed_relic");

        game.AdvanceBy(TimeSpan.FromMilliseconds(1));

        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "timed_relic");
        Assert.Equal(5_000, game.Report.ElapsedMilliseconds);
    }

    [Fact]
    public void Giving_an_item_to_an_npc_records_the_real_inventory_exchange()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate pelt = game.CreateItemTemplate("wolf_pelt", "Wolf Pelt");
        DbItemTemplate token = game.CreateItemTemplate("hunter_token", "Hunter Token");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        game.GiveItem(player, pelt);
        GameLabNpc npc = game.SpawnNpc(
            () => new ItemTurnInNpc("wolf_pelt", token),
            "Master Hunter",
            near: player);

        GameLabActionResult result = game.Act(player).GiveItemTo(npc, "wolf_pelt");

        Assert.True(result.Succeeded);
        Assert.Contains(result.Delta.InventoryRemoved, item => item.TemplateId == "wolf_pelt" && item.Count == 1);
        Assert.Contains(result.Delta.InventoryAdded, item => item.TemplateId == "hunter_token" && item.Count == 1);
        Assert.DoesNotContain(game.Observe(player).Inventory, item => item.TemplateId == "wolf_pelt");
        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "hunter_token");
    }

    [Fact]
    public void Using_an_item_dispatches_through_the_real_player_inventory_path()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate scrollTemplate = game.CreateItemTemplate("magic_scroll", "Magic Scroll");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        var scroll = new TestUsableItem(scrollTemplate);
        game.GiveItem(player, scroll);
        Assert.True(player.Value.IsAlive, $"state={player.Value.ObjectState}, health={player.Value.Health}, max={player.Value.MaxHealth}, reaper={player.Value.IsBeingHandledByReaperService}");
        Assert.Same(scroll, player.Value.Inventory.GetFirstItemByID(
            "magic_scroll",
            eInventorySlot.FirstBackpack,
            eInventorySlot.LastBackpack));

        GameLabActionResult result = game.Act(player).UseItem("magic_scroll");

        Assert.True(result.Succeeded);
        Assert.Equal(1, scroll.UseCount);
        Assert.Contains(result.Delta.MessagesAdded, message => message.Text == "The scroll hums with power.");
    }

    [Fact]
    public void Moving_a_player_uses_the_real_player_movement_component()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Tester");
        var destination = new GameLabPosition(1, 10_250, 10_500, 25, 2048);

        GameLabActionResult result = game.Act(player).MoveTo(destination);

        Assert.True(result.Succeeded);
        Assert.Equal(destination, game.Observe(player).Position);
    }

    [Fact]
    public void Run_until_idle_advances_scenario_owned_timers_without_sleeping()
    {
        using GameLabWorld game = GameLabWorld.Start();
        DbItemTemplate relic = game.CreateItemTemplate("idle_relic", "Idle Relic");
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new TimedRewardNpc(relic),
            "Keeper of Idle Work",
            near: player);

        game.Act(player).InteractWith(npc);
        game.RunUntilIdle(TimeSpan.FromSeconds(10));

        Assert.Contains(game.Observe(player).Inventory, item => item.TemplateId == "idle_relic");
        Assert.Equal(5_000, game.Report.ElapsedMilliseconds);
        Assert.True(game.Report.TicksAdvanced > 0);
    }

    [Fact]
    public void Disposing_a_world_stops_scenario_owned_timers()
    {
        CallbackCountingNpc timedNpc;
        using (GameLabWorld game = GameLabWorld.Start())
        {
            timedNpc = new CallbackCountingNpc();
            GameLabPlayer player = game.SpawnPlayer("First Tester");
            GameLabNpc npc = game.SpawnNpc(() => timedNpc, "Timer Owner", near: player);
            game.Act(player).InteractWith(npc);
        }

        using (GameLabWorld nextGame = GameLabWorld.Start())
            nextGame.AdvanceBy(TimeSpan.FromSeconds(5));

        Assert.Equal(0, timedNpc.CallbackCount);
    }

    [Fact]
    public void Npc_interaction_can_start_and_observe_a_real_player_quest()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("Tester");
        GameLabNpc npc = game.SpawnNpc(
            () => new QuestGivingNpc(),
            "Lore Keeper",
            near: player);

        GameLabActionResult result = game.Act(player).InteractWith(npc);
        GameLabPlayerObservation observation = game.Observe(player);

        Assert.True(result.Succeeded);
        Assert.Contains(observation.Quests, quest =>
            quest.Name == "A Testable Tale"
            && quest.Step == 1
            && quest.Type.EndsWith(nameof(TestInteractionQuest), StringComparison.Ordinal));
    }

    private sealed class ItemRewardNpc(DbItemTemplate reward) : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            return player.ReceiveItem(this, GameInventoryItem.Create(reward));
        }
    }

    private sealed class DialogRewardNpc(DbItemTemplate reward) : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            player.Out.SendCustomDialog("Accept the Ancient Relic?", (_, response) =>
            {
                if (response == 1)
                    player.ReceiveItem(this, GameInventoryItem.Create(reward));
            });
            return true;
        }
    }

    private sealed class WhisperRewardNpc(DbItemTemplate reward) : GameNPC
    {
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            return !string.Equals(text, "relic", StringComparison.OrdinalIgnoreCase)
                || source is GamePlayer player && player.ReceiveItem(this, GameInventoryItem.Create(reward));
        }
    }

    private sealed class DatabaseRewardNpc(string itemId) : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            DbItemTemplate? reward = DOL.GS.GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            return reward is not null && player.ReceiveItem(this, GameInventoryItem.Create(reward));
        }
    }

    private sealed class RandomRewardNpc(DbItemTemplate first, DbItemTemplate second) : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            DbItemTemplate reward = Util.Random(1) == 0 ? first : second;
            return player.ReceiveItem(this, GameInventoryItem.Create(reward));
        }
    }

    private sealed class TimedRewardNpc(DbItemTemplate reward) : GameNPC
    {
        private ECSGameTimer? _timer;

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            _timer = new ECSGameTimer(this, _ =>
            {
                player.ReceiveItem(this, GameInventoryItem.Create(reward));
                return 0;
            }, 5_000);
            return true;
        }
    }

    private sealed class ItemTurnInNpc(string requiredItemId, DbItemTemplate reward) : GameNPC
    {
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player || item.Id_nb != requiredItemId)
                return false;

            if (!player.Inventory.RemoveItem(item))
                return false;

            return player.ReceiveItem(this, GameInventoryItem.Create(reward));
        }
    }

    private sealed class TestUsableItem(DbItemTemplate template) : GameInventoryItem(template)
    {
        public int UseCount { get; private set; }

        public override bool Use(GamePlayer player)
        {
            UseCount++;
            player.Out.SendMessage("The scroll hums with power.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
    }

    private sealed class CallbackCountingNpc : GameNPC
    {
        private ECSGameTimer? _timer;

        public int CallbackCount { get; private set; }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            _timer = new ECSGameTimer(this, _ =>
            {
                CallbackCount++;
                return 0;
            }, 5_000);
            return true;
        }
    }

    private sealed class QuestGivingNpc : GameNPC
    {
        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            var quest = new TestInteractionQuest(player)
            {
                Name = "A Testable Tale"
            };
            return player.AddQuest(quest);
        }
    }

    private sealed class TestInteractionQuest : DOL.GS.Quests.AbstractQuest
    {
        public TestInteractionQuest(GamePlayer player)
            : base(player)
        {
        }

        public override bool CheckQuestQualification(GameObject giver, GamePlayer player) => true;

        public override void Notify(DOL.Events.DOLEvent e, object sender, EventArgs args)
        {
        }
    }
}
