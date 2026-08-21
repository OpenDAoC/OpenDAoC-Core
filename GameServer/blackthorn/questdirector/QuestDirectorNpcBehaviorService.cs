using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Dispatches NPC Director events embedded in the active step of a player's Quest Director runtime.
/// The world NPC is shared, but selection and event execution are scoped to the interacting player.
/// </summary>
public static class QuestDirectorNpcBehaviorService
{
    private sealed class PlayerBindings
    {
        public readonly List<QuestDirectorRuntimeState> Runtimes = new();
        public readonly Dictionary<string, ScopedRuntime> NpcRuntimes = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, ScopedTimer> Timers = new(StringComparer.OrdinalIgnoreCase);
        public bool EventHandlersAttached;
    }

    private sealed record ScopedRuntime(int Version, string StepId, NpcDirectorRuntime Runtime);
    private sealed record ScopedTimer(string StepId, ECSGameTimer Timer);
    private static readonly ConditionalWeakTable<GamePlayer, PlayerBindings> Bindings = new();

    public static void Attach(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        if (runtime == null) throw new ArgumentNullException(nameof(runtime));
        PlayerBindings bindings = Bindings.GetOrCreateValue(player);
        lock (bindings)
        {
            if (!bindings.Runtimes.Contains(runtime)) bindings.Runtimes.Add(runtime);
            if (!bindings.EventHandlersAttached)
            {
                GameEventMgr.AddHandler(player, GameLivingEvent.EnemyKilled, OnPlayerEvent);
                GameEventMgr.AddHandler(player, GamePlayerEvent.UseSlot, OnPlayerEvent);
                GameEventMgr.AddHandler(player, AreaEvent.PlayerEnter, OnPlayerEvent);
                bindings.EventHandlersAttached = true;
            }
            ScheduleStepTimer(player, bindings, runtime);
            QuestDirectorJournalService.Attach(player, runtime);
        }
    }

