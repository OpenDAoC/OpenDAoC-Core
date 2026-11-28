using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.Events;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.Language;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Projects the canonical Quest Director runtime into the native DAoC quest
/// journal. The projection owns no persistence or progression state.
/// </summary>
public static class QuestDirectorJournalService
{
    private static readonly ConditionalWeakTable<GamePlayer, Dictionary<string, QuestDirectorJournalQuest>> Entries = new();

    public static void Attach(GamePlayer player, QuestDirectorRuntimeState runtime, bool announceAssignment = false)
    {
        if (player == null || runtime == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        if (!IsVisible(runtime.Status)) return;
        Dictionary<string, QuestDirectorJournalQuest> entries = Entries.GetOrCreateValue(player);
        if (entries.TryGetValue(runtime.QuestId, out QuestDirectorJournalQuest existing))
        {
            existing.SynchronizeFromDirector(runtime);
            return;
        }
        QuestDirectorJournalQuest entry = new(player, runtime, announceAssignment);
        if (player.AddQuest(entry)) entries[runtime.QuestId] = entry;
        else
            player.Out.SendMessage(
                $"{runtime.BoundDefinition.Name} is active, but your quest journal is full. Use /directorquest {runtime.QuestId} to view it.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
    }

    public static void Refresh(
        GamePlayer player,
        QuestDirectorRuntimeState runtime,
        QuestDirectorProgressResult? progress = null)
    {
        if (player == null || runtime == null) return;
        using var ownership = DirectorExecutionGate.For(player).Enter();
        if (!IsVisible(runtime.Status))
        {
            Detach(player, runtime.QuestId);
            return;
        }
        Dictionary<string, QuestDirectorJournalQuest> entries = Entries.GetOrCreateValue(player);
        if (!entries.TryGetValue(runtime.QuestId, out QuestDirectorJournalQuest entry))
        {
            Attach(player, runtime);
            return;
        }
        entry.SynchronizeFromDirector(runtime, progress);
    }

    public static void Detach(GamePlayer player, string questId)
    {
        if (player == null || string.IsNullOrWhiteSpace(questId) || !Entries.TryGetValue(player, out Dictionary<string, QuestDirectorJournalQuest> entries)) return;
        using (DirectorExecutionGate.For(player).Enter())
            if (entries.Remove(questId, out QuestDirectorJournalQuest entry)) player.RemoveQuest(entry, notifyPlayer: true);
    }

    public static void Complete(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (!TryRelease(player, runtime?.QuestId, out QuestDirectorJournalQuest entry)) return;
        entry.Bind(runtime);
        entry.CompleteFromDirector();
    }

    public static bool OpenRewardWindow(GamePlayer player, QuestDirectorRuntimeState runtime, GameObject questGiver = null)
    {
        if (player == null || runtime == null || runtime.Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice ||
            !Entries.TryGetValue(player, out Dictionary<string, QuestDirectorJournalQuest> entries) ||
            !entries.TryGetValue(runtime.QuestId, out QuestDirectorJournalQuest entry)) return false;

        entry.Bind(runtime);
        player.Out.SendQuestRewardWindow(questGiver ?? player, player, entry);
        return true;
    }

    public static void Abandon(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (!TryRelease(player, runtime?.QuestId, out QuestDirectorJournalQuest entry)) return;
        entry.Bind(runtime);
        entry.AbandonFromDirector();
    }

    private static bool TryRelease(GamePlayer player, string questId, out QuestDirectorJournalQuest entry)
    {
        entry = null;
        return player != null && !string.IsNullOrWhiteSpace(questId) &&
               Entries.TryGetValue(player, out Dictionary<string, QuestDirectorJournalQuest> entries) &&
               entries.Remove(questId, out entry);
    }

    public static bool IsVisible(QuestDirectorRuntimeStatus status) =>
        status is QuestDirectorRuntimeStatus.Active or QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending;

    public static string BuildDescription(QuestDirectorRuntimeState runtime)
    {
        using var ownership = runtime.Gate.Enter();
        if (runtime.Status == QuestDirectorRuntimeStatus.RewardsPending)
            return "Your completion rewards are being delivered.";
        QuestDirectorStep step = runtime.CurrentStep;
        if (step == null) return "The current quest step is unavailable.";
        return !string.IsNullOrWhiteSpace(step.Description)
            ? step.Description
            : !string.IsNullOrWhiteSpace(step.Goal)
                ? step.Goal
                : step.Title;
    }

    internal static string BuildGoalDescription(QuestDirectorRuntimeState runtime)
        => BuildGoalDescription(runtime, runtime.CurrentStepId);

    internal static string BuildGoalDescription(QuestDirectorRuntimeState runtime, string stepId)
    {
        using var ownership = runtime.Gate.Enter();
        int stepIndex = IndexOfStep(runtime.BoundDefinition, stepId);
        if (stepIndex < 0) return "The current quest step is unavailable.";
        QuestDirectorStep step = runtime.BoundDefinition.Steps[stepIndex];
        string instruction = !string.IsNullOrWhiteSpace(step.Goal)
            ? step.Goal
            : !string.IsNullOrWhiteSpace(step.Description)
                ? step.Description
                : step.Title;
        QuestDirectorCompiledDefinition.Step compiledStep =
            QuestDirectorCompiledDefinition.For(runtime.BoundDefinition).Steps[stepIndex];
        GetGoalProgress(runtime, compiledStep, step.RequiredObjectives, out int current, out int target);
        return $"{instruction} ({current}/{target})";
    }

    internal static bool TryGetGoalProgress(
        QuestDirectorRuntimeState runtime,
        string stepId,
        out int current,
        out int target)
    {
        int stepIndex = IndexOfStep(runtime.BoundDefinition, stepId);
        if (stepIndex < 0)
        {
            current = target = 0;
            return false;
        }

        QuestDirectorStep step = runtime.BoundDefinition.Steps[stepIndex];
        QuestDirectorCompiledDefinition.Step compiledStep =
            QuestDirectorCompiledDefinition.For(runtime.BoundDefinition).Steps[stepIndex];
        GetGoalProgress(runtime, compiledStep, step.RequiredObjectives, out current, out target);
        return true;
    }

    internal static void GetGoalProgress(
        QuestDirectorRuntimeState runtime,
        QuestDirectorCompiledDefinition.Step compiledStep,
        int requiredObjectives,
        out int current,
        out int target)
    {
        if (compiledStep.Required.Length == 1)
        {
            bool isTimer = compiledStep.ObjectivesByType.TryGetValue("timer", out int[] singleTimerIndexes) &&
                singleTimerIndexes.Length == 1;
            target = isTimer ? 1 : compiledStep.Required[0];
            runtime.ObjectiveProgress.TryGetValue(compiledStep.ProgressKeys[0], out current);
            current = isTimer
                ? (current >= compiledStep.Required[0] ? 1 : 0)
                : Math.Min(target, current);
            return;
        }

        // A "hold" step pairs a timer with one counted objective (kill 8 greylags). Players read the
        // goal as that count, so show it rather than "objectives done" (1/2 once the timer ran out).
        if (requiredObjectives >= compiledStep.Required.Length &&
            compiledStep.ObjectivesByType.TryGetValue("timer", out int[] timers) &&
            timers.Length == compiledStep.Required.Length - 1)
        {
            int counted = 0;
            while (Array.IndexOf(timers, counted) >= 0) counted++;
            target = compiledStep.Required[counted];
            runtime.ObjectiveProgress.TryGetValue(compiledStep.ProgressKeys[counted], out current);
            current = Math.Min(target, current);
            return;
        }

        current = 0;
        target = requiredObjectives;
        for (int index = 0; index < compiledStep.Required.Length; index++)
            if (runtime.ObjectiveProgress.TryGetValue(compiledStep.ProgressKeys[index], out int progress) &&
                progress >= compiledStep.Required[index])
                current++;
        current = Math.Min(target, current);
    }

    internal static int IndexOfStep(QuestDirectorDefinition definition, string stepId)
    {
        if (definition?.Steps == null || string.IsNullOrWhiteSpace(stepId)) return -1;
        for (int index = 0; index < definition.Steps.Count; index++)
            if (string.Equals(definition.Steps[index].Id, stepId, StringComparison.OrdinalIgnoreCase)) return index;
        return -1;
    }
}

/// <summary>A transient journal row backed entirely by a Quest Director runtime.</summary>
public sealed class QuestDirectorJournalQuest : PlayerRewardQuestProgress, IQuestInstanceIdentity
{
    private QuestDirectorRuntimeState _runtime;
    private readonly bool _announceAssignment;
    private readonly List<DQRQuestGoal> _rewardWindowGoals = new(1);

    internal QuestDirectorJournalQuest(GamePlayer player, QuestDirectorRuntimeState runtime, bool announceAssignment)
        : this(player, runtime, QuestDirectorOfferService.BuildNativeOffer(player, runtime.BoundDefinition), announceAssignment)
    {
    }

    private QuestDirectorJournalQuest(GamePlayer player, QuestDirectorRuntimeState runtime, RewardQuestTemplate template, bool announceAssignment)
        : base(player, new DbCharacterXRewardQuest
        {
            Character_ID = player?.QuestPlayerID,
            DataQuestID = template.ID,
            DataQuestCode = template.DBDataQuest?.ObjectId,
            Step = 1
        }, template)
    {
        m_questPlayer = player ?? throw new ArgumentNullException(nameof(player));
        _announceAssignment = announceAssignment;
        Bind(runtime);
    }

    public string QuestInstanceIdentity => $"quest-director:{_runtime.QuestId}";
    internal string DirectorQuestId => _runtime.QuestId;
    public override string Name { get => _runtime.BoundDefinition.Name; set { } }
    public string Storyline => string.IsNullOrEmpty(_runtime.BoundDefinition.Storyline) ? null : _runtime.BoundDefinition.Storyline;
    public override int Level { get => Math.Clamp(_runtime.BoundDefinition.MinLevel, 1, 50); set { } }
    public override int Step { get => Math.Max(1, IndexOfCurrentStep() + 1); set { } }
    public override string Story => QuestDirectorJournalService.BuildDescription(_runtime);
    public override string FinishText => QuestDirectorJournalService.BuildDescription(_runtime);
    public override string QuestLogDescription { get => QuestDirectorJournalService.BuildDescription(_runtime); set { } }
    public override bool IsDoingQuest() => QuestDirectorJournalService.IsVisible(_runtime.Status);

    // The player-progress object copies the template's scalar reward fields when it is
    // created. Epic and auto rewards are level-dependent, so do not use that acceptance-time copy
    // for the finish window, BTMap, or the final reward transaction.
    public override long RewardXP => ScalesWithLevel
        ? QuestDirectorRewardCalculator.GetExperience(m_questPlayer, _runtime.BoundDefinition)
        : base.RewardXP;

    public override long EffectiveRewardXP(GamePlayer player) => ScalesWithLevel
        ? QuestDirectorRewardCalculator.GetExperience(player, _runtime.BoundDefinition)
        : base.EffectiveRewardXP(player);

    public override long EffectiveRewardXPForLevel(int playerLevel) => ScalesWithLevel
        ? QuestDirectorRewardCalculator.GetExperienceForLevel(_runtime.BoundDefinition, playerLevel)
        : base.EffectiveRewardXPForLevel(playerLevel);

    public override long EffectiveRewardXPForLevel(int playerLevel, bool capRewardToPlayerLevel) => ScalesWithLevel
        ? QuestDirectorRewardCalculator.GetExperienceForLevel(_runtime.BoundDefinition, playerLevel)
        : base.EffectiveRewardXPForLevel(playerLevel, capRewardToPlayerLevel);

    private bool ScalesWithLevel => QuestDirectorRewardCalculator.ScalesWithPlayerLevel(_runtime?.BoundDefinition);

    public override IReadOnlyList<DQRQuestGoal> RewardWindowGoals
    {
        get
        {
            _rewardWindowGoals.Clear();
            if (CurrentGoal != null) _rewardWindowGoals.Add(CurrentGoal);
            return _rewardWindowGoals;
        }
    }

    internal void Bind(QuestDirectorRuntimeState runtime)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        int activeIndex = Math.Clamp(runtime.CurrentStepIndex, 0, Math.Max(0, Goals.Count - 1));
        QuestDirectorCompiledDefinition compiled = QuestDirectorCompiledDefinition.For(runtime.BoundDefinition);
        for (int index = 0; index < Goals.Count; index++)
        {
            DQRQuestGoal goal = Goals[index];
            goal.IsActive = index == activeIndex;
            int current = 0;
            int target = 1;
            if (index == activeIndex)
            {
                QuestDirectorJournalService.GetGoalProgress(
                    runtime, compiled.Steps[index], runtime.CurrentStep.RequiredObjectives, out current, out target);
                target = Math.Min(short.MaxValue, target);
                current = Math.Min(target, current);
                goal.BTUIStepDescription = QuestDirectorJournalService.BuildGoalDescription(runtime);
            }
            goal.Target = target;
            // This journal projection has no legacy database progress row to save.
            lock (m_DQcustomProperties)
                m_DQcustomProperties[$"step{goal.ID}Current"] = (index < activeIndex ? target : current).ToString();
        }
        CurrentGoal = Goals.Count == 0 ? null : Goals[activeIndex];
    }

    internal void SynchronizeFromDirector(
        QuestDirectorRuntimeState runtime,
        QuestDirectorProgressResult? progress = null)
    {
        Bind(runtime);
        m_questPlayer.Out.SendQuestUpdate(this);
        if (m_questPlayer is not BTPlayer btPlayer)
        {
            m_questPlayer.OnProgressQuestStep(this, CurrentGoal);
            return;
        }

        btPlayer.OnQuestProgressChanged();
        btPlayer.WebSocket?.SendUpdateQuestProgress(this);
        if (!progress.HasValue || btPlayer.WebSocket == null) return;

        QuestDirectorProgressResult result = progress.Value;
        DQRQuestGoal completedGoal = null;
        int completedStepIndex = QuestDirectorJournalService.IndexOfStep(runtime.BoundDefinition, result.PreviousStepId);
        if (completedStepIndex >= 0 && completedStepIndex < Goals.Count)
            completedGoal = Goals[completedStepIndex];
        if (completedGoal == null ||
            !QuestDirectorJournalService.TryGetGoalProgress(runtime, result.PreviousStepId, out int current, out int target))
            return;

        btPlayer.WebSocket.SendFloatingUiEvent(
            DOL.GS.API.Realtime.FloatingUiEventType.QuestStepProgress,
            goalType: (int)completedGoal.Type,
            current: current,
            target: target,
            stepText: completedGoal.BaseDescription,
            stepDisplayText: QuestDirectorJournalService.BuildGoalDescription(runtime, result.PreviousStepId));
    }

    public override bool CheckQuestQualification(GameObject giver, GamePlayer player) => true;
    public override void Notify(DOLEvent gameEvent, object sender, EventArgs args)
    {
        if (gameEvent != GamePlayerEvent.QuestRewardChosen ||
            args is not QuestRewardChosenEventArgs rewardArgs ||
            _runtime.Status != QuestDirectorRuntimeStatus.AwaitingRewardChoice) return;

        PlayerRewardQuestProgress selectedQuest = m_questPlayer.TempProperties
            .GetProperty<PlayerRewardQuestProgress>(QUEST_ID_PROPERTY_KEY);
        // The client answers every quest window with quest id 1, so the server only knows which window
        // was answered from the last one it sent. A later offer window (another NPC, a task rumour)
        // replaces that; then finish this quest if it is the only one waiting for its reward.
        if (selectedQuest?.ID != ID &&
            (selectedQuest != null || !QuestDirectorNpcBehaviorService.IsOnlyAwaitingRewardChoice(m_questPlayer, _runtime))) return;

        // The native client can report a selected final-reward slot even though
        // final rewards are not optional choices. Fixed-reward epics must finish
        // based on the absence of optional rewards, not on CountChosen.
        if (OptionalRewards.Count == 0)
        {
            QuestDirectorNpcBehaviorService.CompleteRewardWithoutChoice(
                m_questPlayer,
                _runtime.QuestId,
                out _);
            return;
        }

        if (rewardArgs.CountChosen != 1 || rewardArgs.ItemsChosen == null ||
            rewardArgs.ItemsChosen.Length == 0 || rewardArgs.ItemsChosen[0] < 0 ||
            rewardArgs.ItemsChosen[0] >= OptionalRewards.Count)
        {
            m_questPlayer.Out.SendMessage(
                LanguageMgr.GetTranslation(m_questPlayer.Client, "RewardQuest.Notify"),
                eChatType.CT_System,
                eChatLoc.CL_ChatWindow);
            QuestDirectorJournalService.OpenRewardWindow(
                m_questPlayer,
                _runtime,
                WorldMgr.GetObjectByIDFromRegion(m_questPlayer.CurrentRegionID, (ushort)rewardArgs.QuestGiverID));
            return;
        }
        int selectedIndex = rewardArgs.ItemsChosen[0];

        QuestDirectorNpcBehaviorService.ChooseReward(
            m_questPlayer,
            _runtime.QuestId,
            OptionalRewards[selectedIndex].Id_nb,
            out string message);
        if (!string.IsNullOrWhiteSpace(message))
            m_questPlayer.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
    }
    public override void SaveIntoDatabase() { }
    public override void DeleteFromDatabase() { }
    public override void OnQuestAssigned(GamePlayer player)
    {
        if (!_announceAssignment) return;
        base.OnQuestAssigned(player);
        player.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
        player.Out.SendMessage("You have acquired the quest: " + Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
        if (player is BTPlayer btPlayer)
            btPlayer.OnDoAction(EPlayerAction.GiveQuest, new GiveQuestEventArgs(ID, null, false));
    }

    public override void AbortQuest()
    {
        if (!QuestDirectorNpcBehaviorService.Abandon(m_questPlayer, _runtime.QuestId, out string message))
            m_questPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }

    internal void CompleteFromDirector()
    {
        CompleteQuestLifecycle();
        if (m_questPlayer is BTPlayer player) player.OnQuestsChanged();
    }

    internal void AbandonFromDirector()
    {
        AbortQuestLifecycle();
        if (m_questPlayer is BTPlayer player) player.OnQuestsChanged();
    }

    private int IndexOfCurrentStep()
    {
        return Math.Max(0, _runtime.CurrentStepIndex);
    }
}
