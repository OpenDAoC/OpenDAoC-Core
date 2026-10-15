using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Explicitly authored recovery for characters that were already in a quest when quest-item
/// protection was introduced. It runs only while restoring an existing runtime; newly accepted
/// quests use their normal authored acquisition path. The current-step check makes this safe to
/// run on every restore: a later handoff can repair a later listed item without regranting earlier ones.
/// </summary>
internal static class QuestDirectorLegacyRepairService
{
    internal static bool TryRepair(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null || runtime.Status is not QuestDirectorRuntimeStatus.Active and not QuestDirectorRuntimeStatus.AwaitingRewardChoice and not QuestDirectorRuntimeStatus.RewardsPending)
            return false;

        IReadOnlyList<QuestDirectorRepairItem> repairs = runtime.BoundDefinition.LegacyRepairItems;
        if (repairs == null || repairs.Count == 0)
            return false;

        bool changed = false;
        for (int index = 0; index < repairs.Count; index++)
        {
            QuestDirectorRepairItem repair = repairs[index];
            if (!IsRequiredByCurrentStep(runtime.CurrentStep, repair.ItemId))
                continue;

            int owned = CountOwned(player, repair.ItemId);
            int missing = Math.Max(0, repair.Count - owned);
            if (missing == 0)
                continue;

            if (StartDbCache.GetItemTemplate(repair.ItemId) is not DbItemTemplate template)
                continue;

            if (!QuestDirectorActionExecutor.GiveProtectedItem(player, template, missing))
            {
                player.Out.SendMessage($"Make room in your backpack so the quest item {template.Name} can be restored.",
                    eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return changed;
            }

            changed = true;
        }

        return changed;
    }

    private static bool IsRequiredByCurrentStep(QuestDirectorStep step, string itemId)
    {
        if (step == null)
            return false;

        for (int index = 0; index < step.Objectives.Count; index++)
        {
            QuestDirectorObjective objective = step.Objectives[index];
            if ((objective.Type is "deliver-item" or "use-item" or "equip-item") &&
                string.Equals(objective.ItemId, itemId, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static int CountOwned(GamePlayer player, string itemId)
    {
        int count = 0;
        List<DbInventoryItem> items = player.Inventory.AllItems;
        for (int index = 0; index < items.Count; index++)
        {
            DbInventoryItem item = items[index];
            if (item != null && string.Equals(item.Id_nb, itemId, StringComparison.OrdinalIgnoreCase))
                count += Math.Max(0, item.Count);
        }
        return count;
    }
}
