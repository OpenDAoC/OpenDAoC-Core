using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.Logging;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Durable, per-character storage and login restoration for Quest Director runtimes.</summary>
public static class QuestDirectorPersistenceService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(QuestDirectorPersistenceService));
    private static readonly ConditionalWeakTable<GamePlayer, Dictionary<string, DbCharacterXQuestDirector>> Rows = new();
    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, OnGameEntered);
        GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerLeaving);
        GameEventMgr.AddHandler(GamePlayerEvent.Linkdeath, OnPlayerLeaving);
    }

    public static void Save(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player?.DBCharacter == null || runtime == null) return;
        Dictionary<string, DbCharacterXQuestDirector> rows = GetRows(player);
        QuestDirectorRuntimeSnapshot snapshot = runtime.CreateSnapshot();
        bool created = !rows.TryGetValue(runtime.QuestId, out DbCharacterXQuestDirector row);
        if (created)
        {
            row = new() { CharacterId = player.DBCharacter.ObjectId, QuestId = runtime.QuestId };
            rows[runtime.QuestId] = row;
        }
        row.DefinitionVersion = snapshot.DefinitionVersion;
        row.CurrentStepId = snapshot.CurrentStepId;
        if (snapshot.Status == QuestDirectorRuntimeStatus.Completed &&
            (created || (QuestDirectorRuntimeStatus)row.RuntimeStatus != QuestDirectorRuntimeStatus.Completed))
            row.CompletionCount++;
        row.RuntimeStatus = (int)snapshot.Status;
        row.VariablesJson = JsonSerializer.Serialize(snapshot.Variables);
        row.ProgressJson = JsonSerializer.Serialize(snapshot.ObjectiveProgress);
        row.SelectedRewardItemId = snapshot.SelectedRewardItemId;
        row.TerminalReason = snapshot.TerminalReason;
        row.ScheduledActionsJson = JsonSerializer.Serialize(snapshot.ScheduledActions ?? Array.Empty<QuestDirectorScheduledAction>());
        if (created) GameServer.Database.AddObject(row);
        else GameServer.Database.SaveObject(row);
    }

    public static int Restore(GamePlayer player)
    {
        if (player?.DBCharacter == null) return 0;
        int restored = 0;
        foreach (DbCharacterXQuestDirector row in GetRows(player).Values)
        {
            QuestDirectorRuntimeStatus persistedStatus = (QuestDirectorRuntimeStatus)row.RuntimeStatus;
            IReadOnlyList<QuestDirectorScheduledAction> scheduledActions = DeserializeList<QuestDirectorScheduledAction>(row.ScheduledActionsJson);
            if (persistedStatus != QuestDirectorRuntimeStatus.Active &&
                persistedStatus != QuestDirectorRuntimeStatus.AwaitingRewardChoice &&
                persistedStatus != QuestDirectorRuntimeStatus.RewardsPending &&
                scheduledActions.Count == 0) continue;
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, row.QuestId, out _)) continue;
            if (!QuestDirectorRegistry.TryGet(row.QuestId, out QuestDirectorDefinition definition))
            {
                Log.Warn($"Character '{player.DBCharacter.ObjectId}' has persisted Quest Director '{row.QuestId}', but that definition is not loaded.");
                continue;
            }
            try
            {
                QuestDirectorRuntimeSnapshot snapshot = new(
                    row.QuestId,
                    row.DefinitionVersion,
                    row.CurrentStepId,
                    (QuestDirectorRuntimeStatus)row.RuntimeStatus,
                    Deserialize<string>(row.VariablesJson),
                    Deserialize<int>(row.ProgressJson),
                    row.SelectedRewardItemId,
                    row.TerminalReason,
                    scheduledActions);
                QuestDirectorRuntimeState runtime = QuestDirectorRegistry.RestoreRuntime(definition, snapshot, player);
                QuestDirectorActionExecutor.ResumeScheduledActions(player, runtime);
                QuestDirectorNpcBehaviorService.ResumeTerminalState(player, runtime);
                restored++;
            }
            catch (Exception ex)
            {
                Log.Error($"Could not restore Quest Director '{row.QuestId}' for character '{player.DBCharacter.ObjectId}'. The persisted row was retained for recovery.", ex);
            }
        }
        return restored;
    }

    public static void SaveAll(GamePlayer player)
    {
        foreach (QuestDirectorRuntimeState runtime in QuestDirectorNpcBehaviorService.GetRuntimes(player)) Save(player, runtime);
    }

    public static bool CanStart(GamePlayer player, QuestDirectorDefinition definition, out string error)
    {
        error = null;
        if (player?.DBCharacter == null || definition == null) return true;
        if (!GetRows(player).TryGetValue(definition.Id, out DbCharacterXQuestDirector row)) return true;
        QuestDirectorRuntimeStatus status = (QuestDirectorRuntimeStatus)row.RuntimeStatus;
        if (status == QuestDirectorRuntimeStatus.Active || status == QuestDirectorRuntimeStatus.AwaitingRewardChoice || status == QuestDirectorRuntimeStatus.RewardsPending)
        {
            error = $"Quest '{definition.Name}' is already active.";
            return false;
        }
        if (definition.RepeatLimit > 0 && row.CompletionCount >= definition.RepeatLimit)
        {
            error = $"Quest '{definition.Name}' has already been completed {row.CompletionCount} time(s), reaching its repeat limit of {definition.RepeatLimit}.";
            return false;
        }
        return true;
    }

    internal static bool HasCompleted(GamePlayer player, string questId)
    {
        return player?.DBCharacter != null &&
            GetRows(player).TryGetValue(questId, out DbCharacterXQuestDirector row) &&
            row.CompletionCount > 0;
    }

    private static Dictionary<string, DbCharacterXQuestDirector> GetRows(GamePlayer player)
    {
        return Rows.GetValue(player, key =>
        {
            Dictionary<string, DbCharacterXQuestDirector> rows = new(StringComparer.OrdinalIgnoreCase);
            foreach (DbCharacterXQuestDirector row in GameServer.Database.SelectObjects<DbCharacterXQuestDirector>(
                         DB.Column("CharacterId").IsEqualTo(key.DBCharacter.ObjectId)))
            {
                if (!rows.TryGetValue(row.QuestId, out DbCharacterXQuestDirector existing) || row.LastTimeRowUpdated > existing.LastTimeRowUpdated)
                    rows[row.QuestId] = row;
            }
            return rows;
        });
    }

    private static Dictionary<string, T> Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.OrdinalIgnoreCase);
        return JsonSerializer.Deserialize<Dictionary<string, T>>(json) ?? new(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<T> DeserializeList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<T>();
        return JsonSerializer.Deserialize<List<T>>(json) ?? new List<T>();
    }

    private static void OnGameEntered(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (sender is GamePlayer player) Restore(player);
    }

    private static void OnPlayerLeaving(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (sender is GamePlayer player) SaveAll(player);
    }
}
