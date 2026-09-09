using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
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
        public readonly DirectorExecutionGate Gate;
        public int Epoch;
        public readonly DirectorEventInbox<(QuestDirectorObjectiveSignal Signal, int Epoch)> Events;
        public readonly HashSet<QuestDirectorRuntimeState> DirtyRuntimes = new();
        public PlayerBindings(GamePlayer player)
        {
            Gate = DirectorExecutionGate.For(player);
            Events = new(entry =>
            {
                if (entry.Epoch == Epoch && !Suspended) Progress(player, entry.Signal, null, deferIntermediatePersistence: true);
            }, () => QuestDirectorEventService.Instance.Post(static bindings => bindings.DrainEvents(), this),
                () => FlushDirty(player));
        }
        private void DrainEvents()
        {
            // Own dequeue as well as application so a synchronous packet flush
            // cannot overtake a signal already removed by the phase job.
            using var ownership = Gate.Enter();
            Events.Drain();
        }

        internal void FlushDirty(GamePlayer player)
        {
            while (DirtyRuntimes.Count > 0)
            {
                using HashSet<QuestDirectorRuntimeState>.Enumerator enumerator = DirtyRuntimes.GetEnumerator();
                if (!enumerator.MoveNext()) break;
                QuestDirectorRuntimeState runtime = enumerator.Current;
                QuestDirectorPersistenceService.Save(player, runtime);
                QuestDirectorJournalService.Refresh(player, runtime);
                DirtyRuntimes.Remove(runtime);
            }
        }
        public readonly List<QuestDirectorRuntimeState> Runtimes = new();
        public readonly Dictionary<string, QuestDirectorRuntimeState> ById = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<(QuestDirectorRuntimeState Quest, GameNPC Npc, int Behavior), ScopedRuntime> NpcRuntimes = new();
        public readonly Dictionary<QuestDirectorRuntimeState, (QuestDirectorDefinition Definition, QuestDirectorStep Step)> NpcScopes = new();
        public readonly Dictionary<ECSGameTimer, QuestDirectorRuntimeState> OwnedTimers = new();
        public volatile IReadOnlyList<QuestDirectorRuntimeState> Snapshot = Array.Empty<QuestDirectorRuntimeState>();
        public bool Suspended;
        public readonly Dictionary<string, ScopedTimer> Timers = new(StringComparer.OrdinalIgnoreCase);
        public bool EventHandlersAttached;
    }

    private sealed record ScopedRuntime(QuestDirectorDefinition Definition, QuestDirectorStep Step, NpcDirectorRuntime Runtime)
    {
        public ECSGameTimer Timer;
    }
    private sealed record ScopedTimer(string StepId, ECSGameTimer Timer);
    private static readonly ConditionalWeakTable<GamePlayer, PlayerBindings> Bindings = new();

    public static void Attach(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null) throw new ArgumentNullException(nameof(player));
        if (runtime == null) throw new ArgumentNullException(nameof(runtime));
        PlayerBindings bindings = Bindings.GetValue(player, static owner => new PlayerBindings(owner));
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) return;
            if (!bindings.Runtimes.Contains(runtime))
            {
                bindings.Runtimes.Add(runtime);
                bindings.ById[runtime.QuestId] = runtime;
                bindings.Snapshot = Array.AsReadOnly(bindings.Runtimes.ToArray());
            }
            if (!bindings.EventHandlersAttached)
            {
                GameEventMgr.AddHandler(player, GameLivingEvent.EnemyKilled, OnPlayerEvent);
                GameEventMgr.AddHandler(player, GamePlayerEvent.UseSlot, OnPlayerEvent);
                bindings.EventHandlersAttached = true;
            }
            ScheduleStepTimer(player, bindings, runtime);
            QuestDirectorJournalService.Attach(player, runtime);
        }
    }

    public static void Detach(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
        using (bindings.Gate.Enter())
        {
            if (runtime.HasScheduledActions)
            {
                QuestDirectorJournalService.Detach(player, runtime.QuestId);
                PruneNpcRuntimes(bindings, runtime, true);
                return;
            }
            bindings.Runtimes.Remove(runtime);
            bindings.ById.Remove(runtime.QuestId);
            bindings.Snapshot = Array.AsReadOnly(bindings.Runtimes.ToArray());
            QuestDirectorJournalService.Detach(player, runtime.QuestId);
            PruneNpcRuntimes(bindings, runtime, true);
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer timer)) StopTimer(bindings, timer.Timer);
            List<ECSGameTimer> owned = new();
            foreach (KeyValuePair<ECSGameTimer, QuestDirectorRuntimeState> entry in bindings.OwnedTimers)
                if (ReferenceEquals(entry.Value, runtime)) owned.Add(entry.Key);
            for (int i = 0; i < owned.Count; i++) StopTimer(bindings, owned[i]);
            if (bindings.Runtimes.Count == 0 && bindings.EventHandlersAttached)
            {
                GameEventMgr.RemoveHandler(player, GameLivingEvent.EnemyKilled, OnPlayerEvent);
                GameEventMgr.RemoveHandler(player, GamePlayerEvent.UseSlot, OnPlayerEvent);
                bindings.EventHandlersAttached = false;
            }
        }
    }

    public static bool TryGetRuntime(GamePlayer player, string questId, out QuestDirectorRuntimeState runtime)
    {
        runtime = null;
        if (player == null || string.IsNullOrWhiteSpace(questId) || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        using (bindings.Gate.Enter()) return bindings.ById.TryGetValue(questId, out runtime);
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
        return bindings.Snapshot;
    }

    public static bool HandleInteract(GamePlayer player, GameNPC npc)
    {
        if (player == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        bool offered = QuestDirectorOfferService.TryOffer(player, npc);
        ProgressNpcObjective(player, npc, new("interact-npc", npc?.InternalID));
        return Dispatch(player, npc, null, false) || offered;
    }

    public static bool HandleWhisper(GamePlayer player, GameNPC npc, string phrase)
    {
        if (player == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        ProgressNpcObjective(player, npc, new("whisper-npc", npc?.InternalID, Phrase: phrase));
        return Dispatch(player, npc, phrase, true);
    }

    public static bool HandleReceiveItem(GamePlayer player, GameNPC npc, string itemId)
    {
        if (player == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        bool objectiveHandled = ProgressNpcObjective(player, npc, new("deliver-item", npc?.InternalID, ItemId: itemId));
        return Dispatch(player, npc, itemId, false, true) || objectiveHandled;
    }

    public static bool Progress(GamePlayer player, QuestDirectorObjectiveSignal signal) => Progress(player, signal, null);

    internal static bool ProgressRuntime(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorObjectiveSignal signal) =>
        Progress(player, signal, runtime);

    private static bool Progress(GamePlayer player, QuestDirectorObjectiveSignal signal, QuestDirectorRuntimeState onlyRuntime,
        bool deferIntermediatePersistence = false)
    {
        if (player == null || signal == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        bool matched = false;
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) return false;
            IReadOnlyList<QuestDirectorRuntimeState> snapshot = bindings.Snapshot;
            for (int i = snapshot.Count - 1; i >= 0; i--)
            {
                QuestDirectorRuntimeState runtime = snapshot[i];
                if (!bindings.ById.TryGetValue(runtime.QuestId, out QuestDirectorRuntimeState attached) || !ReferenceEquals(attached, runtime)) continue;
                if (onlyRuntime != null && !ReferenceEquals(onlyRuntime, runtime)) continue;
                QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(signal);
                matched |= result.Matched;
                if (!result.Changed) continue;
                if (deferIntermediatePersistence && !result.ObjectiveCompleted)
                {
                    bindings.DirtyRuntimes.Add(runtime);
                    continue;
                }
                bindings.DirtyRuntimes.Remove(runtime);
                QuestDirectorPersistenceService.Save(player, runtime);
                QuestDirectorJournalService.Refresh(player, runtime);
                if (result.StepCompleted) PruneNpcRuntimes(bindings, runtime, false);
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
        if (player == null) { message = "The player is unavailable."; return false; }
        PlayerBindings bindings = Bindings.GetValue(player, static owner => new PlayerBindings(owner));
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) { message = "Quest actions are suspended while disconnected."; return false; }
            bindings.Events.Flush();
            return ChooseRewardCore(player, questId, itemId, out message);
        }
    }

    private static bool ChooseRewardCore(GamePlayer player, string questId, string itemId, out string message)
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
        if (player == null) { message = "The player is unavailable."; return false; }
        PlayerBindings bindings = Bindings.GetValue(player, static owner => new PlayerBindings(owner));
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) { message = "Quest actions are suspended while disconnected."; return false; }
            bindings.Events.Flush();
            return AbandonCore(player, questId, out message);
        }
    }

    private static bool AbandonCore(GamePlayer player, string questId, out string message)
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
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer terminalTimer)) StopTimer(bindings, terminalTimer.Timer);
            return;
        }
        QuestDirectorObjective timerObjective = null;
        for (int i = 0; i < step.Objectives.Count; i++)
            if (step.Objectives[i].Type.Equals("timer", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(step.Objectives[i].Target)) { timerObjective = step.Objectives[i]; break; }
        if (timerObjective == null)
        {
            if (bindings.Timers.Remove(runtime.QuestId, out ScopedTimer staleTimer)) StopTimer(bindings, staleTimer.Timer);
            return;
        }
        if (bindings.Timers.TryGetValue(runtime.QuestId, out ScopedTimer existing) &&
            string.Equals(existing.StepId, step.Id, StringComparison.OrdinalIgnoreCase) && existing.Timer.IsAlive) return;
        if (existing != null) StopTimer(bindings, existing.Timer);
        int duration = Math.Max(1, timerObjective.DurationMs);
        ECSGameTimer timer = ScheduleCallback(player, runtime, _ =>
        {
            if (string.Equals(runtime.CurrentStepId, step.Id, StringComparison.OrdinalIgnoreCase))
                ProgressRuntime(player, runtime, new("timer", Amount: duration));
            return 0;
        }, duration);
        bindings.Timers[runtime.QuestId] = new(step.Id, timer);
    }

    internal static void OnAreaEvent(DOLEvent gameEvent, object sender, EventArgs args)
    {
        // Area notifications use the area as sender, not the entering player.
        if (args is AreaEventArgs entered && entered.GameObject is GamePlayer player && Bindings.TryGetValue(player, out _))
            OnPlayerEvent(gameEvent, player, args);
    }

    private static void OnPlayerEvent(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (sender is not GamePlayer player) return;
        if (gameEvent == GameLivingEvent.EnemyKilled && args is EnemyKilledEventArgs killed && killed.Target != null)
        {
            string target = killed.Target is GameNPC npc && !string.IsNullOrWhiteSpace(npc.InternalID)
                ? npc.InternalID
                : killed.Target.Name;
            EnqueueProgress(player, new("kill", target));
        }
        else if (gameEvent == GamePlayerEvent.UseSlot && args is UseSlotEventArgs used)
        {
            DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)used.Slot);
            if (item != null) EnqueueProgress(player, new("use-item", ItemId: item.Id_nb));
        }
        else if (gameEvent == AreaEvent.PlayerEnter && args is AreaEventArgs entered)
        {
            string areaId = entered.Area is AbstractArea area && !string.IsNullOrWhiteSpace(area.DatabaseObjectId)
                ? area.DatabaseObjectId
                : entered.Area?.ID.ToString();
            if (!string.IsNullOrWhiteSpace(areaId)) EnqueueProgress(player, new("enter-area", AreaId: areaId));
        }
    }

    internal static void FlushEvents(GamePlayer player)
    {
        using var ownership = DirectorExecutionGate.For(player).Enter();
        if (Bindings.TryGetValue(player, out PlayerBindings bindings))
        {
            bindings.Events.Flush();
            bindings.FlushDirty(player);
        }
    }

    // World events can arrive while an NPC or combat component owns another gate.
    // Capture identifiers now; never retain mutable event args or acquire a player here.
    internal static void EnqueueProgress(GamePlayer player, QuestDirectorObjectiveSignal signal)
    {
        if (Bindings.TryGetValue(player, out PlayerBindings bindings))
            bindings.Events.Enqueue((signal, Volatile.Read(ref bindings.Epoch)));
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
        using (bindings.Gate.Enter())
        {
            for (int i = 0; i < bindings.Runtimes.Count; i++)
            {
                QuestDirectorRuntimeState quest = bindings.Runtimes[i];
                using (quest.Gate.Enter())
                {
                    if (bindings.Suspended || quest.Status != QuestDirectorRuntimeStatus.Active) continue;
                    PruneNpcRuntimes(bindings, quest, false);
                    QuestDirectorStep step = quest.CurrentStep;
                    if (step == null) continue;
                    QuestDirectorCompiledDefinition.Step compiled = QuestDirectorCompiledDefinition.For(quest.BoundDefinition).Steps[quest.CurrentStepIndex];
                    int[] npcCandidates = npc.InternalID != null && compiled.BehaviorsByNpc.TryGetValue(npc.InternalID, out int[] byNpc) ? byNpc : Array.Empty<int>();
                    int[] directorCandidates = npc.Brain is NpcDirectorBrain director && compiled.BehaviorsByDirector.TryGetValue(director.DefinitionId, out int[] byDirector) ? byDirector : Array.Empty<int>();
                    int npcIndex = 0, directorIndex = 0;
                    while (npcIndex < npcCandidates.Length || directorIndex < directorCandidates.Length)
                    {
                        // Merge the two ordered indexes without allocating or dispatching a dual match twice.
                        int j = Math.Min(npcIndex < npcCandidates.Length ? npcCandidates[npcIndex] : int.MaxValue,
                            directorIndex < directorCandidates.Length ? directorCandidates[directorIndex] : int.MaxValue);
                        if (npcIndex < npcCandidates.Length && npcCandidates[npcIndex] == j) npcIndex++;
                        if (directorIndex < directorCandidates.Length && directorCandidates[directorIndex] == j) directorIndex++;
                        QuestDirectorNpcBehavior behavior = step.NpcBehaviors[j];
                        NpcDirectorRuntime runtime = GetRuntime(bindings, quest, step, behavior, npc, j);
                        if (runtime == null) continue;
                        if (receiveItem) handled |= runtime.OnReceiveItem(player, phrase);
                        else { if (whisper) runtime.OnWhisper(player, phrase); else runtime.OnInteract(player); handled = true; }
                        ArmNpcActions(player, bindings, quest, npc, j);
                    }
                }
            }
        }
        return handled;
    }

    private static NpcDirectorRuntime GetRuntime(PlayerBindings bindings, QuestDirectorRuntimeState quest, QuestDirectorStep step, QuestDirectorNpcBehavior behavior, GameNPC npc, int behaviorIndex)
    {
        if (npc.Brain is not StandardMobBrain brain) return null;
        var key = (quest, npc, behaviorIndex);
        if (bindings.NpcRuntimes.TryGetValue(key, out ScopedRuntime cached)) return cached.Runtime;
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
            Id = $"{quest.QuestId}:{step.Id}:{behaviorIndex}",
            Version = quest.BoundVersion,
            Name = npc.Name,
            Model = npc.Model,
            Level = npc.Level,
            InitialState = inherited?.InitialState ?? new Dictionary<string, string>(),
            Events = events
        };
        NpcDirectorRuntime runtime = new(definition, npc, brain);
        bindings.NpcRuntimes[key] = new(quest.BoundDefinition, step, runtime);
        return runtime;
    }

    private static QuestDirectorStep FindStep(QuestDirectorDefinition definition, string stepId)
    {
        return QuestDirectorCompiledDefinition.For(definition).StepIndexes.TryGetValue(stepId, out int index)
            ? definition.Steps[index] : null;
    }

    private static void PruneNpcRuntimes(PlayerBindings bindings, QuestDirectorRuntimeState quest, bool all)
    {
        if (!all && bindings.NpcScopes.TryGetValue(quest, out var scope) &&
            ReferenceEquals(scope.Definition, quest.BoundDefinition) && ReferenceEquals(scope.Step, quest.CurrentStep) &&
            quest.Status == QuestDirectorRuntimeStatus.Active) return;
        if (all || quest.Status != QuestDirectorRuntimeStatus.Active) bindings.NpcScopes.Remove(quest);
        else bindings.NpcScopes[quest] = (quest.BoundDefinition, quest.CurrentStep);
        List<(QuestDirectorRuntimeState Quest, GameNPC Npc, int Behavior)> stale = null;
        foreach (var entry in bindings.NpcRuntimes)
        {
            if (!ReferenceEquals(entry.Key.Quest, quest)) continue;
            if (!all && ReferenceEquals(entry.Value.Definition, quest.BoundDefinition) &&
                ReferenceEquals(entry.Value.Step, quest.CurrentStep) && quest.Status == QuestDirectorRuntimeStatus.Active) continue;
            (stale ??= new()).Add(entry.Key);
            if (entry.Value.Timer != null) StopTimer(bindings, entry.Value.Timer);
            entry.Value.Runtime.Dispose();
        }
        if (stale != null)
            for (int i = 0; i < stale.Count; i++) bindings.NpcRuntimes.Remove(stale[i]);
    }

    private static void ArmNpcActions(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState quest, GameNPC npc, int index)
    {
        if (!bindings.NpcRuntimes.TryGetValue((quest, npc, index), out ScopedRuntime scoped)) return;
        if (scoped.Runtime.NextScheduledTick != long.MaxValue && scoped.Timer?.IsAlive == true &&
            scoped.Timer.NextTick <= scoped.Runtime.NextScheduledTick) return;
        if (scoped.Timer != null) StopTimer(bindings, scoped.Timer);
        scoped.Timer = null;
        if (scoped.Runtime.NextScheduledTick == long.MaxValue) return;
        int delay = (int)Math.Clamp(scoped.Runtime.NextScheduledTick - GameLoop.GameLoopTime, 1, int.MaxValue);
        scoped.Timer = ScheduleCallback(player, quest, _ =>
        {
            if (!ReferenceEquals(quest.BoundDefinition, scoped.Definition) || !ReferenceEquals(quest.CurrentStep, scoped.Step) ||
                quest.Status != QuestDirectorRuntimeStatus.Active) { PruneNpcRuntimes(bindings, quest, false); return 0; }
            scoped.Runtime.ExecuteScheduled(GameLoop.GameLoopTime);
            long next = scoped.Runtime.NextScheduledTick;
            if (next == long.MaxValue) { scoped.Timer = null; return 0; }
            return (int)Math.Clamp(next - GameLoop.GameLoopTime, 1, int.MaxValue);
        }, delay);
    }

    // All callbacks share the player's progression gate. Stop/remove and callback execution
    // cannot overlap, including logout followed by restoration on the same player object.
    internal static ECSGameTimer ScheduleCallback(GamePlayer player, QuestDirectorRuntimeState runtime, ECSGameTimer.ECSTimerCallback callback, int delay)
    {
        PlayerBindings bindings = Bindings.GetValue(player, static owner => new PlayerBindings(owner));
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) return null;
            ECSGameTimer timer = new(player);
            timer.Callback = current =>
            {
                if (!bindings.Gate.TryEnter(out DirectorExecutionGate.Scope ownership))
                    return (int)Math.Clamp(GameLoop.GameLoopTime - current.NextTick + 1, 1, int.MaxValue);
                using (ownership)
                {
                    if (bindings.Suspended || !bindings.OwnedTimers.ContainsKey(current)) return 0;
                    int next = 0;
                    try
                    {
                        next = callback(current);
                        // ECS timers add the returned interval to their previous deadline.
                        return next <= 0 ? 0 : (int)Math.Clamp(GameLoop.GameLoopTime - current.NextTick + next, 1, int.MaxValue);
                    }
                    finally { if (next <= 0) bindings.OwnedTimers.Remove(current); }
                }
            };
            bindings.OwnedTimers.Add(timer, runtime);
            timer.Start(Math.Max(1, delay));
            return timer;
        }
    }

    private static void StopTimer(PlayerBindings bindings, ECSGameTimer timer)
    {
        bindings.OwnedTimers.Remove(timer);
        timer.Stop();
    }

    internal static void Suspend(GamePlayer player)
    {
        if (!Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
        using (bindings.Gate.Enter())
        {
            bindings.Suspended = true;
            Interlocked.Increment(ref bindings.Epoch);
            bindings.DirtyRuntimes.Clear();
            foreach (ECSGameTimer timer in bindings.OwnedTimers.Keys) timer.Stop();
            bindings.OwnedTimers.Clear();
            bindings.Timers.Clear();
            foreach (ScopedRuntime scoped in bindings.NpcRuntimes.Values) scoped.Runtime.Dispose();
            bindings.NpcRuntimes.Clear();
            bindings.NpcScopes.Clear();
            if (bindings.EventHandlersAttached)
            {
                GameEventMgr.RemoveHandler(player, GameLivingEvent.EnemyKilled, OnPlayerEvent);
                GameEventMgr.RemoveHandler(player, GamePlayerEvent.UseSlot, OnPlayerEvent);
                bindings.EventHandlersAttached = false;
            }
        }
    }

    internal static void Resume(GamePlayer player)
    {
        if (!Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
        using (bindings.Gate.Enter())
        {
            if (!bindings.Suspended) return;
            Interlocked.Increment(ref bindings.Epoch);
            bindings.Suspended = false;
            // Reuse restored in-memory progress on reconnect; durable timers were stopped.
            IReadOnlyList<QuestDirectorRuntimeState> snapshot = bindings.Snapshot;
            for (int i = 0; i < snapshot.Count; i++)
            {
                QuestDirectorRuntimeState runtime = snapshot[i];
                Attach(player, runtime);
                QuestDirectorActionExecutor.ResumeScheduledActions(player, runtime);
                ResumeTerminalState(player, runtime);
            }
        }
    }
}
