using System;
using System.Collections.Generic;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.SpellDirector;
using DOL.Database;
using DOL.GS;
using DOL.GS.Scripts;

namespace Blackthorn.GS.QuestDirector;

public sealed record QuestDirectorDefinition(
    DirectorVisibility Visibility, string Id, int Version, string Name, string Summary, string Story,
    int MinLevel, int MaxLevel, int RepeatLimit, string StartNpcId,
    IReadOnlyList<QuestDirectorItemDefinition> Items,
    IReadOnlyList<QuestDirectorCondition> Eligibility,
    IReadOnlyList<QuestDirectorAction> OnAccept,
    IReadOnlyList<QuestDirectorAction> OnDecline,
    IReadOnlyList<QuestDirectorStep> Steps,
    QuestDirectorRewards Rewards,
    IReadOnlyList<QuestDirectorAction> OnAbandon,
    IReadOnlyDictionary<string, string> InitialState,
    string SourcePath,
    IReadOnlyList<SpellDirectorDefinition> Spells = null)
{
    public string Category { get; init; } = "Epic";
    /// <summary>Optional chain name (storyline="...") that BTMap shows as a small label on each quest of the chain.</summary>
    public string Storyline { get; init; } = string.Empty;
    /// <summary>Optional launcher look for the quest (BTUIQuest.CustomDesign), e.g. "lore" for the Realm Chronicles. Empty keeps the default look.</summary>
    public string Design { get; init; } = string.Empty;
    /// <summary>Author-only provenance and unresolved world-data notes. Never shown to players.</summary>
    public string Notes { get; init; } = string.Empty;
    public string NextQuestId { get; init; } = string.Empty;
    public IReadOnlyList<QuestDirectorOfferNpc> OfferNpcs { get; init; } = Array.Empty<QuestDirectorOfferNpc>();
    /// <summary>Items restored once for characters whose active quest predates quest-item protection.</summary>
    public IReadOnlyList<QuestDirectorRepairItem> LegacyRepairItems { get; init; } = Array.Empty<QuestDirectorRepairItem>();
    /// <summary>When false, the quest may only be started by an authored quest action or event.</summary>
    public bool NativeOffer { get; init; } = true;
    /// <summary>What the giver says to an eligible player below MinLevel ({level} = MinLevel). Empty: the giver's own greeting.</summary>
    public string TooLowReply { get; init; } = string.Empty;
    /// <summary>What the giver says once the player has finished the quest. Empty: the giver's own greeting.</summary>
    public string CompletedReply { get; init; } = string.Empty;
}

public sealed record QuestDirectorOfferNpc(string NpcId, string ClassName);
public sealed record QuestDirectorRepairItem(string ItemId, int Count);

public sealed record QuestDirectorStep(
    string Id, string Title, string Description, bool Optional,
    IReadOnlyList<QuestDirectorCondition> Conditions,
    IReadOnlyList<QuestDirectorObjective> Objectives,
    IReadOnlyList<QuestDirectorAction> OnStart,
    IReadOnlyList<QuestDirectorAction> OnComplete,
    IReadOnlyList<QuestDirectorNpcBehavior> NpcBehaviors,
    IReadOnlyList<QuestDirectorTransition> Transitions)
{
    /// <summary>Short, action-oriented objective shown on the native Goal line.</summary>
    public string Goal { get; init; } = string.Empty;

    /// <summary>Number of distinct objectives required to finish this step. Defaults to every objective.</summary>
    public int RequiredObjectives { get; init; } = Objectives?.Count ?? 0;

    /// <summary>Actions emitted once for each unit of matching objective progress.</summary>
    public IReadOnlyList<QuestDirectorAction> OnProgress { get; init; } = Array.Empty<QuestDirectorAction>();
}

public sealed record QuestDirectorNpcBehavior(string NpcId, string DirectorId, IReadOnlyList<NpcDirectorEventDefinition> Events, string Match = "id");
public sealed record QuestDirectorTransition(string To, IReadOnlyList<QuestDirectorCondition> Conditions);

public sealed record QuestDirectorCondition(string Type, string Name, string Value, int Count, int Radius, bool Negate);
/// <summary>Objective matching data plus an optional map-only anchor that does not affect progression.</summary>
public sealed record QuestDirectorObjective(
    string Type,
    string Target,
    string ItemId,
    string AreaId,
    string Phrase,
    int Count,
    int DurationMs,
    string Prompt = "",
    string Match = "id",
    string MapTarget = "",
    string MapMatch = "id");
public sealed record QuestDirectorAction(
    string Type,
    string Target,
    string Value,
    string Text,
    int Amount,
    int DelayMs,
    NpcDirectorSpawnDefinition Spawn = null,
    int SpawnRadius = 0)
{
    /// <summary>
    /// spawn-npc-director only (attack="event-player"): each spawned NPC charges the player at once,
    /// whatever the level difference, instead of waiting for the player to wander into aggro range.
    /// </summary>
    public bool AttackPlayer { get; init; }

    /// <summary>
    /// give-item only: false hands out an ordinary item (tradeable, usable on
    /// other NPCs) instead of a protected quest item.
    /// </summary>
    public bool QuestItem { get; init; } = true;
}
public sealed record QuestDirectorScheduledAction(string Id, long ExecuteAtUnixMilliseconds, QuestDirectorAction Action);
public sealed record QuestDirectorRewards(long Experience, long Money, int RealmPoints, int BountyPoints, IReadOnlyList<QuestDirectorRewardItem> Items)
{
    /// <summary>True when experience="epic": scale experience like an epic quest (level x yellow con x 2).</summary>
    public bool EpicExperience { get; init; }

