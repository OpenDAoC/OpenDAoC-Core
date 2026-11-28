using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Scripts;
using DOL.Logging;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Dispatches NPC Director events embedded in the active step of a player's Quest Director runtime.
/// The world NPC is shared, but selection and event execution are scoped to the interacting player.
/// </summary>
public static class QuestDirectorNpcBehaviorService
{
    private static readonly Logger Log = LoggerManager.Create(typeof(QuestDirectorNpcBehaviorService));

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
                // Intermediate objective counts (kills, item uses) are written with the player save;
                // completions save immediately and leaving flushes the rest.
                afterBatch: null);
        }
        private void DrainEvents()
        {
            // Own dequeue as well as application so a synchronous packet flush
            // cannot overtake a signal already removed by the phase job.
            using var ownership = Gate.Enter();
            Events.Drain();
        }

        // Deferred progress refreshed the journal when it changed; player-save
        // flushes only need to persist it.
        internal void FlushDirty(GamePlayer player, bool refreshJournal = true)
        {
            while (DirtyRuntimes.Count > 0)
            {
                using HashSet<QuestDirectorRuntimeState>.Enumerator enumerator = DirtyRuntimes.GetEnumerator();
                if (!enumerator.MoveNext()) break;
                QuestDirectorRuntimeState runtime = enumerator.Current;
                QuestDirectorPersistenceService.Save(player, runtime);
                if (refreshJournal) QuestDirectorJournalService.Refresh(player, runtime);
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
        public ECSGameTimer EncounterTimer;
        public DOLEventHandler DeathHandler;
    }
    private sealed record ScopedTimer(string StepId, ECSGameTimer Timer);
    private static readonly ConditionalWeakTable<GamePlayer, PlayerBindings> Bindings = new();

    static QuestDirectorNpcBehaviorService()
    {
        // Area events are owned by IArea instances, not by the entering player. A single
        // global listener routes the event to the player's scoped Quest Director bindings.
        GameEventMgr.AddHandler(AreaEvent.PlayerEnter, OnAreaPlayerEnter);
    }

    public static void Attach(GamePlayer player, QuestDirectorRuntimeState runtime, bool announceAssignment = false)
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
            EnsureEncounterHandlers(player, bindings, runtime);
            QuestDirectorJournalService.Attach(player, runtime, announceAssignment);
        }
    }

    internal static int DespawnSummons(GamePlayer player, QuestDirectorRuntimeState quest, string controllerId)
    {
        if (player == null || quest == null || string.IsNullOrWhiteSpace(controllerId) || !Bindings.TryGetValue(player, out PlayerBindings bindings))
            return 0;

        using var ownership = DirectorExecutionGate.For(player).Enter();
        int cleared = 0;
        foreach (KeyValuePair<(QuestDirectorRuntimeState Quest, GameNPC Npc, int Behavior), ScopedRuntime> entry in bindings.NpcRuntimes)
        {
            if (!ReferenceEquals(entry.Key.Quest, quest)) continue;
            GameNPC controller = entry.Key.Npc;
            bool matches = string.Equals(controller.InternalID, controllerId, StringComparison.OrdinalIgnoreCase) ||
                controller.Brain is NpcDirectorBrain director && string.Equals(director.DefinitionId, controllerId, StringComparison.OrdinalIgnoreCase);
            if (!matches) continue;
            entry.Value.Runtime.DespawnOwnedSummons();
            cleared++;
        }
        return cleared;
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

    /// <summary>
    /// Quest items may only be consumed by an authored use-item objective on the player's
    /// current step. This keeps generic item-use code from deleting a protected handoff item.
    /// </summary>
    public static bool CanUseProtectedItem(GamePlayer player, DbInventoryItem item)
    {
        if (player == null || item == null || !Bindings.TryGetValue(player, out PlayerBindings bindings))
            return false;

        IReadOnlyList<QuestDirectorRuntimeState> runtimes = bindings.Snapshot;
        for (int runtimeIndex = 0; runtimeIndex < runtimes.Count; runtimeIndex++)
        {
            QuestDirectorRuntimeState runtime = runtimes[runtimeIndex];
            if (runtime.Status is not QuestDirectorRuntimeStatus.Active and not QuestDirectorRuntimeStatus.AwaitingRewardChoice and not QuestDirectorRuntimeStatus.RewardsPending)
                continue;

            IReadOnlyList<QuestDirectorObjective> objectives = runtime.CurrentStep?.Objectives;
            if (objectives == null)
                continue;

            for (int objectiveIndex = 0; objectiveIndex < objectives.Count; objectiveIndex++)
            {
                QuestDirectorObjective objective = objectives[objectiveIndex];
                if (objective.Type.Equals("use-item", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(objective.ItemId, item.Id_nb, StringComparison.OrdinalIgnoreCase))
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
        return bindings.Snapshot;
    }

    public static bool HandleInteract(GamePlayer player, GameNPC npc)
    {
        if (player == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        if (TryOpenAwaitingRewardWindow(player, npc)) return true;
        return RunInteractionPipeline(
            () => QuestDirectorOfferService.TryOffer(player, npc) || QuestDirectorOfferService.TryGiverReply(player, npc),
            () => TryAnnounceNextQuestReminder(player, npc),
            () => Dispatch(player, npc, null, false),
            () => ProgressNpcObjective(player, npc, new("interact-npc", npc?.InternalID, TargetName: npc?.Name)),
            () => TryPromptCurrentWhisper(player, npc));
    }

    private static bool TryOpenAwaitingRewardWindow(GamePlayer player, GameNPC npc)
    {
        if (npc == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        IReadOnlyList<QuestDirectorRuntimeState> runtimes = bindings.Snapshot;
        for (int runtimeIndex = runtimes.Count - 1; runtimeIndex >= 0; runtimeIndex--)
        {
            QuestDirectorRuntimeState runtime = runtimes[runtimeIndex];
            if (runtime.Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice) continue;
            QuestDirectorStep step = runtime.CurrentStep;
            if (step == null) continue;
            // The window opens once when the last step finishes. If the player closes it, the NPC of
            // the last step (talk, hand-in or whisper) or the quest giver opens it again. Without this,
            // quests ending on a whisper, a kill or an item use could only be finished by relogging.
            bool matches = IsNpc(npc, runtime.BoundDefinition.StartNpcId);
            for (int objectiveIndex = 0; !matches && objectiveIndex < step.Objectives.Count; objectiveIndex++)
            {
                QuestDirectorObjective objective = step.Objectives[objectiveIndex];
                if (objective.Type is not ("interact-npc" or "deliver-item" or "whisper-npc")) continue;
                matches = IsNpc(npc, objective.Target);
            }
            if (matches && QuestDirectorJournalService.OpenRewardWindow(player, runtime, npc)) return true;
        }
        return false;
    }

    private static bool IsNpc(GameNPC npc, string id) =>
        !string.IsNullOrWhiteSpace(id) &&
        (string.Equals(id, npc.InternalID, StringComparison.OrdinalIgnoreCase) ||
         npc.Brain is NpcDirectorBrain director && string.Equals(id, director.DefinitionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when <paramref name="runtime"/> is the player's only quest waiting for its reward window.</summary>
    internal static bool IsOnlyAwaitingRewardChoice(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        IReadOnlyList<QuestDirectorRuntimeState> runtimes = bindings.Snapshot;
        bool found = false;
        for (int i = 0; i < runtimes.Count; i++)
        {
            if (runtimes[i].Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice) continue;
            if (!ReferenceEquals(runtimes[i], runtime)) return false;
            found = true;
        }
        return found;
    }

    public static bool HandleInteract(GamePlayer player, GameStaticItem item)
    {
        if (player == null || item == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        return Progress(player, new("interact-object", item.InternalID, TargetName: item.Name), null);
    }

    /// <summary>Progress a sit-by-object objective when the player sits within interaction range of its target.</summary>
    public static bool HandleSit(GamePlayer player)
    {
        if (player == null || !player.IsSitting || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;

        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        bool matched = false;
        IReadOnlyList<QuestDirectorRuntimeState> runtimes = bindings.Snapshot;
        for (int runtimeIndex = runtimes.Count - 1; runtimeIndex >= 0; runtimeIndex--)
        {
            QuestDirectorRuntimeState runtime = runtimes[runtimeIndex];
            if (runtime.Status != QuestDirectorRuntimeStatus.Active) continue;

            QuestDirectorStep step = runtime.CurrentStep;
            if (step == null) continue;
            for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
            {
                QuestDirectorObjective objective = step.Objectives[objectiveIndex];
                if (!objective.Type.Equals("sit-object", StringComparison.OrdinalIgnoreCase) ||
                    !DirectorObjectRegistry.TryGetSpawned(objective.Target, out DirectorStaticObject target) ||
                    target.ObjectState != GameObject.eObjectState.Active ||
                    target.CurrentRegionID != player.CurrentRegionID ||
                    !player.IsWithinRadius(target, WorldMgr.INTERACT_DISTANCE))
                    continue;

                string equippedItemId = EquippedItemId(player, objective.ItemId);
                if (!string.IsNullOrWhiteSpace(objective.ItemId) && string.IsNullOrWhiteSpace(equippedItemId))
                    continue;

                matched |= Progress(player, new("sit-object", target.InternalID, ItemId: equippedItemId, TargetName: target.Name), runtime);
                break;
            }
        }

        return matched;
    }

    private static string EquippedItemId(GamePlayer player, string requiredItemId)
    {
        if (string.IsNullOrWhiteSpace(requiredItemId)) return string.Empty;
        lock (player.Inventory.Lock)
        {
            for (int slot = (int)eInventorySlot.MinEquipable; slot <= (int)eInventorySlot.MaxEquipable; slot++)
            {
                DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)slot);
                if (item != null && SameItemId(requiredItemId, item.Id_nb)) return item.Id_nb;
            }
        }
        return string.Empty;
    }

    private static bool SameItemId(string requiredItemId, string actualItemId)
    {
        if (string.Equals(requiredItemId, actualItemId, StringComparison.OrdinalIgnoreCase)) return true;
        int uniqueSeparator = actualItemId?.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal) ?? -1;
        return uniqueSeparator > 0 && string.Equals(requiredItemId, actualItemId[..uniqueSeparator], StringComparison.OrdinalIgnoreCase);
    }

    internal static bool RunInteractionPipeline(
        Func<bool> offer,
        Func<bool> reminder,
        Func<bool> dispatch,
        Action progress,
        Func<bool> prompt)
    {
        bool offered = offer();
        bool reminded = !offered && reminder();
        // Current-step dialogue must run before progression replaces the step.
        bool dispatched = dispatch();
        progress();
        // An authored interaction response already supplies the required phrase.
        bool prompted = !dispatched && prompt();
        return dispatched || offered || reminded || prompted;
    }

    internal static bool RunNpcInteractionDispatch(Func<bool> questInteraction, Action ambientInteraction)
    {
        bool handled = questInteraction();
        if (!handled) ambientInteraction();
        return handled;
    }

    public static bool HandleWhisper(GamePlayer player, GameNPC npc, string phrase)
    {
        if (player == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        // The response belongs to the current step. Dispatch it before the
        // objective advances, otherwise the new step replaces its behavior.
        bool dispatched = Dispatch(player, npc, phrase, true);
        ProgressNpcObjective(player, npc, new("whisper-npc", npc?.InternalID, Phrase: phrase, TargetName: npc?.Name));
        return dispatched;
    }

    public static bool HandleReceiveItem(GamePlayer player, GameNPC npc, DbInventoryItem item)
    {
        if (player == null || item == null) return false;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        FlushEvents(player);
        int originalCount = item.Count;
        bool dispatched = Dispatch(player, npc, item.Id_nb, false, true);
        bool objectiveHandled = ProgressNpcObjective(player, npc, new("deliver-item", npc?.InternalID, ItemId: item.Id_nb), item);
        if (objectiveHandled) ConsumeDeliveredItem(player.Inventory, item, originalCount);
        if (objectiveHandled)
            Log.Info($"Quest Director receive-item player={player.Name} npc={npc.InternalID} item={item.Id_nb} dispatched={dispatched}.");
        return dispatched || objectiveHandled;
    }

    internal static bool ConsumeDeliveredItem(IGameInventory inventory, DbInventoryItem item, int originalCount)
    {
        if (inventory == null || item == null) return false;
        // Older definitions may explicitly remove the delivered item in their
        // on-complete actions. Do not remove a second unit from the same stack.
        if (item.Count < originalCount) return true;
        DbInventoryItem current = inventory.GetItem((eInventorySlot)item.SlotPosition);
        if (!ReferenceEquals(current, item)) return true;
        return item.Count > 1
            ? inventory.RemoveCountFromStack(item, 1)
            : inventory.RemoveItem(item);
    }

    /// <summary>NPC quest indicator: does any active Director quest's current step still need this NPC?</summary>
    public static bool HasPendingNpcObjective(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        HashSet<string> npcIds = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(npc.InternalID)) npcIds.Add(npc.InternalID);
        if (!string.IsNullOrWhiteSpace(npc.Name)) npcIds.Add(npc.Name);
        if (npc.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            npcIds.Add(director.DefinitionId);
        IReadOnlyList<QuestDirectorRuntimeState> runtimes = bindings.Snapshot;
        for (int i = 0; i < runtimes.Count; i++)
            if (runtimes[i].HasPendingNpcObjective(npcIds)) return true;
        return false;
    }

    internal static bool TryPromptCurrentWhisper(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        HashSet<string> npcIds = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(npc.InternalID)) npcIds.Add(npc.InternalID);
        if (!string.IsNullOrWhiteSpace(npc.Name)) npcIds.Add(npc.Name);
        if (npc.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            npcIds.Add(director.DefinitionId);

        lock (bindings)
        {
            for (int i = bindings.Runtimes.Count - 1; i >= 0; i--)
            {
                IReadOnlyList<string> prompts = FormatCurrentWhisperPrompts(bindings.Runtimes[i], npcIds);
                if (prompts.Count == 0) continue;
                for (int promptIndex = 0; promptIndex < prompts.Count; promptIndex++)
                    npc.SayTo(player, prompts[promptIndex]);
                return true;
            }
        }
        return false;
    }

    internal static string FormatCurrentWhisperPrompt(QuestDirectorRuntimeState runtime, IReadOnlyCollection<string> npcIds)
    {
        IReadOnlyList<string> prompts = FormatCurrentWhisperPrompts(runtime, npcIds);
        return prompts.Count == 0 ? null : string.Join(" ", prompts);
    }

    internal static IReadOnlyList<string> FormatCurrentWhisperPrompts(
        QuestDirectorRuntimeState runtime,
        IReadOnlyCollection<string> npcIds)
    {
        if (runtime?.Status != QuestDirectorRuntimeStatus.Active || runtime.CurrentStep == null || npcIds == null || npcIds.Count == 0)
            return Array.Empty<string>();

        List<string> prompts = new();
        HashSet<string> phrases = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorObjective objective in runtime.CurrentStep.Objectives)
        {
            if (!objective.Type.Equals("whisper-npc", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(objective.Phrase) ||
                !npcIds.Contains(objective.Target, StringComparer.OrdinalIgnoreCase)) continue;
            string phrase = objective.Phrase.Trim().Trim('[', ']');
            if (phrase.Length == 0 || !phrases.Add(phrase)) continue;
            prompts.Add(string.IsNullOrWhiteSpace(objective.Prompt)
                ? $"Ask me about [{phrase}]."
                : objective.Prompt.Trim());
        }

        return prompts;
    }

    public static bool Progress(GamePlayer player, QuestDirectorObjectiveSignal signal) => Progress(player, signal, null);

    public static bool IsTrackingArea(GamePlayer player, string description)
    {
        if (player == null || string.IsNullOrWhiteSpace(description) || !Bindings.TryGetValue(player, out PlayerBindings bindings))
            return false;

        string areaId = $"description:{description}";
        IReadOnlyList<QuestDirectorRuntimeState> snapshot = bindings.Snapshot;
        for (int runtimeIndex = 0; runtimeIndex < snapshot.Count; runtimeIndex++)
        {
            QuestDirectorRuntimeState runtime = snapshot[runtimeIndex];
            if (runtime.Status != QuestDirectorRuntimeStatus.Active)
                continue;

            QuestDirectorStep step = runtime.CurrentStep;
            if (step == null)
                continue;

            for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
            {
                QuestDirectorObjective objective = step.Objectives[objectiveIndex];
                if (objective.Type.Equals("enter-area", StringComparison.OrdinalIgnoreCase) &&
                    objective.AreaId.Equals(areaId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Forces the most recently attached active epic quest through its current step.</summary>
    public static bool TryProgressCurrentEpic(GamePlayer player, out string message)
    {
        message = null;
        if (player == null)
        {
            message = "The player is unavailable.";
            return false;
        }
        if (!Bindings.TryGetValue(player, out PlayerBindings bindings))
        {
            message = "You do not have an active epic quest.";
            return false;
        }

        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended)
            {
                message = "Quest actions are suspended while disconnected.";
                return false;
            }
            bindings.Events.Flush();
            bindings.FlushDirty(player);

            IReadOnlyList<QuestDirectorRuntimeState> snapshot = bindings.Snapshot;
            for (int i = snapshot.Count - 1; i >= 0; i--)
            {
                QuestDirectorRuntimeState runtime = snapshot[i];
                if (runtime.Status != QuestDirectorRuntimeStatus.Active ||
                    !QuestDirectorNavigationService.IsEpicQuest(runtime.BoundDefinition)) continue;

                QuestDirectorProgressResult result = runtime.ForceCompleteCurrentStep(
                    actions => QuestDirectorActionExecutor.CanDeliverProtectedItems(player, actions));
                if (!result.Changed)
                {
                    message = $"{runtime.BoundDefinition.Name} could not advance its current step.";
                    return false;
                }

                QuestDirectorPersistenceService.Save(player, runtime);
                QuestDirectorJournalService.Refresh(player, runtime, result);
                PruneNpcRuntimes(bindings, runtime, false);
                QuestDirectorActionExecutor.Execute(player, runtime, result.Actions, false);
                if (runtime.Status == QuestDirectorRuntimeStatus.Abandoned)
                {
                    runtime.ApplyAbandonCleanup();
                    QuestDirectorActionExecutor.Execute(player, runtime, runtime.BoundDefinition.OnAbandon, false);
                    QuestDirectorPersistenceService.Save(player, runtime);
                }
                ResumeTerminalState(player, runtime, announceNextQuest: false);
                NotifyProgress(player, runtime, result);
                if (runtime.Status == QuestDirectorRuntimeStatus.Completed)
                    AnnounceNextQuest(player, runtime.BoundDefinition);
                ScheduleStepTimer(player, bindings, runtime);
                if (runtime.Status is QuestDirectorRuntimeStatus.Failed or QuestDirectorRuntimeStatus.Abandoned)
                    Detach(player, runtime);

                message = runtime.Status == QuestDirectorRuntimeStatus.Active
                    ? $"Advanced {runtime.BoundDefinition.Name} from '{result.PreviousStepId}' to '{result.CurrentStepId}'."
                    : $"Completed the final step '{result.PreviousStepId}' of {runtime.BoundDefinition.Name}.";
                return true;
            }
        }

        message = "You do not have an active epic quest.";
        return false;
    }

    internal static bool ProgressRuntime(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorObjectiveSignal signal) =>
        Progress(player, signal, runtime);

    private static bool Progress(GamePlayer player, QuestDirectorObjectiveSignal signal, QuestDirectorRuntimeState onlyRuntime,
        bool deferIntermediatePersistence = false, DbInventoryItem deliveredItem = null, GameObject rewardGiver = null)
    {
        if (player == null || signal == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return false;
        bool matched = false;
        bool changed = false;
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) return false;
            IReadOnlyList<QuestDirectorRuntimeState> snapshot = bindings.Snapshot;
            for (int i = snapshot.Count - 1; i >= 0; i--)
            {
                QuestDirectorRuntimeState runtime = snapshot[i];
                if (!bindings.ById.TryGetValue(runtime.QuestId, out QuestDirectorRuntimeState attached) || !ReferenceEquals(attached, runtime)) continue;
                if (onlyRuntime != null && !ReferenceEquals(onlyRuntime, runtime)) continue;
                QuestDirectorProgressResult result = runtime.ApplyObjectiveSignal(
                    signal,
                    actions => QuestDirectorActionExecutor.CanDeliverProtectedItems(player, actions));
                matched |= result.Matched;
                if (!result.Changed) continue;
                changed = true;
                if (deferIntermediatePersistence && !result.ObjectiveCompleted)
                {
                    if (result.Actions.Count > 0)
                        QuestDirectorActionExecutor.Execute(player, runtime, RouteProgressDialogue(signal, result.Actions), false, deliveredItem: deliveredItem);
                    bindings.DirtyRuntimes.Add(runtime);
                    QuestDirectorJournalService.Refresh(player, runtime, result);
                    continue;
                }
                bindings.DirtyRuntimes.Remove(runtime);
                QuestDirectorPersistenceService.Save(player, runtime);
                QuestDirectorJournalService.Refresh(player, runtime, result);
                if (result.StepCompleted) PruneNpcRuntimes(bindings, runtime, false);
                if (result.Actions.Count > 0)
                    QuestDirectorActionExecutor.Execute(player, runtime, RouteProgressDialogue(signal, result.Actions), false, deliveredItem: deliveredItem);
                if (runtime.Status == QuestDirectorRuntimeStatus.Active)
                    EnsureEncounterHandlers(player, bindings, runtime);
                if (result.ObjectiveCompleted)
                {
                    if (runtime.Status == QuestDirectorRuntimeStatus.Abandoned)
                    {
                        runtime.ApplyAbandonCleanup();
                        QuestDirectorActionExecutor.Execute(player, runtime, runtime.BoundDefinition.OnAbandon, false);
                        QuestDirectorPersistenceService.Save(player, runtime);
                    }
                    ResumeTerminalState(player, runtime, announceNextQuest: false, rewardGiver: rewardGiver);
                    NotifyProgress(player, runtime, result);
                    if (runtime.Status == QuestDirectorRuntimeStatus.Completed)
                        AnnounceNextQuest(player, runtime.BoundDefinition);
                    ScheduleStepTimer(player, bindings, runtime);
                    if (runtime.Status is QuestDirectorRuntimeStatus.Failed or QuestDirectorRuntimeStatus.Abandoned)
                        Detach(player, runtime);
                }
            }
        }
        if (changed && !DOL.GS.Mentorship.MentorshipService.IsOwnSignal(signal))
            DOL.GS.Mentorship.MentorshipService.RecordQuestProgress(player);
        return matched;
    }

    internal static IReadOnlyList<QuestDirectorAction> RouteProgressDialogue(
        QuestDirectorObjectiveSignal signal,
        IReadOnlyList<QuestDirectorAction> actions)
    {
        if (signal == null || !signal.Type.Equals("kill", StringComparison.OrdinalIgnoreCase) || actions == null)
            return actions ?? Array.Empty<QuestDirectorAction>();

        bool hasDialogue = false;
        for (int i = 0; i < actions.Count; i++)
        {
            if (!actions[i].Type.Equals("dialogue", StringComparison.OrdinalIgnoreCase)) continue;
            hasDialogue = true;
            break;
        }
        if (!hasDialogue) return actions;

        QuestDirectorAction[] routed = new QuestDirectorAction[actions.Count];
        for (int i = 0; i < actions.Count; i++)
            routed[i] = actions[i].Type.Equals("dialogue", StringComparison.OrdinalIgnoreCase)
                ? actions[i] with { Type = "message" }
                : actions[i];
        return routed;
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
        if (!runtime.TryChooseReward(player, itemId, out QuestDirectorRewardItem selected))
        {
            message = $"'{itemId}' is not an available reward for '{runtime.BoundDefinition.Name}'.";
            return false;
        }
        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorJournalService.Refresh(player, runtime);
        CompletePendingRewards(player, runtime);
        string selectedName = StartDbCache.GetItemTemplate(selected.ItemId)?.Name;
        message = $"You chose {(string.IsNullOrWhiteSpace(selectedName) ? selected.ItemId : selectedName)} and completed {runtime.BoundDefinition.Name}.";
        return true;
    }

    public static bool CompleteRewardWithoutChoice(GamePlayer player, string questId, out string message)
    {
        if (player == null) { message = "The player is unavailable."; return false; }
        PlayerBindings bindings = Bindings.GetValue(player, static owner => new PlayerBindings(owner));
        using (bindings.Gate.Enter())
        {
            if (bindings.Suspended) { message = "Quest actions are suspended while disconnected."; return false; }
            bindings.Events.Flush();
            return CompleteRewardWithoutChoiceCore(player, questId, out message);
        }
    }

    private static bool CompleteRewardWithoutChoiceCore(GamePlayer player, string questId, out string message)
    {
        message = null;
        if (!TryGetRuntime(player, questId, out QuestDirectorRuntimeState runtime))
        {
            message = $"Quest '{questId}' is not active.";
            return false;
        }
        if (!runtime.TryCompleteWithoutRewardChoice(player))
        {
            message = $"'{runtime.BoundDefinition.Name}' requires a reward choice.";
            return false;
        }

        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorJournalService.Refresh(player, runtime);
        CompletePendingRewards(player, runtime);
        message = $"You completed {runtime.BoundDefinition.Name}.";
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
        QuestDirectorJournalService.Abandon(player, runtime);
        Detach(player, runtime);
        message = $"You abandoned {runtime.BoundDefinition.Name}.";
        return true;
    }

    public static void ResumeTerminalState(GamePlayer player, QuestDirectorRuntimeState runtime, bool announceNextQuest = true, GameObject rewardGiver = null)
    {
        if (runtime.Status == QuestDirectorRuntimeStatus.RewardsPending)
        {
            CompletePendingRewards(player, runtime, announceNextQuest);
            return;
        }
        if (runtime.Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice) return;
        if (!QuestDirectorJournalService.OpenRewardWindow(player, runtime, rewardGiver))
            player.Out.SendMessage(
                runtime.GetRewardChoices().Count > 0
                    ? $"Choose one reward for {runtime.BoundDefinition.Name} in the quest window."
                    : $"Finish {runtime.BoundDefinition.Name} in the quest window.",
                eChatType.CT_Important,
                eChatLoc.CL_PopupWindow);
    }

    private static void CompletePendingRewards(GamePlayer player, QuestDirectorRuntimeState runtime, bool announceNextQuest = true)
    {
        if (runtime.Status != QuestDirectorRuntimeStatus.RewardsPending) return;
        QuestDirectorActionExecutor.GrantCompletionRewards(player, runtime, runtime.GetSelectedRewardChoice());
        if (!runtime.CompleteRewardDelivery()) return;
        QuestDirectorPersistenceService.Save(player, runtime);
        QuestDirectorJournalService.Complete(player, runtime);
        if (announceNextQuest)
            AnnounceNextQuest(player, runtime.BoundDefinition);
        Detach(player, runtime);
        Progress(player, new QuestDirectorObjectiveSignal("quest-completed", runtime.QuestId));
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
            if (killed.Target is GameNPC killedNpc)
                DispatchDeath(player, killedNpc);
            string target = GetKillObjectiveTarget(killed.Target);
            EnqueueProgress(player, new("kill", target, TargetName: killed.Target.Name));
        }
        else if (gameEvent == GamePlayerEvent.UseSlot && args is UseSlotEventArgs used)
        {
            DbInventoryItem item = player.Inventory.GetItem((eInventorySlot)used.Slot);
            if (item != null) EnqueueProgress(player, new("use-item", ItemId: item.Id_nb));
        }
    }

    private static void OnAreaPlayerEnter(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (args is AreaEventArgs entered && entered.GameObject is GamePlayer player)
        {
            string databaseAreaId = entered.Area is AbstractArea area && !string.IsNullOrWhiteSpace(area.DatabaseObjectId)
                ? area.DatabaseObjectId
                : string.Empty;
            if (!string.IsNullOrWhiteSpace(databaseAreaId))
                EnqueueProgress(player, new("enter-area", AreaId: databaseAreaId));

            // Exploration-area controllers are world NPCs backed by DbMob rather than DbArea.
            // Their area message is valid, but the old adapter emitted only the transient numeric
            // area ID, so quests authored against the controller's stable Mob_ID never advanced.
            if (entered.Area is GameNPC npc && !string.IsNullOrWhiteSpace(npc.InternalID) &&
                !string.Equals(npc.InternalID, databaseAreaId, StringComparison.OrdinalIgnoreCase))
                EnqueueProgress(player, new("enter-area", AreaId: npc.InternalID));

            if (string.IsNullOrWhiteSpace(databaseAreaId) && entered.Area is not GameNPC { InternalID.Length: > 0 })
            {
                string numericAreaId = entered.Area?.ID.ToString();
                if (!string.IsNullOrWhiteSpace(numericAreaId))
                    EnqueueProgress(player, new("enter-area", AreaId: numericAreaId));
            }
        }
    }

    internal static string GetKillObjectiveTarget(GameLiving target)
    {
        if (target is not GameNPC npc) return target?.Name ?? string.Empty;
        if (npc.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            return director.DefinitionId;
        return !string.IsNullOrWhiteSpace(npc.InternalID) ? npc.InternalID : npc.Name;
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

    /// <summary>
    /// Persists intermediate objective progress deferred until the player is saved. Called by
    /// player saves so periodic world saves and shutdown cover it; never applies queued events.
    /// </summary>
    public static void FlushPendingProgress(GamePlayer player)
    {
        if (player == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
        using (bindings.Gate.Enter())
        {
            try { bindings.FlushDirty(player, refreshJournal: false); }
            catch (Exception ex) { Log.Error($"Could not save pending Quest Director progress for '{player.Name}'.", ex); }
        }
    }

    // World events can arrive while an NPC or combat component owns another gate.
    // Capture identifiers now; never retain mutable event args or acquire a player here.
    internal static void EnqueueProgress(GamePlayer player, QuestDirectorObjectiveSignal signal)
    {
        if (player != null && Bindings.TryGetValue(player, out PlayerBindings bindings))
            bindings.Events.Enqueue((signal, Volatile.Read(ref bindings.Epoch)));
    }

    private static bool ProgressNpcObjective(GamePlayer player, GameNPC npc, QuestDirectorObjectiveSignal signal, DbInventoryItem deliveredItem = null)
    {
        if (Progress(player, signal, null, deliveredItem: deliveredItem, rewardGiver: npc)) return true;
        if (npc?.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            return Progress(player, signal with { Target = director.DefinitionId }, null, deliveredItem: deliveredItem, rewardGiver: npc);
        return false;
    }

    private static void NotifyProgress(GamePlayer player, QuestDirectorRuntimeState runtime, QuestDirectorProgressResult result)
    {
        if (runtime.Status == QuestDirectorRuntimeStatus.Completed)
        {
            string conclusion = GetCompletionDialogue(result);
            if (!string.IsNullOrWhiteSpace(conclusion))
                player.Out.SendMessage(conclusion, eChatType.CT_System, eChatLoc.CL_PopupWindow);
        }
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
            player.Out.SendMessage($"Quest updated: {step?.Title ?? result.CurrentStepId}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        }
    }

    internal static string GetCompletionDialogue(QuestDirectorProgressResult result)
    {
        if (result.Actions == null) return null;
        for (int i = result.Actions.Count - 1; i >= 0; i--)
        {
            QuestDirectorAction action = result.Actions[i];
            if (action.Type.Equals("complete-quest", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(action.Text))
                return action.Text.Trim();
        }
        return null;
    }

    private static void AnnounceNextQuest(GamePlayer player, QuestDirectorDefinition completed)
    {
        QuestDirectorDefinition next = ResolveNextQuest(
            completed,
            candidate => QuestDirectorConditionEvaluator.MatchesAll(player, candidate.Eligibility, candidate.InitialState));
        if (next == null) return;
        string words = BuildNextQuestAnnouncement(player, next);
        foreach (GameNPC npc in player.GetNPCsInRadius(1500))
        {
            bool matches = string.Equals(npc.InternalID, completed.StartNpcId, StringComparison.OrdinalIgnoreCase) ||
                           npc.Brain is NpcDirectorBrain director && string.Equals(director.DefinitionId, completed.StartNpcId, StringComparison.OrdinalIgnoreCase);
            if (!matches) continue;
            npc.SayTo(player, words);
            return;
        }
        player.Out.SendMessage(words, eChatType.CT_System, eChatLoc.CL_PopupWindow);
    }

    private static bool TryAnnounceNextQuestReminder(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null) return false;
        HashSet<string> giverIds = new(StringComparer.OrdinalIgnoreCase) { npc.InternalID };
        if (npc.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            giverIds.Add(director.DefinitionId);

        QuestDirectorDefinition latest = null;
        QuestDirectorDefinition latestNext = null;
        foreach (string giverId in giverIds)
        foreach (QuestDirectorDefinition completed in QuestDirectorRegistry.GetByGiver(giverId))
        {
            if (!QuestDirectorPersistenceService.HasCompleted(player, completed.Id) ||
                ResolveNextQuest(
                    completed,
                    candidate => QuestDirectorConditionEvaluator.MatchesAll(player, candidate.Eligibility, candidate.InitialState)) is not QuestDirectorDefinition next ||
                QuestDirectorPersistenceService.HasCompleted(player, next.Id) ||
                QuestDirectorNpcBehaviorService.TryGetRuntime(player, next.Id, out _)) continue;
            if (latest == null || completed.MinLevel > latest.MinLevel)
            {
                latest = completed;
                latestNext = next;
            }
        }

        if (latestNext == null) return false;
        npc.SayTo(player, BuildNextQuestAnnouncement(player, latestNext));
        return true;
    }

    internal static QuestDirectorDefinition ResolveNextQuest(
        QuestDirectorDefinition completed,
        Func<QuestDirectorDefinition, bool> isEligible)
    {
        if (completed == null || isEligible == null) return null;
        if (!string.IsNullOrWhiteSpace(completed.NextQuestId) &&
            QuestDirectorRegistry.TryGet(completed.NextQuestId, out QuestDirectorDefinition configured) &&
            configured.Visibility == DirectorVisibility.Live &&
            isEligible(configured)) return configured;

        return FindEligibleContinuation(completed, QuestDirectorRegistry.Definitions, isEligible);
    }

    internal static QuestDirectorDefinition FindEligibleContinuation(
        QuestDirectorDefinition completed,
        IEnumerable<QuestDirectorDefinition> candidates,
        Func<QuestDirectorDefinition, bool> isEligible)
    {
        if (completed == null || candidates == null || isEligible == null) return null;
        QuestDirectorDefinition fallback = null;
        foreach (QuestDirectorDefinition candidate in candidates)
        {
            if (candidate.Visibility != DirectorVisibility.Live ||
                !RequiresCompletedQuest(candidate, completed.Id) ||
                !isEligible(candidate)) continue;
            if (fallback == null ||
                candidate.MinLevel < fallback.MinLevel ||
                candidate.MinLevel == fallback.MinLevel && string.Compare(candidate.Id, fallback.Id, StringComparison.OrdinalIgnoreCase) < 0)
                fallback = candidate;
        }
        return fallback;
    }

    private static bool RequiresCompletedQuest(QuestDirectorDefinition candidate, string completedQuestId)
    {
        for (int i = 0; i < candidate.Eligibility.Count; i++)
        {
            QuestDirectorCondition condition = candidate.Eligibility[i];
            if (condition.Negate) continue;
            if (condition.Type.Equals("quest-completed", StringComparison.OrdinalIgnoreCase) &&
                condition.Value.Equals(completedQuestId, StringComparison.OrdinalIgnoreCase)) return true;
            if (!condition.Type.Equals("quest-completed-any", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string value in condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (value.Equals(completedQuestId, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    internal static string BuildNextQuestAnnouncement(QuestDirectorDefinition next)
    {
        return BuildNextQuestAnnouncement(null, next);
    }

    internal static string BuildNextQuestAnnouncement(GamePlayer player, QuestDirectorDefinition next)
    {
        (string giverName, string location) = ResolveQuestGiver(ResolveNextQuestGiverId(player, next));
        return FormatNextQuestAnnouncement(next, giverName, location);
    }

    internal static string ResolveNextQuestGiverId(GamePlayer player, QuestDirectorDefinition next)
    {
        IReadOnlyList<string> giverIds = QuestDirectorOfferService.ResolveGiverIds(player, next);
        return giverIds.Count > 0 ? giverIds[0] : next.StartNpcId;
    }

    internal static string FormatNextQuestAnnouncement(QuestDirectorDefinition next, string giverName, string location)
    {
        string readiness = next.MinLevel > 0 ? $"begins at level {next.MinLevel}" : "is ready";
        return $"Your next chapter, {next.Name}, {readiness}. Speak with {giverName} at {location}.";
    }

    private static (string Name, string Location) ResolveQuestGiver(string giverId)
    {
        GameNPC giver = WorldMgr.GetNPCByInternalID(giverId);
        string name = giver?.Name;
        string zone = giver?.CurrentZone?.Description;
        string area = QuestDirectorNavigationService.MostSpecificAreaDescription(giver?.CurrentAreas);

        if (giver == null && NpcDirectorRegistry.TryGetById(giverId, out NpcDirectorDefinition definition))
        {
            name = definition.Name;
            Region region = WorldMgr.GetRegion(definition.Spawn.RegionId);
            zone = region?.GetZone(definition.Spawn.X, definition.Spawn.Y)?.Description;
            area = QuestDirectorNavigationService.MostSpecificAreaDescription(
                region?.GetAreasOfSpot(definition.Spawn.X, definition.Spawn.Y, definition.Spawn.Z));
        }

        if (string.IsNullOrWhiteSpace(name)) name = "the quest giver";
        string location = !string.IsNullOrWhiteSpace(area) && !string.Equals(area, zone, StringComparison.OrdinalIgnoreCase)
            ? string.IsNullOrWhiteSpace(zone) ? area : $"{area} in {zone}"
            : !string.IsNullOrWhiteSpace(zone) ? zone : "their usual post";
        return (name, location);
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
                    int[] nameCandidates = !string.IsNullOrWhiteSpace(npc.Name) && compiled.BehaviorsByName.TryGetValue(npc.Name, out int[] byName) ? byName : Array.Empty<int>();
                    int[] directorCandidates = npc.Brain is NpcDirectorBrain director && compiled.BehaviorsByDirector.TryGetValue(director.DefinitionId, out int[] byDirector) ? byDirector : Array.Empty<int>();
                    int npcIndex = 0, nameIndex = 0, directorIndex = 0;
                    while (npcIndex < npcCandidates.Length || nameIndex < nameCandidates.Length || directorIndex < directorCandidates.Length)
                    {
                        // Merge the three ordered indexes without allocating or dispatching a dual match twice.
                        int j = Math.Min(
                            Math.Min(npcIndex < npcCandidates.Length ? npcCandidates[npcIndex] : int.MaxValue,
                                nameIndex < nameCandidates.Length ? nameCandidates[nameIndex] : int.MaxValue),
                            directorIndex < directorCandidates.Length ? directorCandidates[directorIndex] : int.MaxValue);
                        if (npcIndex < npcCandidates.Length && npcCandidates[npcIndex] == j) npcIndex++;
                        if (nameIndex < nameCandidates.Length && nameCandidates[nameIndex] == j) nameIndex++;
                        if (directorIndex < directorCandidates.Length && directorCandidates[directorIndex] == j) directorIndex++;
                        QuestDirectorNpcBehavior behavior = step.NpcBehaviors[j];
                        NpcDirectorRuntime runtime = GetRuntime(player, bindings, quest, step, behavior, npc, j);
                        if (runtime == null) continue;
                        if (receiveItem) handled |= runtime.OnReceiveItem(player, phrase);
                        else if (whisper)
                        {
                            IReadOnlyList<string> questStarts = runtime.OnWhisper(player, phrase);
                            for (int questIndex = 0; questIndex < questStarts.Count; questIndex++)
                                QuestDirectorActionExecutor.TryStartQuest(player, questStarts[questIndex]);
                        }
                        else handled |= runtime.OnInteract(player);
                        ArmNpcActions(player, bindings, quest, npc, j);
                    }
                }
            }
        }
        return handled;
    }

    private static void DispatchDeath(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null || !Bindings.TryGetValue(player, out PlayerBindings bindings)) return;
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
                    bool matchesNpc = behavior.Match.Equals("name", StringComparison.OrdinalIgnoreCase)
                        ? string.Equals(behavior.NpcId, npc.Name, StringComparison.OrdinalIgnoreCase)
                        : string.Equals(behavior.NpcId, npc.InternalID, StringComparison.OrdinalIgnoreCase);
                    bool matchesDirector = npc.Brain is NpcDirectorBrain attachedDirector
                        && !string.IsNullOrWhiteSpace(behavior.DirectorId)
                        && string.Equals(behavior.DirectorId, attachedDirector.DefinitionId, StringComparison.OrdinalIgnoreCase);
                    if (!matchesNpc && !matchesDirector) continue;
                    GetRuntime(player, bindings, quest, step, behavior, npc, j)?.OnDeath(player);
                }
            }
        }
    }

    private static NpcDirectorRuntime GetRuntime(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState quest, QuestDirectorStep step, QuestDirectorNpcBehavior behavior, GameNPC npc, int behaviorIndex)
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
        bool hasEncounterObjective = false;
        for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
        {
            QuestDirectorObjective objective = step.Objectives[objectiveIndex];
            if (objective.Type.Equals("encounter", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(objective.Target) || string.Equals(objective.Target, npc.InternalID, StringComparison.OrdinalIgnoreCase)))
            {
                hasEncounterObjective = true;
                break;
            }
        }
        if (events.Count == 0 && !hasEncounterObjective) return null;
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
        NpcDirectorRuntime runtime = new(
            definition,
            npc,
            brain,
            questScoped: true,
            eventFilter: eventDefinition => MatchesQuestProgress(quest, step, npc, eventDefinition));
        ScopedRuntime scoped = new(quest.BoundDefinition, step, runtime);
        scoped.DeathHandler = (_, sender, args) =>
        {
            if (sender is not GameNPC dyingNpc || string.IsNullOrWhiteSpace(dyingNpc.InternalID))
                return;

            // An encounter objective is completed only by the authored encounter
            // actor. A player killing the existing Shade must not complete this step.
            if (args is not DyingEventArgs dyingArgs ||
                dyingArgs.Killer is not GameNPC killer ||
                killer.Brain is not NpcDirectorBrain)
                return;

            EnqueueProgress(player, new("encounter", dyingNpc.InternalID));
        };
        GameEventMgr.AddHandler(npc, GameLivingEvent.Dying, scoped.DeathHandler);
        bindings.NpcRuntimes[key] = scoped;
        return runtime;
    }

    private static bool MatchesQuestProgress(
        QuestDirectorRuntimeState quest,
        QuestDirectorStep step,
        GameNPC npc,
        NpcDirectorEventDefinition eventDefinition)
    {
        if (!eventDefinition.QuestProgress.HasValue) return true;
        if (eventDefinition.Type != NpcDirectorEventType.ReceiveItem ||
            string.IsNullOrWhiteSpace(eventDefinition.ItemId)) return false;

        QuestDirectorCompiledDefinition.Step compiled =
            QuestDirectorCompiledDefinition.For(quest.BoundDefinition).Steps[quest.CurrentStepIndex];
        for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
        {
            QuestDirectorObjective objective = step.Objectives[objectiveIndex];
            if (!objective.Type.Equals("deliver-item", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(objective.ItemId, eventDefinition.ItemId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(objective.Target, npc.InternalID, StringComparison.OrdinalIgnoreCase)) continue;

            int progress = quest.ObjectiveProgress.TryGetValue(compiled.ProgressKeys[objectiveIndex], out int current)
                ? current
                : 0;
            return progress == eventDefinition.QuestProgress.Value;
        }

        return false;
    }

    private static void EnsureEncounterHandlers(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState quest)
    {
        if (player == null || bindings == null || quest?.Status != QuestDirectorRuntimeStatus.Active || quest.CurrentStep == null)
            return;

        QuestDirectorStep step = quest.CurrentStep;
        for (int behaviorIndex = 0; behaviorIndex < step.NpcBehaviors.Count; behaviorIndex++)
        {
            QuestDirectorNpcBehavior behavior = step.NpcBehaviors[behaviorIndex];
            if (!behavior.Match.Equals("id", StringComparison.OrdinalIgnoreCase)) continue;

            GameNPC npc = WorldMgr.GetNPCByInternalID(behavior.NpcId);
            if (npc == null && !string.IsNullOrWhiteSpace(behavior.DirectorId))
            {
                List<GameNPC> worldNpcs = WorldMgr.GetAllNPCs();
                for (int index = 0; index < worldNpcs.Count; index++)
                {
                    if (worldNpcs[index].Brain is NpcDirectorBrain director &&
                        string.Equals(director.DefinitionId, behavior.DirectorId, StringComparison.OrdinalIgnoreCase))
                    {
                        npc = worldNpcs[index];
                        break;
                    }
                }
            }

            // Quest-owned NPCs are transient world objects. Recreate an explicit
            // placement when the player's persisted step outlives a server restart.
            if (npc == null)
                npc = RestoreExplicitQuestSpawn(quest, behavior);

            if (npc != null)
                GetRuntime(player, bindings, quest, step, behavior, npc, behaviorIndex);
        }
    }

    private static GameNPC RestoreExplicitQuestSpawn(QuestDirectorRuntimeState quest, QuestDirectorNpcBehavior behavior)
    {
        if (quest == null || behavior == null || string.IsNullOrWhiteSpace(behavior.DirectorId))
            return null;

        int currentStepIndex = quest.CurrentStepIndex;
        if (currentStepIndex < 0 || currentStepIndex >= quest.BoundDefinition.Steps.Count)
            return null;

        QuestDirectorStep currentStep = quest.BoundDefinition.Steps[currentStepIndex];
        for (int actionIndex = 0; actionIndex < currentStep.OnStart.Count; actionIndex++)
        {
            GameNPC restored = RestoreExplicitQuestSpawn(currentStep.OnStart[actionIndex], behavior.DirectorId, quest);
            if (restored != null)
                return restored;
        }

        if (currentStepIndex == 0)
            return null;

        QuestDirectorStep previousStep = quest.BoundDefinition.Steps[currentStepIndex - 1];
        for (int actionIndex = 0; actionIndex < previousStep.OnComplete.Count; actionIndex++)
        {
            GameNPC restored = RestoreExplicitQuestSpawn(previousStep.OnComplete[actionIndex], behavior.DirectorId, quest);
            if (restored != null)
                return restored;
        }

        return null;
    }

    private static GameNPC RestoreExplicitQuestSpawn(QuestDirectorAction action, string directorId, QuestDirectorRuntimeState quest)
    {
        if (action == null || quest == null || action.Spawn == null ||
            !action.Type.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase) ||
            !action.Target.Equals(directorId, StringComparison.OrdinalIgnoreCase))
            return null;

        Region region = WorldMgr.GetRegion(action.Spawn.RegionId);
        if (region == null)
        {
            Log.Warn($"Quest Director could not restore NPC Director definition '{directorId}': region {action.Spawn.RegionId} was not available.");
            return null;
        }

        int count = Math.Max(1, action.Amount);
        GameNPC first = null;
        for (int spawnIndex = 0; spawnIndex < count; spawnIndex++)
        {
            if (!NpcDirectorRegistry.TrySpawnAt(
                    directorId,
                    region,
                    action.Spawn.X,
                    action.Spawn.Y,
                    action.Spawn.Z,
                    action.Spawn.Heading,
                    out GameNPC restored))
            {
                Log.Warn($"Quest Director could not restore NPC Director definition '{directorId}' at ({action.Spawn.RegionId}, {action.Spawn.X}, {action.Spawn.Y}, {action.Spawn.Z}).");
                break;
            }

            quest.TrackDirectorNpc(restored);
            first ??= restored;
        }

        return first;
    }

    private static QuestDirectorStep FindStep(QuestDirectorDefinition definition, string stepId)
    {
        return QuestDirectorCompiledDefinition.For(definition).StepIndexes.TryGetValue(stepId, out int index)
            ? definition.Steps[index] : null;
    }

    private static void PruneNpcRuntimes(PlayerBindings bindings, QuestDirectorRuntimeState quest, bool all)
    {
        if (quest.Status != QuestDirectorRuntimeStatus.Active)
            quest.DespawnTrackedDirectorNpcs();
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
            // A receive-item behavior can create a live encounter for the next
            // step. Keep that runtime alive long enough for the encounter to be
            // killed; terminal quest cleanup still disposes it normally.
            if (!all && quest.Status == QuestDirectorRuntimeStatus.Active && entry.Value.Runtime.HasLiveEncounter) continue;
            (stale ??= new()).Add(entry.Key);
            if (entry.Value.Timer != null) StopTimer(bindings, entry.Value.Timer);
            if (entry.Value.EncounterTimer != null) StopTimer(bindings, entry.Value.EncounterTimer);
            if (entry.Value.DeathHandler != null)
                GameEventMgr.RemoveHandler(entry.Key.Npc, GameLivingEvent.Dying, entry.Value.DeathHandler);
            entry.Value.Runtime.Dispose();
        }
        if (stale != null)
            for (int i = 0; i < stale.Count; i++) bindings.NpcRuntimes.Remove(stale[i]);
    }

    private static void ArmNpcActions(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState quest, GameNPC npc, int index)
    {
        if (!bindings.NpcRuntimes.TryGetValue((quest, npc, index), out ScopedRuntime scoped)) return;
        ArmEncounterMonitor(player, bindings, quest, scoped);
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
            ArmEncounterMonitor(player, bindings, quest, scoped);
            long next = scoped.Runtime.NextScheduledTick;
            if (next == long.MaxValue) { scoped.Timer = null; return 0; }
            return (int)Math.Clamp(next - GameLoop.GameLoopTime, 1, int.MaxValue);
        }, delay);
    }

    private static void ArmEncounterMonitor(GamePlayer player, PlayerBindings bindings, QuestDirectorRuntimeState quest, ScopedRuntime scoped)
    {
        if (!scoped.Runtime.NeedsTetherMonitor)
        {
            if (scoped.EncounterTimer != null)
            {
                StopTimer(bindings, scoped.EncounterTimer);
                scoped.EncounterTimer = null;
            }
            return;
        }

        if (scoped.EncounterTimer?.IsAlive == true)
            return;

        int interval = scoped.Runtime.EncounterTickInterval;
        scoped.EncounterTimer = ScheduleCallback(player, quest, _ =>
        {
            if (!ReferenceEquals(quest.BoundDefinition, scoped.Definition) || quest.Status != QuestDirectorRuntimeStatus.Active ||
                (!ReferenceEquals(quest.CurrentStep, scoped.Step) && !scoped.Runtime.HasLiveEncounter))
            {
                scoped.EncounterTimer = null;
                PruneNpcRuntimes(bindings, quest, false);
                return 0;
            }

            if (!scoped.Runtime.NeedsTetherMonitor)
            {
                scoped.EncounterTimer = null;
                return 0;
            }

            scoped.Runtime.Tick();
            if (!scoped.Runtime.NeedsTetherMonitor)
            {
                scoped.EncounterTimer = null;
                return 0;
            }

            return scoped.Runtime.EncounterTickInterval;
        }, interval);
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
            // Leaving flushes the work that belongs to the old session first. Any
            // notification that raced with that flush must not keep a bot binding
            // alive or be replayed after a reconnect.
            bindings.Events.Clear();
            bindings.DirtyRuntimes.Clear();
            foreach (ECSGameTimer timer in bindings.OwnedTimers.Keys) timer.Stop();
            bindings.OwnedTimers.Clear();
            bindings.Timers.Clear();
            foreach (KeyValuePair<(QuestDirectorRuntimeState Quest, GameNPC Npc, int Behavior), ScopedRuntime> entry in bindings.NpcRuntimes)
            {
                if (entry.Value.EncounterTimer != null)
                    StopTimer(bindings, entry.Value.EncounterTimer);
                if (entry.Value.DeathHandler != null)
                    GameEventMgr.RemoveHandler(entry.Key.Npc, GameLivingEvent.Dying, entry.Value.DeathHandler);
                entry.Value.Runtime.Dispose();
            }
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
