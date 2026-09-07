using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Evaluates player/world conditions without putting world dependencies in the deterministic runtime.</summary>
public static class QuestDirectorConditionEvaluator
{
    public static bool MatchesAll(
        GamePlayer player,
        IReadOnlyList<QuestDirectorCondition> conditions,
        IReadOnlyDictionary<string, string> state = null)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            QuestDirectorCondition condition = conditions[i];
            bool matched = condition.Type.Equals("state-is", StringComparison.OrdinalIgnoreCase)
                ? state != null && state.TryGetValue(condition.Name, out string value) &&
                    string.Equals(value, condition.Value, StringComparison.OrdinalIgnoreCase)
                : Matches(player, condition);
            if (condition.Negate) matched = !matched;
            if (!matched) return false;
        }
        return true;
    }

    public static bool Matches(GamePlayer player, QuestDirectorCondition condition)
    {
        if (player == null || condition == null) return false;
        switch (condition.Type.ToLowerInvariant())
        {
            case "level":
                return int.TryParse(condition.Value, out int level) && player.Level == level;
            case "realm":
                return string.Equals(player.Realm.ToString(), condition.Value, StringComparison.OrdinalIgnoreCase) ||
                    (int.TryParse(condition.Value, out int realm) && (int)player.Realm == realm);
            case "class":
                return string.Equals(player.CharacterClass?.Name, condition.Value, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(player.CharacterClass?.BaseName, condition.Value, StringComparison.OrdinalIgnoreCase) ||
                    (int.TryParse(condition.Value, out int classId) && player.CharacterClass?.ID == classId);
            case "quest-active":
                return QuestDirectorNpcBehaviorService.TryGetRuntime(player, condition.Value, out QuestDirectorRuntimeState runtime) &&
                    runtime.Status == QuestDirectorRuntimeStatus.Active;
            case "quest-completed":
                return QuestDirectorPersistenceService.HasCompleted(player, condition.Value);
            case "has-item":
                int required = Math.Max(1, condition.Count);
                int count = 0;
                lock (player.Inventory.Lock)
                {
                    for (int slot = (int)eInventorySlot.FirstBackpack; slot <= (int)eInventorySlot.LastBackpack; slot++)
                    {
                        DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)slot);
                        if (item == null || !string.Equals(item.Id_nb, condition.Value, StringComparison.OrdinalIgnoreCase)) continue;
                        count += Math.Min(required - count, Math.Max(1, item.Count));
                        if (count >= required) return true;
                    }
                }
                return false;
            case "in-area":
                foreach (object currentArea in player.CurrentAreas)
                    if (currentArea is AbstractArea area &&
                        (string.Equals(area.DatabaseObjectId, condition.Value, StringComparison.OrdinalIgnoreCase) ||
                         (int.TryParse(condition.Value, out int areaId) && area.ID == areaId))) return true;
                return false;
            case "near-npc":
                GameNPC npc = WorldMgr.GetNPCByInternalID(condition.Value);
                return npc != null && player.IsWithinRadius(npc, Math.Max(1, condition.Radius));
            default:
                return false;
        }
    }
}
