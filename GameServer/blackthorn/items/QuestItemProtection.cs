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
        return item != null && (item.IsQuestItem || QuestDirectorRegistry.IsQuestItemId(item.Id_nb));
    }

    /// <summary>Marks a quest item in memory. Inventory persistence writes the dirty row normally.</summary>
    public static bool Mark(DbInventoryItem item)
    {
        if (!IsProtected(item))
            return false;

        bool changed = !item.IsQuestItem || !item.IsLocked;
        item.IsQuestItem = true;
        item.IsLocked = true;
        return changed;
    }
}
