using DOL.Database;
using Blackthorn.GS.QuestDirector;

namespace DOL.GS;

/// <summary>
/// Identifies quest progression items and applies the persistent server-side marker used by
/// all player-facing item destruction and economic paths. IsLocked remains useful for the
/// client-facing lock state, but it is deliberately not the authority for quest items because
/// players are allowed to turn ordinary locks off.
/// </summary>
public static class QuestItemProtection
{
    public static bool IsProtected(DbInventoryItem item)
    {
        return item != null && (item.IsQuestItem ||
            (QuestDirectorRegistry.IsQuestItemId(item.Id_nb) &&
             !QuestDirectorRegistry.IsRewardItemId(item.Id_nb)));
    }

    /// <summary>
    /// Clears a quest-item mark that older rules put on an ordinary item (a bought Battlegrounds
    /// Medallion was locked because the Thidranki intro asks for one). Formal completion rewards
    /// are ordinary as well. Only ids the Quest Director now names as ordinary items are touched.
    /// </summary>
    public static bool UnmarkOrdinary(DbInventoryItem item)
    {
        if (item == null || !item.IsQuestItem || !QuestDirectorRegistry.IsOrdinaryItemId(item.Id_nb))
            return false;

        item.IsQuestItem = false;
        item.IsLocked = false;
        return true;
    }

    /// <summary>
    /// Marks a quest item in memory. Explicit progression handouts use <paramref name="explicitQuestItem"/>
    /// so a shared item ID can still be protected for that handoff even when the same ID is also a
    /// formal completion reward. Inventory persistence writes the dirty row normally.
    /// </summary>
    public static bool Mark(DbInventoryItem item, bool explicitQuestItem = false)
    {
        if (item == null || (!explicitQuestItem && !IsProtected(item)))
            return false;

        bool changed = !item.IsQuestItem || !item.IsLocked;
        item.IsQuestItem = true;
        item.IsLocked = true;
        return changed;
    }
}
