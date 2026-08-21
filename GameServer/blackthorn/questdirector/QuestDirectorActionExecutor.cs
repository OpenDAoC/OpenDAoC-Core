using System;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS;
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
        bool grantRewards)
    {
        if (player == null) return;
        actions ??= Array.Empty<QuestDirectorAction>();

        HashSet<string> itemIds = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < actions.Count; i++)
            if ((actions[i].Type.Equals("give-item", StringComparison.OrdinalIgnoreCase) ||
                 actions[i].Type.Equals("remove-item", StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(actions[i].Value))
                itemIds.Add(actions[i].Value);
        if (grantRewards && runtime != null)
            for (int i = 0; i < runtime.BoundDefinition.Rewards.Items.Count; i++)
                if (!runtime.BoundDefinition.Rewards.Items[i].Choice)
                    itemIds.Add(runtime.BoundDefinition.Rewards.Items[i].ItemId);

        Dictionary<string, DbItemTemplate> templates = LoadTemplates(itemIds);
        for (int i = 0; i < actions.Count; i++)
        {
            QuestDirectorAction action = actions[i];
            if (action.DelayMs > 0)
            {
                if (runtime == null)
                {
                    QuestDirectorAction captured = action with { DelayMs = 0 };
                    _ = new ECSGameTimer(player, _ => { ExecuteOne(player, null, captured, templates); return 0; }, action.DelayMs);
                    continue;
                }
                QuestDirectorScheduledAction scheduled = runtime.ScheduleAction(
                    action,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + action.DelayMs);
                QuestDirectorPersistenceService.Save(player, runtime);
                Schedule(player, runtime, scheduled);
            }
            else ExecuteOne(player, runtime, action, templates);
        }

        if (grantRewards && runtime != null) GrantRewards(player, runtime.BoundDefinition.Rewards, templates, null);
    }

    public static void ResumeScheduledActions(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null) return;
        QuestDirectorRuntimeSnapshot snapshot = runtime.CreateSnapshot();
        for (int i = 0; i < snapshot.ScheduledActions.Count; i++) Schedule(player, runtime, snapshot.ScheduledActions[i]);
    }

    private static void Schedule(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorScheduledAction scheduled)
    {
        long remaining = Math.Max(1, scheduled.ExecuteAtUnixMilliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        int delay = remaining > int.MaxValue ? int.MaxValue : (int)remaining;
        _ = new ECSGameTimer(player, _ =>
        {
            // Extremely long delays are re-armed in int-sized slices.
            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < scheduled.ExecuteAtUnixMilliseconds)
            {
                Schedule(player, runtime, scheduled);
                return 0;
            }
            if (!runtime.TryTakeScheduledAction(scheduled.Id, out QuestDirectorAction action)) return 0;
            // Persist removal before the world mutation so a restart cannot replay the action.
            QuestDirectorPersistenceService.Save(player, runtime);
            HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
            if (action.Type.Equals("give-item", StringComparison.OrdinalIgnoreCase) || action.Type.Equals("remove-item", StringComparison.OrdinalIgnoreCase))
                if (!string.IsNullOrWhiteSpace(action.Value)) ids.Add(action.Value);
            ExecuteOne(player, runtime, action, LoadTemplates(ids));
            if (!runtime.HasScheduledActions && runtime.Status is not QuestDirectorRuntimeStatus.Active and not QuestDirectorRuntimeStatus.AwaitingRewardChoice and not QuestDirectorRuntimeStatus.RewardsPending)
                QuestDirectorNpcBehaviorService.Detach(player, runtime);
            return 0;
        }, delay);
    }

    public static void GrantCompletionRewards(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorRewardItem selectedChoice = null)
    {
        if (player == null || runtime == null) return;
        HashSet<string> itemIds = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < runtime.BoundDefinition.Rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem reward = runtime.BoundDefinition.Rewards.Items[i];
            if (!reward.Choice || selectedChoice != null && string.Equals(reward.ItemId, selectedChoice.ItemId, StringComparison.OrdinalIgnoreCase))
                itemIds.Add(reward.ItemId);
        }
        GrantRewards(player, runtime.BoundDefinition.Rewards, LoadTemplates(itemIds), selectedChoice);
    }

    private static Dictionary<string, DbItemTemplate> LoadTemplates(HashSet<string> ids)
    {
        Dictionary<string, DbItemTemplate> templates = new(StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0) return templates;
        foreach (DbItemTemplate template in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(ids)))
            templates[template.Id_nb] = template;
        return templates;
    }

    private static void ExecuteOne(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorAction action, IReadOnlyDictionary<string, DbItemTemplate> templates)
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
                if (templates.TryGetValue(action.Value, out DbItemTemplate give)) Give(player, give, Math.Max(1, action.Amount));
                else WarnMissingItem(action.Value, action.Type);
                break;
            case "remove-item":
                if (templates.TryGetValue(action.Value, out DbItemTemplate remove)) Remove(player, remove, Math.Max(1, action.Amount));
                else WarnMissingItem(action.Value, action.Type);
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
                _ = new ECSGameTimer(player, _ =>
                {
                    if (runtime.Status == QuestDirectorRuntimeStatus.Active)
                        QuestDirectorNpcBehaviorService.Progress(player, new("timer", action.Target, Amount: durationMs));
                    return 0;
                }, durationMs);
                break;
            }
            case "follow-db-path":
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(action.Target);
                PathPoint path = MovementMgr.LoadPath(action.Value);
                if (npc == null || path == null)
                {
                    Log.Error($"Quest Director could not execute follow-db-path '{action.Value}' for NPC '{action.Target}' after registry validation.");
                    break;
                }
                npc.PathID = action.Value;
                npc.CurrentPathPoint = path;
                npc.MoveOnPath(path.MaxSpeed);
                break;
            }
            default:
                Log.Warn($"Quest Director action '{action.Type}' has no world executor.");
                break;
        }
    }

    private static void GrantRewards(GamePlayer player, QuestDirectorRewards rewards, IReadOnlyDictionary<string, DbItemTemplate> templates, QuestDirectorRewardItem selectedChoice)
    {
        if (rewards.Experience > 0) player.GainExperience(eXPSource.Quest, rewards.Experience);
        if (rewards.Money > 0) player.AddMoney(EMoneySource.QuestReward, rewards.Money, "You receive {0} for completing your quest.");
        if (rewards.RealmPoints > 0) player.GainRealmPoints(rewards.RealmPoints);
        if (rewards.BountyPoints > 0) player.GainBountyPoints(rewards.BountyPoints);
        for (int i = 0; i < rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem reward = rewards.Items[i];
            if (reward.Choice && (selectedChoice == null || !string.Equals(reward.ItemId, selectedChoice.ItemId, StringComparison.OrdinalIgnoreCase))) continue;
            if (templates.TryGetValue(reward.ItemId, out DbItemTemplate template)) Give(player, template, reward.Count);
            else WarnMissingItem(reward.ItemId, "reward");
        }
    }

    private static void Give(GamePlayer player, DbItemTemplate template, int count)
    {
        for (int i = 0; i < count; i++)
        {
            DbInventoryItem item = GameInventoryItem.Create(template);
            if (player.ReceiveItem(null, item)) continue;
            player.CreateItemOnTheGround(item);
            player.Out.SendMessage($"Your backpack is full, so {template.Name} was placed on the ground.", eChatType.CT_Important, eChatLoc.CL_PopupWindow);
        }
    }

    private static void Remove(GamePlayer player, DbItemTemplate template, int count)
    {
        lock (player.Inventory.Lock)
        {
            int remaining = count;
            while (remaining > 0)
            {
                DbInventoryItem item = player.Inventory.GetFirstItemByID(template.Id_nb, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                if (item == null) break;
                int take = Math.Min(remaining, Math.Max(1, item.Count));
                if (take < item.Count) player.Inventory.RemoveCountFromStack(item, take);
                else player.Inventory.RemoveItem(item);
                remaining -= take;
            }
            if (remaining > 0)
                player.Out.SendMessage($"You do not have enough {template.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    private static void WarnMissingItem(string itemId, string context) =>
        Log.Error($"Quest Director {context} references item template '{itemId}' after registry validation.");
}