    /// <summary>experience="auto": computed on load by <see cref="QuestDirectorRewardCalculator"/>.</summary>
    public bool AutoExperience { get; init; }

    /// <summary>experience="auto": the work units it was priced from, so it can be priced again at the player's level.</summary>
    public double AutoUnits { get; init; }

    /// <summary>experience="auto": how many of those units are fighting; sets how much of the level cap the quest can reach.</summary>
    public double AutoFightUnits { get; init; }

    /// <summary>money="auto": computed on load by <see cref="QuestDirectorRewardCalculator"/>.</summary>
    public bool AutoMoney { get; init; }
}
public sealed record QuestDirectorRewardItem(string ItemId, int Count, bool Choice)
{
    /// <summary>
    /// Optional class name, base-class name, or numeric class ID required to receive this fixed reward.
    /// Class-filtered choice rewards are intentionally rejected by the XML loader.
    /// </summary>
    public string ClassName { get; init; } = string.Empty;
}
public sealed record QuestDirectorItemDefinition(
    string Id,
    string Name,
    int Model,
    string TemplateId = "",
    string Description = null)
{
    public QuestDirectorItemStats Stats { get; init; }
}

/// <summary>
/// Optional, source-authored overrides applied after a base template is cloned.  This lets
/// classic quest rewards retain their documented stats instead of inheriting unrelated loot.
/// </summary>
public sealed record QuestDirectorItemStats(
    int? Level, int? Quality, int? DpsAf, int? SpeedAbs, int? Hand, int? DamageType,
    int? ObjectType, int? ItemType, int? Weight, int? Bonus,
    int? Bonus1, int? Bonus1Type, int? Bonus2, int? Bonus2Type,
    int? Bonus3, int? Bonus3Type, int? Bonus4, int? Bonus4Type,
    int? Bonus5, int? Bonus5Type, int? Bonus6, int? Bonus6Type,
    int? SpellId, int? Charges, int? MaxCharges, int? CanUseEvery,
    int? ProcSpellId, int? BonusLevel, int? LevelRequirement,
    int? Realm, double? Utility,
    string AllowedClasses);

public enum QuestDirectorRuntimeStatus
{
    Active,
    Completed,
    Failed,
    Abandoned,
    AwaitingRewardChoice,
    RewardsPending
}

/// <summary>A normalized player event consumed by the deterministic quest state machine.</summary>
public sealed record QuestDirectorObjectiveSignal(
    string Type,
    string Target = "",
    string ItemId = "",
    string AreaId = "",
    string Phrase = "",
    int Amount = 1,
    string TargetName = "");

public readonly record struct QuestDirectorProgressResult(
    bool Matched,
    bool ObjectiveCompleted,
    bool StepCompleted,
    bool QuestCompleted,
    string PreviousStepId,
    string CurrentStepId,
    int Progress,
    int Required,
    IReadOnlyList<QuestDirectorAction> Actions,
    bool Changed = true)
{
    public static QuestDirectorProgressResult NoMatch(string stepId) =>
        new(false, false, false, false, stepId, stepId, 0, 0, Array.Empty<QuestDirectorAction>(), Changed: false);
}

public sealed record QuestDirectorRuntimeSnapshot(
    string QuestId,
    int DefinitionVersion,
    string CurrentStepId,
    QuestDirectorRuntimeStatus Status,
    IReadOnlyDictionary<string, string> Variables,
    IReadOnlyDictionary<string, int> ObjectiveProgress,
    string SelectedRewardItemId = "",
    string TerminalReason = "",
    IReadOnlyList<QuestDirectorScheduledAction> ScheduledActions = null);

/// <summary>Serializable, per-player state. Definition data never lives here.</summary>
public sealed class QuestDirectorRuntimeState
{
    internal DirectorExecutionGate Gate { get; }
    private readonly Func<QuestDirectorCondition, bool> _conditionEvaluator;
    private QuestDirectorCompiledDefinition _compiled;
    public int CurrentStepIndex => IndexOfStep(CurrentStepId);
    public string QuestId { get; }
    public int BoundVersion { get; private set; }
    public string CurrentStepId { get; private set; }
    public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> ObjectiveProgress { get; } = new(StringComparer.OrdinalIgnoreCase);
    public QuestDirectorDefinition BoundDefinition { get; private set; }
    public QuestDirectorRuntimeStatus Status { get; private set; } = QuestDirectorRuntimeStatus.Active;
    public string SelectedRewardItemId { get; private set; } = string.Empty;
    public string TerminalReason { get; private set; } = string.Empty;
    public List<QuestDirectorScheduledAction> ScheduledActions { get; } = new();
    private readonly List<GameNPC> _trackedDirectorNpcs = new();
    public bool HasScheduledActions { get { using (Gate.Enter()) return ScheduledActions.Count > 0; } }
    public QuestDirectorStep CurrentStep => FindCurrentStep();

    internal void TrackDirectorNpc(GameNPC npc)
    {
        if (npc == null) return;
        using (Gate.Enter()) _trackedDirectorNpcs.Add(npc);
    }