    public static void Detach(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
        lock (bindings)
        {
            bindings.Runtimes.Remove(runtime);
            QuestDirectorJournalService.Detach(player, runtime.QuestId);
            string prefix = runtime.QuestId + ":";
            foreach (string key in new List<string>(bindings.NpcRuntimes.Keys))
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) bindings.NpcRuntimes.Remove(key);
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer timer)) timer.Timer.Stop();
            if (bindings.Runtimes.Count == 0 && bindings.EventHandlersAttached)
            {
                GameEventMgr.RemoveHandler(player, GameLivingEvent.EnemyKilled, OnPlayerEvent);
                GameEventMgr.RemoveHandler(player, GamePlayerEvent.UseSlot, OnPlayerEvent);
                GameEventMgr.RemoveHandler(player, AreaEvent.PlayerEnter, OnPlayerEvent);
                bindings.EventHandlersAttached = false;
            }
        }
    }

    public static bool TryGetRuntime(GamePlayer player, string questId, out QuestDirectorRuntimeState runtime)
    {
        runtime = null;
        if (player == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        lock (bindings)
        {
            for (int i = 0; i < bindings.Runtimes.Count; i++)
            {
                if (!string.Equals(bindings.Runtimes[i].QuestId, questId, StringComparison.OrdinalIgnoreCase)) continue;
                runtime = bindings.Runtimes[i];
                return true;
            }
        }
        return false;
    }

    public static bool Detach(GamePlayer player, string questId)
    {
        if (!TryGetRuntime(player, questId, out QuestDirectorRuntimeState runtime)) return false;
        Detach(player, runtime);
        return true;
    }

    public static IReadOnlyList<QuestDirectorRuntimeState> GetRuntimes(GamePlayer player)
    {
        if (player == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return Array.Empty<QuestDirectorRuntimeState>();
        lock (bindings) return new List<QuestDirectorRuntimeState>(bindings.Runtimes);
    }

    public static bool HandleInteract(GamePlayer player, GameNPC npc)
    {
        bool offered = QuestDirectorOfferService.TryOffer(player, npc);
        ProgressNpcObjective(player, npc, new("interact-npc", npc?.InternalID));
        return Dispatch(player, npc, null, false) || offered;
    }

    public static bool HandleWhisper(GamePlayer player, GameNPC npc, string phrase)
    {
        ProgressNpcObjective(player, npc, new("whisper-npc", npc?.InternalID, Phrase: phrase));
        return Dispatch(player, npc, phrase, true);
    }

    public static bool HandleReceiveItem(GamePlayer player, GameNPC npc, string itemId)
    {
        bool objectiveHandled = ProgressNpcObjective(player, npc, new("deliver-item", npc?.InternalID, ItemId: itemId));
        return Dispatch(player, npc, itemId, false, true) || objectiveHandled;
    }

    public static bool Progress(GamePlayer player, QuestDirectorObjectiveSignal signal)
    {
        if (player == null || signal == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        bool matched = false;
        lock (bindings)
        {
            for (int i = bindings.Runtimes.Count - 1; i >= 0; i--)
            {
                QuestDirectorRuntimeState runtime = bindings.Runtimes[i];
                QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(signal);
                matched |= result.Matched;
                if (result.Matched) QuestDirectorPersistenceService.Save(player, runtime);
                if (result.Matched) QuestDirectorJournalService.Refresh(player, runtime);
                if (result.ObjectiveCompleted)
                {
                    QuestDirectorActionExecutor.Execute(player, runtime, result.Actions, false);
                    if (runtime.Status == QuestDirectorRuntimeStatus.Abandoned)
                    {
                        runtime.ApplyAbandonCleanup();
                        QuestDirectorActionExecutor.Execute(player, runtime, runtime.BoundDefinition.OnAbandon, false);
                        QuestDirectorPersistenceService.Save(player, runtime);
                    }
                    ResumeTerminalState(player, runtime);
                    NotifyProgress(player, runtime, result);
                    ScheduleStepTimer(player, bindings, runtime);
                    if (runtime.Status is QuestDirectorRuntimeStatus.Failed or QuestDirectorRuntimeStatus.Abandoned)
                        Detach(player, runtime);
                }
            }
        }
        return matched;
    }

    public static bool ChooseReward(GamePlayer player, string questId, string itemId, out string message)
    {
        message = null;
        if (!TryGetRuntime(player, questId, out QuestDirectorRuntimeState runtime))
        {
            message = $"Quest '{questId}' is not active.";
            return false;
        }
        if (!runtime.TryChooseReward(itemId, out QuestDirectorRewardItem selected))
        {
            message = $"'{itemId}' is not an available reward for '{runtime.BoundDefinition.Name}'.";
            return false;
        }
        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorJournalService.Refresh(player, runtime);
        CompletePendingRewards(player, runtime);
        message = $"You chose {selected.ItemId} and completed {runtime.BoundDefinition.Name}.";
        return true;
    }

    public static bool Abandon(GamePlayer player, string questId, out string message)
    {
        message = null;
        if (!TryGetRuntime(player, questId, out QuestDirectorRuntimeState runtime) || runtime.Status != QuestDirectorRuntimeStatus.Active)
        {
            message = $"Quest '{questId}' is not active.";
            return false;
        }
        if (!runtime.Abandon("Abandoned by the player."))
        {
            message = $"Quest '{runtime.BoundDefinition.Name}' could not be abandoned.";
            return false;
        }
        QuestDirectorActionExecutor.Execute(player, runtime, runtime.BoundDefinition.OnAbandon, false);
        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorJournalService.Refresh(player, runtime);
        Detach(player, runtime);
        message = $"You abandoned {runtime.BoundDefinition.Name}.";
        return true;
    }

    public static void ResumeTerminalState(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (runtime.Status == QuestDirectorRuntimeStatus.RewardsPending)
        {
            CompletePendingRewards(player, runtime);
            return;
        }
        if (runtime.Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice) return;
        IReadOnlyList<QuestDirectorRewardItem> choices = runtime.GetRewardChoices();
        List<string> itemIds = new(choices.Count);
        for (int i = 0; i < choices.Count; i++) itemIds.Add(choices[i].ItemId);
        player.Out.SendMessage(
            $"Choose a reward for {runtime.BoundDefinition.Name}: {string.Join(", ", itemIds)}. Use /questreward {runtime.QuestId} <item id>.",
            eChatType.CT_Important,
            eChatLoc.CL_PopupWindow);
    }

    private static void CompletePendingRewards(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (runtime.Status != QuestDirectorRuntimeStatus.RewardsPending) return;
        QuestDirectorActionExecutor.GrantCompletionRewards(player, runtime, runtime.GetSelectedRewardChoice());
        if (!runtime.CompleteRewardDelivery()) return;
        QuestDirectorPersistenceService.Save(player, runtime);
        Detach(player, runtime);
    }

    private static void ScheduleStepTimer(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState runtime)
    {
        QuestDirectorStep step = runtime.CurrentStep;
        if (runtime.Status != QuestDirectorRuntimeStatus.Active || step == null)
        {
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer terminalTimer)) terminalTimer.Timer.Stop();
            return;
        }
        QuestDirectorObjective timerObjective = null;
        for (int i = 0; i < step.Objectives.Count; i++)
            if (step.Objectives[i].Type.Equals("timer", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(step.Objectives[i].Target)) { timerObjective = step.Objectives[i]; break; }
        if (timerObjective == null)
        {
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer staleTimer)) staleTimer.Timer.Stop();
            return;
        }
        if (bindings.Timers.TryGetValue(runtime.QuestId, out ScopedTimer existing) &&
            string.Equals(existing.StepId, step.Id, StringComparison.OrdinalIgnoreCase) && existing.Timer.IsAlive) return;
        existing?.Timer.Stop();
        int duration = Math.Max(1, timerObjective.DurationMs);
        ECSGameTimer timer = new(player, _ =>
        {
            Progress(player, new("timer", Amount: duration));
            return 0;
        }, duration);
        bindings.Timers[runtime.QuestId] = new(step.Id, timer);
    }

    private static void OnPlayerEvent(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (sender is not GamePlayer player) return;
        if (gameEvent == GameLivingEvent.EnemyKilled && args is EnemyKilledEventArgs killed && killed.Target != null)
        {
            string target = killed.Target is GameNPC npc && !string.IsNullOrWhiteSpace(npc.InternalID)
                ? npc.InternalID
                : killed.Target.Name;
            Progress(player, new("kill", target));
        }
        else if (gameEvent == GamePlayerEvent.UseSlot && args is UseSlotEventArgs used)
        {
            DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)used.Slot);
            if (item != null) Progress(player, new("use-item", ItemId: item.Id_nb));
        }
        else if (gameEvent == AreaEvent.PlayerEnter && args is AreaEventArgs entered)
        {
            string areaId = entered.Area is AbstractArea area && !string.IsNullOrWhiteSpace(area.DatabaseObjectId)
                ? area.DatabaseObjectId
                : entered.Area?.ID.ToString();
            if (!string.IsNullOrWhiteSpace(areaId)) Progress(player, new("enter-area", AreaId: areaId));
        }
    }

    private static bool ProgressNpcObjective(GamePlayer player, GameNPC npc, QuestDirectorObjectiveSignal signal)
    {
        if (Progress(player, signal)) return true;
        if (npc?.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            return Progress(player, signal with { Target = director.DefinitionId });
        return false;
    }

    private static void NotifyProgress(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorProgressResult result)
    {
        if (runtime.Status == QuestDirectorRuntimeStatus.Completed)
            player.Out.SendMessage($"Quest complete: {runtime.BoundDefinition.Name}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        else if (runtime.Status == QuestDirectorRuntimeStatus.Failed)
            player.Out.SendMessage(
                string.IsNullOrWhiteSpace(runtime.TerminalReason)
                    ? $"Quest failed: {runtime.BoundDefinition.Name}"
                    : $"Quest failed: {runtime.BoundDefinition.Name} — {runtime.TerminalReason}",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        else if (runtime.Status == QuestDirectorRuntimeStatus.Abandoned)
            player.Out.SendMessage(
                string.IsNullOrWhiteSpace(runtime.TerminalReason)
                    ? $"Quest abandoned: {runtime.BoundDefinition.Name}"
                    : $"Quest abandoned: {runtime.BoundDefinition.Name} — {runtime.TerminalReason}",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        else if (runtime.Status == QuestDirectorRuntimeStatus.AwaitingRewardChoice)
            return;
        else
        {
            QuestDirectorStep step = FindStep(runtime.BoundDefinition, result.CurrentStepId);
            player.Out.SendMessage($"Quest updated: {step?.Title ?? result.CurrentStepId}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }

    private static bool Dispatch(GamePlayer player, GameNPC npc, string phrase, bool whisper, bool receiveItem = false)
    {
        if (player == null || npc == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        bool handled = false;
        lock (bindings)
        {
            for (int i = 0; i < bindings.Runtimes.Count; i++)
            {
                QuestDirectorRuntimeState quest = bindings.Runtimes[i];
                QuestDirectorStep step = FindStep(quest.BoundDefinition, quest.CurrentStepId);
                if (step == null) continue;
                for (int j = 0; j < step.NpcBehaviors.Count; j++)
                {
                    QuestDirectorNpcBehavior behavior = step.NpcBehaviors[j];
                    bool matchesNpc = string.Equals(behavior.NpcId, npc.InternalID, StringComparison.OrdinalIgnoreCase);
                    bool matchesDirector = npc.Brain is NpcDirectorBrain attachedDirector
                        && !string.IsNullOrWhiteSpace(behavior.DirectorId)
                        && string.Equals(behavior.DirectorId, attachedDirector.DefinitionId, StringComparison.OrdinalIgnoreCase);
                    if (!matchesNpc && !matchesDirector) continue;
                    NpcDirectorRuntime runtime = GetRuntime(bindings, quest, step, behavior, npc);
                    if (runtime == null) continue;
                    if (receiveItem) handled |= runtime.OnReceiveItem(player, phrase);
                    else { if (whisper) runtime.OnWhisper(player, phrase); else runtime.OnInteract(player); handled = true; }
                }
            }
        }
        return handled;
    }

    private static NpcDirectorRuntime GetRuntime(PlayerBindings bindings, QuestDirectorRuntimeState quest, QuestDirectorStep step, QuestDirectorNpcBehavior behavior, GameNPC npc)
    {
        if (npc.Brain is not StandardMobBrain brain) return null;
        string key = $"{quest.QuestId}:{step.Id}:{behavior.NpcId}:{behavior.DirectorId}";
        if (bindings.NpcRuntimes.TryGetValue(key, out ScopedRuntime cached) && cached.Version == quest.BoundVersion && string.Equals(cached.StepId, step.Id, StringComparison.OrdinalIgnoreCase))
            return cached.Runtime;
        NpcDirectorDefinition inherited = null;
        bool alreadyRunsOnNpc = npc.Brain is NpcDirectorBrain directorBrain
            && string.Equals(directorBrain.DefinitionId, behavior.DirectorId, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(behavior.DirectorId) && !alreadyRunsOnNpc)
            NpcDirectorRegistry.TryGetById(behavior.DirectorId, out inherited);
        List<NpcDirectorEventDefinition> events = new();
        if (inherited != null) events.AddRange(inherited.Events);
        events.AddRange(behavior.Events);
        if (events.Count == 0) return null;
        NpcDirectorDefinition definition = new()
        {
            Id = key,
            Version = quest.BoundVersion,
            Name = npc.Name,
            Model = npc.Model,
            Level = npc.Level,
            InitialState = inherited?.InitialState ?? new Dictionary<string, string>(),
            Events = events
        };
        NpcDirectorRuntime runtime = new(definition, npc, brain);
        bindings.NpcRuntimes[key] = new(quest.BoundVersion, step.Id, runtime);
        return runtime;
    }

    private static QuestDirectorStep FindStep(QuestDirectorDefinition definition, string stepId)
    {
        for (int i = 0; i < definition.Steps.Count; i++)
            if (string.Equals(definition.Steps[i].Id, stepId, StringComparison.OrdinalIgnoreCase)) return definition.Steps[i];
        return null;
    }
}
