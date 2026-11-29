using System;
using System.Collections.Generic;
using Blackthorn.GS;
using Blackthorn.GS.NpcDirector;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Scripts;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.Logging;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Executes the world-facing half of typed Quest Director actions.</summary>
public static class QuestDirectorActionExecutor
{
    private static readonly Logger Log = LoggerManager.Create(typeof(QuestDirectorActionExecutor));

    public static void Execute(
        GamePlayer player,
        QuestDirectorRuntimeState runtime,
        IReadOnlyList<QuestDirectorAction> actions,
        bool grantRewards,
        DbInventoryItem deliveredItem = null)
        => Execute(player, runtime, actions, grantRewards, QuestDirectorPersistenceService.Save, Schedule, deliveredItem);

    internal static void Execute(
        GamePlayer player,
        QuestDirectorRuntimeState runtime,
        IReadOnlyList<QuestDirectorAction> actions,
        bool grantRewards,
        Action<GamePlayer, QuestDirectorRuntimeState> persist,
        Action<GamePlayer, QuestDirectorRuntimeState, QuestDirectorScheduledAction> schedule,
        DbInventoryItem deliveredItem = null)
    {
        if (player == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        actions ??= Array.Empty<QuestDirectorAction>();

        // Protected quest outputs must never be converted into ground items. Progression
        // paths preflight this before changing quest state; this guard also covers quest
        // acceptance, step-start actions, declined quests, and rare inventory races.
        if (!CanDeliverProtectedItems(player, actions))
            return;

        List<QuestDirectorScheduledAction> scheduledBatch = null;
        for (int i = 0; i < actions.Count; i++)
        {
            QuestDirectorAction action = actions[i];
            if (action.DelayMs > 0)
            {
                if (runtime == null)
                {
                    QuestDirectorAction captured = action with { DelayMs = 0 };
                    _ = QuestDirectorNpcBehaviorService.ScheduleCallback(player, null, _ => { ExecuteOne(player, null, captured); return 0; }, action.DelayMs);
                    continue;
                }
                QuestDirectorScheduledAction scheduled = runtime.ScheduleAction(
                    action,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + action.DelayMs);
                (scheduledBatch ??= new()).Add(scheduled);
            }
            else ExecuteOne(player, runtime, action, deliveredItem);
        }

        if (scheduledBatch != null)
        {
            // One durable snapshot for the batch, before any callback can run.
            persist(player, runtime);
            for (int i = 0; i < scheduledBatch.Count; i++) schedule(player, runtime, scheduledBatch[i]);
        }
        if (grantRewards && runtime != null) GrantRewards(player, runtime.BoundDefinition, null);
    }

    public static void ResumeScheduledActions(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        QuestDirectorRuntimeSnapshot snapshot = runtime.CreateSnapshot();
        for (int i = 0; i < snapshot.ScheduledActions.Count; i++) Schedule(player, runtime, snapshot.ScheduledActions[i]);
    }

    private static void Schedule(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorScheduledAction scheduled)
    {
        long remaining = Math.Max(1, scheduled.ExecuteAtUnixMilliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        int delay = remaining > int.MaxValue ? int.MaxValue : (int)remaining;
        _ = QuestDirectorNpcBehaviorService.ScheduleCallback(player, runtime, _ =>
        {
            // Extremely long delays are re-armed in int-sized slices.
            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < scheduled.ExecuteAtUnixMilliseconds)
            {
                Schedule(player, runtime, scheduled);
                return 0;
            }
            if (!runtime.TryTakeScheduledAction(scheduled.Id, out QuestDirectorAction action)) return 0;
            // Persist removal before the world mutation so a restart cannot replay the action.
            try { QuestDirectorPersistenceService.Save(player, runtime); }
            catch
            {
                runtime.RestoreScheduledAction(scheduled);
                throw;
            }
            ExecuteOne(player, runtime, action);
            if (!runtime.HasScheduledActions && runtime.Status is not QuestDirectorRuntimeStatus.Active and not QuestDirectorRuntimeStatus.AwaitingRewardChoice and not QuestDirectorRuntimeStatus.RewardsPending)
                QuestDirectorNpcBehaviorService.Detach(player, runtime);
            return 0;
        }, delay);
    }

    public static void GrantCompletionRewards(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorRewardItem selectedChoice = null)
    {
        if (player == null || runtime == null) return;
        GrantRewards(player, runtime.BoundDefinition, selectedChoice);
    }

    private static void ExecuteOne(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorAction action, DbInventoryItem deliveredItem = null)
    {
        switch (action.Type.ToLowerInvariant())
        {
            case "say":
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(action.Target);
                if (npc != null) npc.SayTo(player, action.Text);
                else player.Out.SendMessage(action.Text, eChatType.CT_Say, eChatLoc.CL_SystemWindow);
                break;
            }
            case "message":
                player.Out.SendMessage(action.Text, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                break;
            case "dialogue":
                player.Out.SendMessage(action.Text, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                break;
            case "give-item":
                if (StartDbCache.GetItemTemplate(action.Value) is DbItemTemplate give)
                {
                    int expected = Math.Max(1, action.Amount);
                    int delivered = Give(player, give, expected, protectAsQuestItem: action.QuestItem, placeOnGround: false);
                    if (delivered < expected)
                        NotifyProtectedItemCapacity(player);
                }
                else WarnMissingItem(action.Value, action.Type);
                break;
            case "remove-item":
                if (StartDbCache.GetItemTemplate(action.Value) is DbItemTemplate remove) Remove(player, remove, Math.Max(1, action.Amount), deliveredItem);
                else WarnMissingItem(action.Value, action.Type);
                break;
            case "grant-experience":
                player.GainExperience(eXPSource.Quest, action.Amount);
                break;
            case "grant-money":
                player.AddMoney(EMoneySource.QuestReward, action.Amount, "You receive {0}.");
                break;
            case "start-quest":
                if (runtime == null || string.IsNullOrWhiteSpace(action.Target))
                {
                    Log.Error("Quest Director start-quest requires an active parent runtime and a quest ID.");
                    break;
                }
                TryStartQuest(player, action.Target);
                break;
            // State and terminal actions are applied atomically by QuestDirectorRuntimeState.
            case "set-state": case "clear-state": case "complete-quest": case "fail-quest": case "abandon-quest":
                break;
            case "start-timer":
            {
                if (runtime == null)
                {
                    Log.Error($"Quest Director start-timer '{action.Target}' cannot run without an active quest runtime.");
                    break;
                }
                if (!TimeSpan.TryParse(action.Value, out TimeSpan duration) || duration <= TimeSpan.Zero || duration.TotalMilliseconds > int.MaxValue)
                {
                    Log.Error($"Quest Director start-timer '{action.Target}' has invalid duration '{action.Value}' after registry validation.");
                    break;
                }
                int durationMs = (int)duration.TotalMilliseconds;
                QuestDirectorScheduledAction elapsed = runtime.ScheduleAction(
                    new QuestDirectorAction("timer-elapsed", action.Target, "", "", durationMs, 0),
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + durationMs);
                QuestDirectorPersistenceService.Save(player, runtime);
                Schedule(player, runtime, elapsed);
                break;
            }
            case "timer-elapsed":
                if (runtime?.Status == QuestDirectorRuntimeStatus.Active)
                    QuestDirectorNpcBehaviorService.ProgressRuntime(player, runtime, new("timer", action.Target, Amount: action.Amount));
                break;
            case "follow-db-path":
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(action.Target);
                PathPoint path = MovementMgr.LoadPath(action.Value);
                if (npc == null || path == null)
                {
                    Log.Error($"Quest Director could not execute follow-db-path '{action.Value}' for NPC '{action.Target}' after registry validation.");
                    break;
                }
                using var npcOwnership = DirectorExecutionGate.For(npc).Enter();
                npc.PathID = action.Value;
                npc.CurrentPathPoint = path;
                npc.MoveOnPath(path.MaxSpeed);
                break;
            }
            case "die-npc":
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(action.Target);
                if (npc == null || npc.ObjectState != GameObject.eObjectState.Active)
                {
                    Log.Error($"Quest Director could not execute die-npc for missing or inactive NPC '{action.Target}'.");
                    break;
                }

                // This action is intentionally restricted to a persisted NPC Director
                // binding. It prevents a quest XML typo from silently killing an
                // unrelated database NPC with the same name or a substituted spawn.
                if (npc.Brain is not NpcDirectorBrain directorBrain ||
                    !string.Equals(directorBrain.DefinitionId, action.Target, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Error($"Quest Director die-npc target '{action.Target}' is not bound to its NPC Director definition.");
                    break;
                }

                using var npcOwnership = DirectorExecutionGate.For(npc).Enter();
                if (npc.IsAlive)
                    npc.Die(null);
                break;
            }
            case "start-attack":
            {
                GameNPC actor = WorldMgr.GetNPCByInternalID(action.Value);
                GameLiving target = string.IsNullOrWhiteSpace(action.Target) ||
                    action.Target.Equals("event-player", StringComparison.OrdinalIgnoreCase) ||
                    action.Target.Equals("self", StringComparison.OrdinalIgnoreCase)
                    ? player
                    : WorldMgr.GetNPCByInternalID(action.Target);
                if (actor == null || actor.ObjectState != GameObject.eObjectState.Active ||
                    !actor.IsAlive || actor.Brain is not StandardMobBrain brain || target == null || !target.IsAlive)
                {
                    Log.Warn($"Quest Director could not start attack actor '{action.Value}' against '{action.Target}': actor or target is unavailable.");
                    break;
                }

                using var actorOwnership = DirectorExecutionGate.For(actor).Enter();
                brain.AddToAggroList(target, 100, true);
                actor.TargetObject = target;
                actor.attackComponent.RequestStartAttack(target);
                break;
            }
            case "despawn-summons":
                QuestDirectorNpcBehaviorService.DespawnSummons(player, runtime, action.Target);
                break;
            case "spawn-npc-director":
            {
                int count = Math.Max(1, action.Amount);
                for (int index = 0; index < count; index++)
                {
                    bool spawned;
                    string spawnError;
                    GameNPC spawnedNpc = null;
                    if (action.Spawn != null)
                    {
                        Region region = WorldMgr.GetRegion(action.Spawn.RegionId);
                        spawned = region != null && NpcDirectorRegistry.TrySpawnAt(
                            action.Target,
                            region,
                            action.Spawn.X,
                            action.Spawn.Y,
                            action.Spawn.Z,
                            action.Spawn.Heading,
                            out spawnedNpc);
                        spawnError = region == null
                            ? $"Region {action.Spawn.RegionId} was not available."
                            : "The NPC Director instance could not be created at the requested coordinates.";
                    }
                    else if (action.SpawnRadius > 0 && player.CurrentRegion != null)
                    {
                        (int x, int y, int z) = PickSpawnPointNearPlayer(player, action.SpawnRadius);
                        spawned = NpcDirectorRegistry.TrySpawnAt(action.Target, player.CurrentRegion, x, y, z, player.Heading, out spawnedNpc);
                        spawnError = "The NPC Director instance could not be created near the player.";
                    }
                    else
                    {
                        spawned = NpcDirectorRegistry.TrySpawn(action.Target, player, out spawnedNpc, out spawnError);
                    }

                    if (!spawned)
                        Log.Error($"Quest Director could not spawn NPC Director definition '{action.Target}': {spawnError}");
                    else
                    {
                        runtime?.TrackDirectorNpc(spawnedNpc);
                        if (action.AttackPlayer) StartSpawnAttack(spawnedNpc, player);
                    }
                }
                break;
            }
            case "play-effect":
            {
                if (!ushort.TryParse(action.Value, out ushort effectId))
                {
                    Log.Error($"Quest Director play-effect has invalid effect ID '{action.Value}' after registry validation.");
                    break;
                }
                GameObject target = string.IsNullOrWhiteSpace(action.Target) || action.Target.Equals("self", StringComparison.OrdinalIgnoreCase)
                    ? player
                    : WorldMgr.GetNPCByInternalID(action.Target);
                if (target == null)
                {
                    Log.Error($"Quest Director could not execute play-effect for target '{action.Target}' after registry validation.");
                    break;
                }
                player.Out.SendSpellEffectAnimation(target, target, effectId, 0, false, 1);
                break;
            }
            default:
                Log.Warn($"Quest Director action '{action.Type}' has no world executor.");
                break;
        }
    }

    internal static bool TryStartQuest(GamePlayer player, string questId)
    {
        if (player == null || string.IsNullOrWhiteSpace(questId)) return false;
        if (!QuestDirectorRegistry.CanStart(questId, player, out string startError))
        {
            Log.Warn($"Quest Director could not auto-start child quest '{questId}': {startError}");
            return false;
        }
        try
        {
            QuestDirectorRegistry.CreateRuntime(questId, player);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Quest Director could not auto-start child quest '{questId}'.", ex);
            return false;
        }
    }

    private static void GrantRewards(GamePlayer player, QuestDirectorDefinition definition, QuestDirectorRewardItem selectedChoice)
    {
        if (player == null || definition == null) return;
        QuestDirectorRewards rewards = definition.Rewards;

        // Deliver equipment before non-idempotent currency/experience. If item creation or
        // inventory delivery fails, RewardsPending can be retried without duplicating XP or coin.
        for (int i = 0; i < rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem reward = rewards.Items[i];
            if (!MatchesPlayerClass(player, reward)) continue;
            if (reward.Choice && (selectedChoice == null || !string.Equals(reward.ItemId, selectedChoice.ItemId, StringComparison.OrdinalIgnoreCase))) continue;
            if (StartDbCache.GetItemTemplate(reward.ItemId) is DbItemTemplate template) Give(player, template, reward.Count);
            else WarnMissingItem(reward.ItemId, "reward");
        }
        long experience = QuestDirectorRewardCalculator.GetExperience(player, definition);
        if (experience > 0) player.GainExperience(eXPSource.Quest, experience);
        if (rewards.Money > 0) player.AddMoney(EMoneySource.QuestReward, rewards.Money, "You receive {0} for completing your quest.");
        if (rewards.RealmPoints > 0) player.GainRealmPoints(rewards.RealmPoints);
        if (rewards.BountyPoints > 0) player.GainBountyPoints(rewards.BountyPoints);
    }

    private static bool MatchesPlayerClass(GamePlayer player, QuestDirectorRewardItem reward) =>
        string.IsNullOrWhiteSpace(reward.ClassName) || QuestDirectorConditionEvaluator.MatchesClass(player, reward.ClassName);

    private static int Give(GamePlayer player, DbItemTemplate template, int count, bool protectAsQuestItem = false, bool placeOnGround = true)
    {
        int delivered = 0;
        for (int i = 0; i < count; i++)
        {
            DbInventoryItem item = GameInventoryItem.Create(template);
            if (protectAsQuestItem)
                QuestItemProtection.Mark(item, explicitQuestItem: true);

            if (player.ReceiveItem(null, item))
            {
                delivered++;
                continue;
            }

            if (!placeOnGround)
                continue;

            player.CreateItemOnTheGround(item);
            player.Out.SendMessage($"Your backpack is full, so {template.Name} was placed on the ground.", eChatType.CT_Important, eChatLoc.CL_PopupWindow);
        }
        return delivered;
    }

    internal static bool GiveProtectedItem(GamePlayer player, DbItemTemplate template, int count)
    {
        if (player == null || template == null || count <= 0)
            return false;

        return Give(player, template, count, protectAsQuestItem: true, placeOnGround: false) >= count;
    }

    internal static bool CanDeliverProtectedItems(GamePlayer player, IReadOnlyList<QuestDirectorAction> actions)
    {
        if (player == null || actions == null || actions.Count == 0)
            return true;

        int requiredSlots = 0;
        for (int i = 0; i < actions.Count; i++)
        {
            QuestDirectorAction action = actions[i];
            if (!action.Type.Equals("give-item", StringComparison.OrdinalIgnoreCase))
                continue;

            long next = (long)requiredSlots + Math.Max(1, action.Amount);
            requiredSlots = next >= int.MaxValue ? int.MaxValue : (int)next;
        }

        if (requiredSlots == 0 || player.Inventory.IsSlotsFree(
                requiredSlots,
                eInventorySlot.FirstBackpack,
                eInventorySlot.LastBackpack))
            return true;

        NotifyProtectedItemCapacity(player);
        return false;
    }

    private static void NotifyProtectedItemCapacity(GamePlayer player)
    {
        player?.Out.SendMessage(
            "Make room in your backpack before continuing this quest. Quest items cannot be delivered while your inventory is full.",
            eChatType.CT_Important,
            eChatLoc.CL_SystemWindow);
    }

    private static void Remove(GamePlayer player, DbItemTemplate template, int count, DbInventoryItem preferredItem = null)
    {
        lock (player.Inventory.Lock)
        {
            int remaining = RemoveFromInventory(player.Inventory, template.Id_nb, count, preferredItem);
            if (remaining > 0)
                player.Out.SendMessage($"You do not have enough {template.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    internal static int RemoveFromInventory(IGameInventory inventory, string itemId, int count, DbInventoryItem preferredItem = null)
    {
        if (inventory == null || string.IsNullOrWhiteSpace(itemId) || count <= 0) return count;

        int remaining = count;
        if (preferredItem != null && string.Equals(preferredItem.Id_nb, itemId, StringComparison.OrdinalIgnoreCase) &&
            ReferenceEquals(inventory.GetItem((eInventorySlot)preferredItem.SlotPosition), preferredItem))
        {
            int take = Math.Min(remaining, Math.Max(1, preferredItem.Count));
            if (take < preferredItem.Count) inventory.RemoveCountFromStack(preferredItem, take);
            else inventory.RemoveItem(preferredItem);
            remaining -= take;
        }
        while (remaining > 0)
        {
            // Quest items the player is wearing (disguises, tokens) count too, after the backpack.
            DbInventoryItem item = inventory.GetFirstItemByID(itemId, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                ?? inventory.GetFirstItemByID(itemId, eInventorySlot.MinEquipable, eInventorySlot.MaxEquipable);
            if (item == null) break;
            int take = Math.Min(remaining, Math.Max(1, item.Count));
            if (take < item.Count) inventory.RemoveCountFromStack(item, take);
            else inventory.RemoveItem(item);
            remaining -= take;
        }
        return remaining;
    }

    /// <summary>
    /// Picks a spawn point within <paramref name="radius"/> of the player. Where the zone has a navmesh the point is
    /// taken from the mesh around the player, so it is connected to where the player stands: a random X/Y at the
    /// player's Z can land in a lake or inside a hill, where the mob cannot path, gets anti-exploit damage immunity
    /// and the kill objective cannot be finished.
    /// </summary>
    private static (int X, int Y, int Z) PickSpawnPointNearPlayer(GamePlayer player, int radius)
    {
        Zone zone = player.CurrentZone;
        if (zone != null && zone.IsPathfindingEnabled)
        {
            var filters = PathfindingProvider.Instance.DefaultFilters;
            var origin = new System.Numerics.Vector3(player.X, player.Y, player.Z);
            // A swimming player has no mesh within the default search box; start from the nearest shore instead.
            System.Numerics.Vector3 start = PathfindingProvider.Instance.GetClosestPoint(zone, origin, filters)
                ?? PathfindingProvider.Instance.GetClosestPoint(zone, origin, radius, radius, 512, filters)
                ?? origin;
            System.Numerics.Vector3? best = null;
            // Detour returns a random point on a polygon reached from the circle, which can lie past the radius.
            for (int attempt = 0; attempt < 6; attempt++)
            {
                System.Numerics.Vector3? point = PathfindingProvider.Instance.GetRandomPoint(zone, start, radius, filters);
                if (!point.HasValue) break;
                best = point;
                if (System.Numerics.Vector2.Distance(new(point.Value.X, point.Value.Y), new(start.X, start.Y)) <= radius) break;
            }

            if (best.HasValue)
                return ((int) best.Value.X, (int) best.Value.Y, (int) best.Value.Z);
        }

        return (player.X + Util.Random(-radius, radius), player.Y + Util.Random(-radius, radius), player.Z);
    }

    private static void StartSpawnAttack(GameNPC npc, GamePlayer player)
    {
        if (npc == null || player == null || !player.IsAlive || npc.Brain is not StandardMobBrain brain) return;
        if (npc.CurrentRegionID != player.CurrentRegionID) return;
        using var ownership = DirectorExecutionGate.For(npc).Enter();
        brain.AddToAggroList(player, 100, true);
        npc.TargetObject = player;
        npc.attackComponent.RequestStartAttack(player);
    }

    private static void WarnMissingItem(string itemId, string context) =>
        Log.Error($"Quest Director {context} references item template '{itemId}' after registry validation.");
}
