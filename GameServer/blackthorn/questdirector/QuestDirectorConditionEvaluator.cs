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
                return int.TryParse(condition.Value, out int level) && player.Level >= level;
            case "realm":
                return Enum.TryParse(condition.Value, true, out eRealm namedRealm) && player.Realm == namedRealm ||
                    int.TryParse(condition.Value, out int realm) && (int)player.Realm == realm;
            case "class":
                return MatchesClass(player, condition.Value);
            case "class-any":
                foreach (string value in condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    if (MatchesClass(player, value)) return true;
                return false;
            case "quest-active":
                return QuestDirectorNpcBehaviorService.TryGetRuntime(player, condition.Value, out QuestDirectorRuntimeState runtime) &&
                    runtime.Status == QuestDirectorRuntimeStatus.Active;
            case "quest-step":
                return QuestDirectorNpcBehaviorService.TryGetRuntime(player, condition.Value, out QuestDirectorRuntimeState stepRuntime) &&
                    stepRuntime.Status == QuestDirectorRuntimeStatus.Active &&
                    string.Equals(stepRuntime.CurrentStepId, condition.Name, StringComparison.OrdinalIgnoreCase);
            case "quest-completed":
                return QuestDirectorPersistenceService.HasCompleted(player, condition.Value);
            case "quest-completed-any":
                foreach (string questId in condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    if (QuestDirectorPersistenceService.HasCompleted(player, questId)) return true;
                return false;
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

    public static bool MatchesClass(GamePlayer player, string value) =>
        player?.CharacterClass != null && MatchesClass(
            player.CharacterClass.ID,
            player.CharacterClass.Name,
            player.CharacterClass.BaseName,
            value);

    internal static bool MatchesClass(int playerClassId, string playerClassName, string playerBaseClassName, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;

        foreach (string candidate in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(playerClassName, candidate, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(playerBaseClassName, candidate, StringComparison.OrdinalIgnoreCase) ||
                int.TryParse(candidate, out int classId) && playerClassId == classId ||
                Enum.TryParse(candidate, true, out eCharacterClass namedClass) && playerClassId == (int)namedClass)
                return true;
        }

        return false;
    }
}