    internal void DespawnTrackedDirectorNpcs()
    {
        using (Gate.Enter())
        {
            for (int i = _trackedDirectorNpcs.Count - 1; i >= 0; i--)
            {
                GameNPC npc = _trackedDirectorNpcs[i];
                if (npc?.ObjectState == GameObject.eObjectState.Active)
                    npc.RemoveFromWorld();
            }
            _trackedDirectorNpcs.Clear();
        }
    }

    public QuestDirectorRuntimeState(
        QuestDirectorDefinition definition,
        string currentStepId = null,
        Func<QuestDirectorCondition, bool> conditionEvaluator = null,
        DOL.GS.GamePlayer owner = null)
    {
        Gate = owner == null ? new DirectorExecutionGate() : DirectorExecutionGate.For(owner);
        QuestId = definition.Id;
        BoundVersion = definition.Version;
        BoundDefinition = definition;
        _compiled = QuestDirectorCompiledDefinition.For(definition);
        _conditionEvaluator = conditionEvaluator;
        foreach (KeyValuePair<string, string> pair in definition.InitialState) Variables[pair.Key] = pair.Value;
        ApplyInternalActions(definition.OnAccept);
        CurrentStepId = currentStepId ?? definition.Steps[0].Id;
        if (currentStepId == null && definition.Steps[0].Optional && !ConditionsMatch(definition.Steps[0].Conditions))
        {
            int firstEligibleStep = FindNextStepIndex(1);
            if (firstEligibleStep < 0) BeginCompletion();
            else CurrentStepId = definition.Steps[firstEligibleStep].Id;
        }
        QuestDirectorStep initialStep = FindCurrentStep();
        if (Status == QuestDirectorRuntimeStatus.Active && initialStep != null) ApplyInternalActions(initialStep.OnStart);
    }

