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
        GameEventMgr.AddHandler(AreaEvent.PlayerEnter, QuestDirectorNpcBehaviorService.OnAreaEvent);
        GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, OnGameEntered);
        GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerLeaving);
        GameEventMgr.AddHandler(GamePlayerEvent.Linkdeath, OnPlayerLeaving);
    }

    public static void Save(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player?.DBCharacter == null || runtime == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        Dictionary<string, DbCharacterXQuestDirector> rows = GetRows(player);
        rows.TryGetValue(runtime.QuestId, out DbCharacterXQuestDirector before);
        var old = before == null ? default : (before.CurrentStepId, before.RuntimeStatus, before.ProgressJson);
        SaveSnapshot(rows, runtime.CreateSnapshot(), player.DBCharacter.ObjectId,
            static (row, created) => created ? GameServer.Database.AddObject(row) : GameServer.Database.SaveObject(row));
        if (rows.TryGetValue(runtime.QuestId, out DbCharacterXQuestDirector after) && NeedsIndicatorRepaint(before, old, after, runtime))
            player.RefreshQuestIndicators();
    }

    // Repaint NPC quest indicators when the quest started, moved step or ended, or when progress changed on a
    // step that has NPC objectives (talking to one of two NPCs clears that NPC's marker). Kill counts on a
    // kill-only step change nothing visible.
    private static bool NeedsIndicatorRepaint(DbCharacterXQuestDirector before, (string Step, int Status, string Progress) old,
        DbCharacterXQuestDirector after, QuestDirectorRuntimeState runtime)
    {
        if (before == null || old.Step != after.CurrentStepId || old.Status != after.RuntimeStatus) return true;
        if (old.Progress == after.ProgressJson) return false;
        QuestDirectorStep step = runtime.CurrentStep;
        if (step == null) return false;
        foreach (QuestDirectorObjective objective in step.Objectives)
            if (QuestDirectorRuntimeState.IsNpcObjective(objective.Type)) return true;
        return false;
    }

    // Caller owns the player gate; detached snapshot tests use private row dictionaries.
    internal static void SaveSnapshot(Dictionary<string, DbCharacterXQuestDirector> rows, QuestDirectorRuntimeSnapshot snapshot,
        string characterId, Func<DbCharacterXQuestDirector, bool, bool> write)
    {
        bool created = !rows.TryGetValue(snapshot.QuestId, out DbCharacterXQuestDirector row);
        row ??= new() { CharacterId = characterId, QuestId = snapshot.QuestId };
        var previous = (row.DefinitionVersion, row.CurrentStepId, row.RuntimeStatus, row.CompletionCount,
            row.VariablesJson, row.ProgressJson, row.SelectedRewardItemId, row.TerminalReason, row.ScheduledActionsJson,
            row.Dirty, row.LastTimeRowUpdated);
        try
        {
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
            if (!write(row, created)) throw new InvalidOperationException($"Could not persist Quest Director '{snapshot.QuestId}'.");
            if (created) rows[snapshot.QuestId] = row;
        }
        catch
        {
            // Cached eligibility/completion state must describe the last successful save.
            (row.DefinitionVersion, row.CurrentStepId, row.RuntimeStatus, row.CompletionCount,
                row.VariablesJson, row.ProgressJson, row.SelectedRewardItemId, row.TerminalReason, row.ScheduledActionsJson,
                row.Dirty, row.LastTimeRowUpdated) = previous;
            throw;
        }
    }

    internal static void SaveTestingState(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        using var ownership = DirectorExecutionGate.For(player).Enter();
        var rows = GetRows(player);
        SaveTestingSnapshot(rows, runtime.CreateSnapshot(), player.DBCharacter.ObjectId,
            static (row, created) => created ? GameServer.Database.AddObject(row) : GameServer.Database.SaveObject(row));
    }

    internal static void SaveTestingSnapshot(Dictionary<string, DbCharacterXQuestDirector> rows,
        QuestDirectorRuntimeSnapshot snapshot, string characterId, Func<DbCharacterXQuestDirector, bool, bool> write)
    {
        rows.TryGetValue(snapshot.QuestId, out var row);
        int previousCount = row?.CompletionCount ?? 0;
        SaveSnapshot(rows, snapshot, characterId, (saved, created) =>
        {
            saved.CompletionCount = snapshot.Status == QuestDirectorRuntimeStatus.Completed ? Math.Max(1, previousCount) : 0;
            return write(saved, created);
        });
    }

    public static int Restore(GamePlayer player)
    {
        if (player?.DBCharacter == null) return 0;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        int restored = 0;
        Dictionary<string, DbCharacterXQuestDirector> rows = GetRows(player);
        List<DbCharacterXQuestDirector> persisted = new(rows.Values);
        foreach (DbCharacterXQuestDirector row in persisted)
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
                bool repaired = QuestDirectorLegacyRepairService.TryRepair(player, runtime);
                if (repaired)
                    Save(player, runtime);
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
        if (player == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        foreach (QuestDirectorRuntimeState runtime in QuestDirectorNpcBehaviorService.GetRuntimes(player)) Save(player, runtime);
    }

    public static bool CanStart(GamePlayer player, QuestDirectorDefinition definition, out string error) =>
        CanStart(player, definition, describe: true, out error);

    internal static bool CanStart(GamePlayer player, QuestDirectorDefinition definition, bool describe, out string error)
    {
        error = null;
        if (player?.DBCharacter == null || definition == null) return true;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        Dictionary<string, DbCharacterXQuestDirector> rows = GetRows(player);
        if (!rows.TryGetValue(definition.Id, out DbCharacterXQuestDirector row)) return true;
        QuestDirectorRuntimeStatus status = (QuestDirectorRuntimeStatus)row.RuntimeStatus;
        if (status == QuestDirectorRuntimeStatus.Active || status == QuestDirectorRuntimeStatus.AwaitingRewardChoice || status == QuestDirectorRuntimeStatus.RewardsPending)
        {
            error = describe ? $"Quest '{definition.Name}' is already active." : null;
            return false;
        }
        if (definition.RepeatLimit > 0 && row.CompletionCount >= definition.RepeatLimit)
        {
            error = describe ? $"Quest '{definition.Name}' has already been completed {row.CompletionCount} time(s), reaching its repeat limit of {definition.RepeatLimit}." : null;
            return false;
        }
        return true;
    }

    internal static bool HasCompleted(GamePlayer player, string questId)
    {
        if (player?.DBCharacter == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        Dictionary<string, DbCharacterXQuestDirector> rows = GetRows(player);
        return rows.TryGetValue(questId, out DbCharacterXQuestDirector row) && row.CompletionCount > 0;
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
        if (sender is GamePlayer player)
        {
            QuestDirectorNpcBehaviorService.Resume(player);
            Restore(player);
        }
    }

    private static void OnPlayerLeaving(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (sender is GamePlayer player)
        {
            try { QuestDirectorNpcBehaviorService.FlushEvents(player); }
            finally
            {
                // A failed pending action must not leave callbacks running after logout.
                QuestDirectorNpcBehaviorService.Suspend(player);
                SaveAll(player);
            }
        }
    }
}