    public QuestDirectorRuntimeState(
        QuestDirectorDefinition definition,
        QuestDirectorRuntimeSnapshot snapshot,
        Func<QuestDirectorCondition, bool> conditionEvaluator = null,
        DOL.GS.GamePlayer owner = null)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        if (!string.Equals(definition.Id, snapshot.QuestId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Persisted quest '{snapshot.QuestId}' cannot bind to definition '{definition.Id}'.");
        Gate = owner == null ? new DirectorExecutionGate() : DirectorExecutionGate.For(owner);
        QuestId = definition.Id;
        BoundVersion = definition.Version;
        BoundDefinition = definition;
        _compiled = QuestDirectorCompiledDefinition.For(definition);
        _conditionEvaluator = conditionEvaluator;
        CurrentStepId = snapshot.CurrentStepId;
        if (FindCurrentStep() == null)
            throw new InvalidOperationException($"Persisted quest '{snapshot.QuestId}' references missing step '{snapshot.CurrentStepId}'.");
        Status = snapshot.Status;
        SelectedRewardItemId = snapshot.SelectedRewardItemId ?? string.Empty;
        TerminalReason = snapshot.TerminalReason ?? string.Empty;
        foreach (KeyValuePair<string, string> pair in snapshot.Variables) Variables[pair.Key] = pair.Value;
        foreach (KeyValuePair<string, int> pair in snapshot.ObjectiveProgress) ObjectiveProgress[pair.Key] = Math.Max(0, pair.Value);
        if (snapshot.ScheduledActions != null)
            for (int i = 0; i < snapshot.ScheduledActions.Count; i++)
                if (snapshot.ScheduledActions[i]?.Action != null) ScheduledActions.Add(snapshot.ScheduledActions[i]);
    }

    public QuestDirectorRuntimeSnapshot CreateSnapshot()
    {
        using (Gate.Enter())
            return new(
                QuestId,
                BoundVersion,
                CurrentStepId,
                Status,
                new Dictionary<string, string>(Variables, StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, int>(ObjectiveProgress, StringComparer.OrdinalIgnoreCase),
                SelectedRewardItemId,
                TerminalReason,
                new List<QuestDirectorScheduledAction>(ScheduledActions));
    }

    public QuestDirectorScheduledAction ScheduleAction(QuestDirectorAction action, long executeAtUnixMilliseconds)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        using (Gate.Enter())
        {
            QuestDirectorScheduledAction scheduled = new(Guid.NewGuid().ToString("N"), executeAtUnixMilliseconds, action with { DelayMs = 0 });
            ScheduledActions.Add(scheduled);
            return scheduled;
        }
    }

    internal void RestoreScheduledAction(QuestDirectorScheduledAction scheduled)
    {
        using (Gate.Enter())
        {
            for (int i = 0; i < ScheduledActions.Count; i++)
                if (ScheduledActions[i].Id == scheduled.Id) return;
            ScheduledActions.Add(scheduled);
        }
    }

    public bool TryTakeScheduledAction(string id, out QuestDirectorAction action)
    {
        using (Gate.Enter())
        {
            for (int i = 0; i < ScheduledActions.Count; i++)
            {
                if (!string.Equals(ScheduledActions[i].Id, id, StringComparison.Ordinal)) continue;
                action = ScheduledActions[i].Action;
                ScheduledActions.RemoveAt(i);
                return true;
            }
        }
        action = null;
        return false;
    }

    public bool TryRebind(QuestDirectorDefinition definition, out string error)
    {
        using (Gate.Enter())
        {
            if (!string.Equals(QuestId, definition.Id, StringComparison.OrdinalIgnoreCase)) { error = "Quest identity changed."; return false; }
            QuestDirectorCompiledDefinition compiled = QuestDirectorCompiledDefinition.For(definition);
            if (!compiled.StepIndexes.ContainsKey(CurrentStepId)) { error = $"Active step '{CurrentStepId}' no longer exists; runtime remains on version {BoundVersion}."; return false; }
            BoundVersion = definition.Version;
            BoundDefinition = definition;
            _compiled = compiled;
            error = null;
            return true;
        }
    }

    public bool TrySetCurrentStep(string stepId)
    {
        using (Gate.Enter())
        {
            int index = IndexOfStep(stepId);
            if (index < 0) return false;
            CurrentStepId = BoundDefinition.Steps[index].Id;
            return true;
        }
    }

    public IReadOnlyList<QuestDirectorAction> GetCurrentStepStartActions()
    {
        QuestDirectorStep step = FindCurrentStep();
        return step?.OnStart ?? Array.Empty<QuestDirectorAction>();
    }

    /// <summary>
    /// Applies one gameplay event to the active step. The method is deliberately
    /// free of world/database calls so progression is atomic, testable, and shared
    /// by NPC, kill, inventory, area, and timer adapters.
    /// </summary>
    public QuestDirectorProgressResult ApplyObjectiveSignal(
        QuestDirectorObjectiveSignal signal,
        Func<IReadOnlyList<QuestDirectorAction>, bool> actionPreflight = null)
    {
        if (signal == null) throw new ArgumentNullException(nameof(signal));
        using (Gate.Enter())
        {
            QuestDirectorStep step = FindCurrentStep();
            if (Status != QuestDirectorRuntimeStatus.Active || step == null)
                return QuestDirectorProgressResult.NoMatch(CurrentStepId);

            QuestDirectorCompiledDefinition.Step compiledStep = _compiled.Steps[CurrentStepIndex];
            HydrateAutomaticObjectives(step, compiledStep);
            int hydratedObjectives = CountCompletedObjectives(compiledStep);
            if (hydratedObjectives >= step.RequiredObjectives)
                return CompleteCurrentStep(step, hydratedObjectives, step.RequiredObjectives, actionPreflight: actionPreflight);
            if (signal.Type == null || !compiledStep.ObjectivesByType.TryGetValue(signal.Type, out int[] candidates))
                return QuestDirectorProgressResult.NoMatch(step.Id);
            for (int candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
            {
                int index = candidates[candidateIndex];
                QuestDirectorObjective objective = step.Objectives[index];
                if (!Matches(objective, signal)) continue;

                string progressKey = compiledStep.ProgressKeys[index];
                int required = compiledStep.Required[index];
                int amount = Math.Max(1, signal.Amount);
                int current = ObjectiveProgress.TryGetValue(progressKey, out int existing) ? existing : 0;
                if (current >= required)
                    return new(true, false, false, false, step.Id, step.Id, current, required, Array.Empty<QuestDirectorAction>(), Changed: false);
                int previous = current;
                current += Math.Min(amount, required - current);
                int appliedAmount = current - previous;
                List<QuestDirectorAction> progressActions = RepeatActions(step.OnProgress, appliedAmount);
                if (current < required)
                {
                    if (actionPreflight != null && !actionPreflight(progressActions))
                        return BlockedByActionPreflight(step.Id, previous, required);

                    ObjectiveProgress[progressKey] = current;
                    ApplyInternalActions(progressActions);
                    return new(true, false, false, false, step.Id, step.Id, current, required, progressActions);
                }

                ObjectiveProgress[progressKey] = current;
                int completedObjectives = CountCompletedObjectives(compiledStep);
                if (completedObjectives < step.RequiredObjectives)
                {
                    if (actionPreflight != null && !actionPreflight(progressActions))
                    {
                        RestoreObjectiveProgress(progressKey, previous);
                        return BlockedByActionPreflight(step.Id, previous, required);
                    }

                    ApplyInternalActions(progressActions);
                    return new(true, true, false, false, step.Id, step.Id, current, required, progressActions);
                }

                QuestDirectorProgressResult completion = CompleteCurrentStep(
                    step,
                    current,
                    required,
                    progressActions,
                    actionPreflight);
                if (!completion.Changed)
                    RestoreObjectiveProgress(progressKey, previous);
                return completion;
            }
            return QuestDirectorProgressResult.NoMatch(step.Id);
        }
    }

    private static List<QuestDirectorAction> RepeatActions(IReadOnlyList<QuestDirectorAction> actions, int repetitions)
    {
        if (actions == null || actions.Count == 0 || repetitions <= 0) return new();
        List<QuestDirectorAction> result = new();
        for (int repetition = 0; repetition < repetitions; repetition++)
            for (int actionIndex = 0; actionIndex < actions.Count; actionIndex++)
                result.Add(actions[actionIndex]);
        return result;
    }

    private void HydrateAutomaticObjectives(QuestDirectorStep step, QuestDirectorCompiledDefinition.Step compiledStep)
    {
        if (_conditionEvaluator == null) return;
        for (int i = 0; i < step.Objectives.Count; i++)
        {
            QuestDirectorObjective objective = step.Objectives[i];
            QuestDirectorCondition condition;
            if (objective.Type.Equals("quest-completed", StringComparison.OrdinalIgnoreCase))
                condition = new("quest-completed", string.Empty, objective.Target, 1, 0, false);
            else if (objective.Type.Equals("reach-level", StringComparison.OrdinalIgnoreCase))
                condition = new("level", string.Empty, objective.Target, 1, 0, false);
            else
                continue;
            if (_conditionEvaluator(condition)) ObjectiveProgress[compiledStep.ProgressKeys[i]] = compiledStep.Required[i];
        }
    }

    private int CountCompletedObjectives(QuestDirectorCompiledDefinition.Step compiledStep)
    {
        int completed = 0;
        for (int i = 0; i < compiledStep.Required.Length; i++)
            if (ObjectiveProgress.TryGetValue(compiledStep.ProgressKeys[i], out int progress) && progress >= compiledStep.Required[i])
                completed++;
        return completed;
    }

    /// <summary>
    /// Completes the active step without requiring its gameplay signals. Intended for privileged
    /// diagnostic commands; it follows the same transition and action path as normal progression.
    /// </summary>
    public QuestDirectorProgressResult ForceCompleteCurrentStep(
        Func<IReadOnlyList<QuestDirectorAction>, bool> actionPreflight = null)
    {
        using (Gate.Enter())
        {
            QuestDirectorStep step = FindCurrentStep();
            if (Status != QuestDirectorRuntimeStatus.Active || step == null)
                return QuestDirectorProgressResult.NoMatch(CurrentStepId);

            QuestDirectorCompiledDefinition.Step compiledStep = _compiled.Steps[CurrentStepIndex];
            int completedObjectives = 0;
            for (int i = 0; i < step.Objectives.Count; i++)
            {
                int required = compiledStep.Required[i];
                if (ObjectiveProgress.TryGetValue(compiledStep.ProgressKeys[i], out int progress) && progress >= required)
                    completedObjectives++;
            }

            for (int i = 0; i < step.Objectives.Count && completedObjectives < step.RequiredObjectives; i++)
            {
                int required = compiledStep.Required[i];
                string progressKey = compiledStep.ProgressKeys[i];
                if (ObjectiveProgress.TryGetValue(progressKey, out int progress) && progress >= required) continue;
                ObjectiveProgress[progressKey] = required;
                completedObjectives++;
            }

            Dictionary<string, int> originalProgress = new(ObjectiveProgress, StringComparer.OrdinalIgnoreCase);
            QuestDirectorProgressResult result = CompleteCurrentStep(
                step,
                completedObjectives,
                step.RequiredObjectives,
                actionPreflight: actionPreflight);
            if (!result.Changed)
            {
                ObjectiveProgress.Clear();
                foreach (KeyValuePair<string, int> pair in originalProgress)
                    ObjectiveProgress[pair.Key] = pair.Value;
            }
            return result;
        }
    }

    private QuestDirectorProgressResult CompleteCurrentStep(
        QuestDirectorStep step,
        int progress,
        int required,
        IReadOnlyList<QuestDirectorAction> progressActions = null,
        Func<IReadOnlyList<QuestDirectorAction>, bool> actionPreflight = null)
    {
        List<QuestDirectorAction> actions = progressActions == null
            ? new()
            : new(progressActions);
        actions.AddRange(step.OnComplete);
        int stepIndex = IndexOfStep(step.Id);
        int nextStepIndex = ResolveNextStepIndex(step, stepIndex);
        bool hasTerminalAction = HasTerminalInternalAction(actions);
        List<QuestDirectorAction> preflightActions = actionPreflight == null
            ? null
            : new(actions);
        if (preflightActions != null && Status == QuestDirectorRuntimeStatus.Active &&
            nextStepIndex >= 0 && !hasTerminalAction)
            preflightActions.AddRange(BoundDefinition.Steps[nextStepIndex].OnStart);
        if (actionPreflight != null && !actionPreflight(preflightActions))
            return BlockedByActionPreflight(step.Id, progress, required);

        ApplyInternalActions(actions);
        bool reachedEnd = Status == QuestDirectorRuntimeStatus.Completed ||
            (Status == QuestDirectorRuntimeStatus.Active && nextStepIndex < 0);
        string previousStep = step.Id;
        if (reachedEnd && (Status == QuestDirectorRuntimeStatus.Active || Status == QuestDirectorRuntimeStatus.Completed))
            BeginCompletion();
        else if (Status == QuestDirectorRuntimeStatus.Active)
        {
            CurrentStepId = BoundDefinition.Steps[nextStepIndex].Id;
            actions.AddRange(BoundDefinition.Steps[nextStepIndex].OnStart);
            ApplyInternalActions(BoundDefinition.Steps[nextStepIndex].OnStart);
        }
        return new(
            true,
            true,
            true,
            Status == QuestDirectorRuntimeStatus.Completed || Status == QuestDirectorRuntimeStatus.RewardsPending,
            previousStep,
            CurrentStepId,
            progress,
            required,
            actions);
    }

    private static bool HasTerminalInternalAction(IReadOnlyList<QuestDirectorAction> actions)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            string type = actions[i].Type;
            if (type.Equals("complete-quest", StringComparison.OrdinalIgnoreCase) ||
                type.Equals("fail-quest", StringComparison.OrdinalIgnoreCase) ||
                type.Equals("abandon-quest", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static QuestDirectorProgressResult BlockedByActionPreflight(string stepId, int progress, int required) =>
        new(false, false, false, false, stepId, stepId, progress, required, Array.Empty<QuestDirectorAction>(), Changed: false);

    private void RestoreObjectiveProgress(string progressKey, int previous)
    {
        if (previous > 0)
            ObjectiveProgress[progressKey] = previous;
        else
            ObjectiveProgress.Remove(progressKey);
    }

    public bool Fail(string reason = null)
    {
        using (Gate.Enter())
        {
            if (Status != QuestDirectorRuntimeStatus.Active) return false;
            TerminalReason = reason?.Trim() ?? string.Empty;
            Status = QuestDirectorRuntimeStatus.Failed;
            return true;
        }
    }

    public bool Abandon(string reason = null)
    {
        using (Gate.Enter())
        {
            if (Status != QuestDirectorRuntimeStatus.Active) return false;
            ApplyAbandonCleanup();
            TerminalReason = reason?.Trim() ?? string.Empty;
            Status = QuestDirectorRuntimeStatus.Abandoned;
            return true;
        }
    }

    public void ApplyAbandonCleanup()
    {
        using (Gate.Enter()) ApplyInternalActions(BoundDefinition.OnAbandon);
    }

    public IReadOnlyList<QuestDirectorRewardItem> GetRewardChoices()
    {
        List<QuestDirectorRewardItem> choices = new();
        for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
            if (BoundDefinition.Rewards.Items[i].Choice) choices.Add(BoundDefinition.Rewards.Items[i]);
        return choices;
    }

    public IReadOnlyList<QuestDirectorRewardItem> GetRewardChoices(GamePlayer player)
    {
        List<QuestDirectorRewardItem> choices = new();
        for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem reward = BoundDefinition.Rewards.Items[i];
            if (reward.Choice && MatchesPlayerClass(player, reward)) choices.Add(reward);
        }
        return choices;
    }

    public bool TryChooseReward(string itemId, out QuestDirectorRewardItem reward)
    {
        using (Gate.Enter())
        {
            reward = null;
            if (Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice || string.IsNullOrWhiteSpace(itemId)) return false;
            for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
            {
                QuestDirectorRewardItem candidate = BoundDefinition.Rewards.Items[i];
                // Class-filtered rewards require the player-aware overload below. Failing closed here
                // prevents future callers from accidentally bypassing class eligibility.
                if (!candidate.Choice || !string.IsNullOrWhiteSpace(candidate.ClassName) ||
                    !string.Equals(candidate.ItemId, itemId, StringComparison.OrdinalIgnoreCase)) continue;
                reward = candidate;
                SelectedRewardItemId = candidate.ItemId;
                Status = QuestDirectorRuntimeStatus.RewardsPending;
                return true;
            }
            return false;
        }
    }

    public bool TryChooseReward(GamePlayer player, string itemId, out QuestDirectorRewardItem reward)
    {
        using (Gate.Enter())
        {
            reward = null;
            if (Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice || string.IsNullOrWhiteSpace(itemId)) return false;
            for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
            {
                QuestDirectorRewardItem candidate = BoundDefinition.Rewards.Items[i];
                if (!candidate.Choice || !string.Equals(candidate.ItemId, itemId, StringComparison.OrdinalIgnoreCase) ||
                    !MatchesPlayerClass(player, candidate)) continue;
                reward = candidate;
                SelectedRewardItemId = candidate.ItemId;
                Status = QuestDirectorRuntimeStatus.RewardsPending;
                return true;
            }
            return false;
        }
    }

    public bool TryCompleteWithoutRewardChoice(GamePlayer player)
    {
        using (Gate.Enter())
        {
            if (Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice ||
                GetRewardChoices(player).Count > 0)
                return false;

            SelectedRewardItemId = string.Empty;
            Status = QuestDirectorRuntimeStatus.RewardsPending;
            return true;
        }
    }

    private static bool MatchesPlayerClass(GamePlayer player, QuestDirectorRewardItem reward) =>
        string.IsNullOrWhiteSpace(reward.ClassName) || QuestDirectorConditionEvaluator.MatchesClass(player, reward.ClassName);

    public QuestDirectorRewardItem GetSelectedRewardChoice()
    {
        if (string.IsNullOrWhiteSpace(SelectedRewardItemId)) return null;
        for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem candidate = BoundDefinition.Rewards.Items[i];
            if (candidate.Choice && string.Equals(candidate.ItemId, SelectedRewardItemId, StringComparison.OrdinalIgnoreCase)) return candidate;
        }
        return null;
    }

    public string GetPlayerStatusText()
    {
        using (Gate.Enter())
        {
            if (Status == QuestDirectorRuntimeStatus.AwaitingRewardChoice)
                return $"{BoundDefinition.Name}: choose one completion reward.";
            if (Status == QuestDirectorRuntimeStatus.RewardsPending)
                return $"{BoundDefinition.Name}: delivering completion rewards.";
            if (Status != QuestDirectorRuntimeStatus.Active)
                return string.IsNullOrWhiteSpace(TerminalReason)
                    ? $"{BoundDefinition.Name}: {Status}."
                    : $"{BoundDefinition.Name}: {Status} — {TerminalReason}";
            QuestDirectorStep step = FindCurrentStep();
            if (step == null) return $"{BoundDefinition.Name}: active step is unavailable.";
            List<string> objectives = new(step.Objectives.Count);
            for (int i = 0; i < step.Objectives.Count; i++)
            {
                QuestDirectorObjective objective = step.Objectives[i];
                int required = objective.Type.Equals("timer", StringComparison.OrdinalIgnoreCase)
                    ? Math.Max(1, objective.DurationMs)
                    : Math.Max(1, objective.Count);
                int progress = ObjectiveProgress.TryGetValue(_compiled.Steps[CurrentStepIndex].ProgressKeys[i], out int current) ? current : 0;
                objectives.Add(DescribeObjective(objective, progress, required));
            }
            string requirement = step.RequiredObjectives < step.Objectives.Count
                ? $"Complete any {step.RequiredObjectives} of the following {step.Objectives.Count} objectives.\n"
                : string.Empty;
            return $"{BoundDefinition.Name} — {step.Title}\n{step.Description}\n{requirement}{string.Join("\n", objectives)}";
        }
    }

    public bool CompleteRewardDelivery()
    {
        using (Gate.Enter())
        {
            if (Status != QuestDirectorRuntimeStatus.RewardsPending) return false;
            Status = QuestDirectorRuntimeStatus.Completed;
            return true;
        }
    }

    /// <summary>
    /// True while the current step still needs the player to talk to, whisper to or hand something to one of
    /// <paramref name="npcIds"/>. Read without the gate (it feeds NPC quest indicators, built on packet threads):
    /// a race only costs one stale indicator, which the next save repaints.
    /// </summary>
    internal bool HasPendingNpcObjective(IReadOnlySet<string> npcIds)
    {
        try
        {
            if (Status != QuestDirectorRuntimeStatus.Active || npcIds == null || npcIds.Count == 0) return false;
            int stepIndex = CurrentStepIndex;
            if (stepIndex < 0) return false;
            QuestDirectorStep step = BoundDefinition.Steps[stepIndex];
            QuestDirectorCompiledDefinition.Step compiled = _compiled.Steps[stepIndex];
            for (int i = 0; i < step.Objectives.Count; i++)
            {
                QuestDirectorObjective objective = step.Objectives[i];
                if (!IsNpcObjective(objective.Type) || !npcIds.Contains(objective.Target ?? string.Empty)) continue;
                if (ObjectiveProgress.TryGetValue(compiled.ProgressKeys[i], out int done) && done >= compiled.Required[i]) continue;
                return true;
            }
        }
        catch (InvalidOperationException) { }
        catch (IndexOutOfRangeException) { }
        return false;
    }

    internal static bool IsNpcObjective(string type) =>
        type.Equals("interact-npc", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("whisper-npc", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("deliver-item", StringComparison.OrdinalIgnoreCase);

    private QuestDirectorStep FindCurrentStep()
    {
        int index = IndexOfStep(CurrentStepId);
        return index < 0 ? null : BoundDefinition.Steps[index];
    }

    private int IndexOfStep(string stepId)
    {
        return stepId != null && _compiled.StepIndexes.TryGetValue(stepId, out int index) ? index : -1;
    }

    private int FindNextStepIndex(int startIndex)
    {
        for (int index = Math.Max(0, startIndex); index < BoundDefinition.Steps.Count; index++)
        {
            QuestDirectorStep candidate = BoundDefinition.Steps[index];
            if (!candidate.Optional || ConditionsMatch(candidate.Conditions)) return index;
        }
        return -1;
    }

    private int ResolveNextStepIndex(QuestDirectorStep step, int stepIndex)
    {
        if (step.Transitions == null || step.Transitions.Count == 0)
            return FindNextStepIndex(stepIndex + 1);
        for (int i = 0; i < step.Transitions.Count; i++)
            if (ConditionsMatch(step.Transitions[i].Conditions)) return IndexOfStep(step.Transitions[i].To);
        return -1;
    }

    private bool ConditionsMatch(IReadOnlyList<QuestDirectorCondition> conditions)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            QuestDirectorCondition condition = conditions[i];
            bool matched;
            if (condition.Type.Equals("state-is", StringComparison.OrdinalIgnoreCase))
                matched = Variables.TryGetValue(condition.Name, out string value) &&
                    string.Equals(value, condition.Value, StringComparison.OrdinalIgnoreCase);
            else
                matched = _conditionEvaluator?.Invoke(condition) ?? false;
            if (condition.Negate) matched = !matched;
            if (!matched) return false;
        }
        return true;
    }

    private static bool Matches(QuestDirectorObjective objective, QuestDirectorObjectiveSignal signal)
    {
        if (!string.Equals(objective.Type, signal.Type, StringComparison.OrdinalIgnoreCase)) return false;
        string actualTarget = (objective.Type.Equals("kill", StringComparison.OrdinalIgnoreCase) ||
            objective.Type.Equals("interact-object", StringComparison.OrdinalIgnoreCase) ||
            objective.Type.Equals("sit-object", StringComparison.OrdinalIgnoreCase) ||
            objective.Type.Equals("interact-npc", StringComparison.OrdinalIgnoreCase)) &&
            objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase)
                ? signal.TargetName
                : signal.Target;
        if (!SameWhenRequired(objective.Target, actualTarget)) return false;
        if (!SameItemWhenRequired(objective.ItemId, signal.ItemId)) return false;
        if (!SameWhenRequired(objective.AreaId, signal.AreaId)) return false;
        if (!string.IsNullOrWhiteSpace(objective.Phrase) &&
            !string.Equals(objective.Phrase.Trim(), signal.Phrase?.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static bool SameWhenRequired(string required, string actual) =>
        string.IsNullOrWhiteSpace(required) || string.Equals(required.Trim(), actual?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameItemWhenRequired(string required, string actual)
    {
        if (string.IsNullOrWhiteSpace(required)) return true;
        if (string.IsNullOrWhiteSpace(actual)) return false;
        if (string.Equals(required.Trim(), actual.Trim(), StringComparison.OrdinalIgnoreCase)) return true;

        int uniqueSeparator = actual.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal);
        return uniqueSeparator > 0 && string.Equals(
            required.Trim(),
            actual[..uniqueSeparator].Trim(),
            StringComparison.OrdinalIgnoreCase);
    }

    private void BeginCompletion()
    {
        Status = QuestDirectorNavigationService.IsEpicQuest(BoundDefinition) || HasRewardChoicesForCurrentPlayer()
            ? QuestDirectorRuntimeStatus.AwaitingRewardChoice
            : QuestDirectorRuntimeStatus.RewardsPending;
    }

    private bool HasRewardChoicesForCurrentPlayer()
    {
        for (int i = 0; i < BoundDefinition.Rewards.Items.Count; i++)
        {
            QuestDirectorRewardItem reward = BoundDefinition.Rewards.Items[i];
            if (!reward.Choice) continue;
            if (string.IsNullOrWhiteSpace(reward.ClassName) || _conditionEvaluator == null ||
                _conditionEvaluator(new("class", string.Empty, reward.ClassName, 1, 0, false)))
                return true;
        }
        return false;
    }

    private static string DescribeObjective(QuestDirectorObjective objective, int progress, int required)
    {
        string count = required > 1 ? $" ({progress}/{required})" : string.Empty;
        string target = GetPlayerFacingTarget(objective.Target);
        string item = GetPlayerFacingItem(objective.ItemId);
        return objective.Type.ToLowerInvariant() switch
        {
            "interact-npc" => $"Talk to {target}{count}.",
            "interact-object" => $"Interact with {target}{count}.",
            "sit-object" => $"Sit by {target}{count}.",
            "whisper-npc" => $"Whisper ‘{objective.Phrase}’ to {target}{count}.",
            "kill" => string.IsNullOrWhiteSpace(objective.Target) ? $"Defeat {count} creatures." : $"Defeat {target}{count}.",
            "collect-item" => $"Collect {item}{count}.",
            "use-item" => $"Use {item}{count}.",
            "equip-item" => $"Wield {item}{count}.",
            // Signals raised by game systems rather than typed commands get their own wording.
            "use-command" when objective.Target.Equals("enhance item", StringComparison.OrdinalIgnoreCase) => $"Get one of your items enhanced{count}.",
            "use-command" when objective.Target.Equals("enhance other", StringComparison.OrdinalIgnoreCase) => $"Enhance another player's item{count}.",
            "use-command" when objective.Target.Equals("mentorship pupil", StringComparison.OrdinalIgnoreCase) => $"Group and sync with a player at least 10 levels below you{count}.",
            "use-command" when objective.Target.Equals("mentorship start", StringComparison.OrdinalIgnoreCase) => $"Start earning mentorship gold{count}.",
            "use-command" when objective.Target.Equals("mentorship travel", StringComparison.OrdinalIgnoreCase) => $"Explore somewhere new with your pupil while mentoring{count}.",
            "use-command" when objective.Target.Equals("mentorship gold", StringComparison.OrdinalIgnoreCase) => $"Earn gold by mentoring{count}.",
            "use-command" => $"Use /{objective.Target}{count}.",
            "deliver-item" => $"Deliver {item} to {target}{count}.",
            "enter-area" => $"Enter {objective.AreaId}.",
            "quest-completed" => $"Complete {target}{count}.",
            "reach-level" => $"Reach level {target}.",
            "encounter" => $"Witness the scripted encounter{count}.",
            "timer" => $"Wait for the step timer ({TimeSpan.FromMilliseconds(Math.Min(progress, required)):g}/{TimeSpan.FromMilliseconds(required):g}).",
            _ => $"Complete {objective.Type}{count}."
        };
    }

    private static string GetPlayerFacingItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId)) return "the quest item";
        string name = StartDbCache.GetItemTemplate(itemId)?.Name;
        return string.IsNullOrWhiteSpace(name) ? itemId : name;
    }

    private static string GetPlayerFacingTarget(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "the marked target";
        if (NpcDirectorRegistry.TryGetById(target, out NpcDirectorDefinition director) && !string.IsNullOrWhiteSpace(director.Name))
            return director.Name;
        GameNPC npc = WorldMgr.GetNPCByInternalID(target);
        if (!string.IsNullOrWhiteSpace(npc?.Name)) return npc.Name;
        return long.TryParse(target, out _) ? "the marked target" : target;
    }

    private void ApplyInternalActions(IReadOnlyList<QuestDirectorAction> actions)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            QuestDirectorAction action = actions[i];
            switch (action.Type.ToLowerInvariant())
            {
                case "set-state":
                    if (!string.IsNullOrWhiteSpace(action.Target)) Variables[action.Target] = action.Value ?? string.Empty;
                    break;
                case "clear-state":
                    if (!string.IsNullOrWhiteSpace(action.Target)) Variables.Remove(action.Target);
                    break;
                case "complete-quest": BeginCompletion(); break;
                case "fail-quest": TerminalReason = action.Text?.Trim() ?? string.Empty; Status = QuestDirectorRuntimeStatus.Failed; break;
                case "abandon-quest": TerminalReason = action.Text?.Trim() ?? string.Empty; Status = QuestDirectorRuntimeStatus.Abandoned; break;
            }
        }
    }
}
