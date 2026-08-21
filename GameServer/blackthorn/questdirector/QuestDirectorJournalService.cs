using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DOL.Events;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// Projects the canonical Quest Director runtime into the native DAoC quest
/// journal. The projection owns no persistence or progression state.
/// </summary>
public static class QuestDirectorJournalService
{
    private static readonly ConditionalWeakTable<GamePlayer, Dictionary<string, QuestDirectorJournalQuest>> Entries = new();

    public static void Attach(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null || !IsVisible(runtime.Status)) return;
        Dictionary<string, QuestDirectorJournalQuest> entries = Entries.GetOrCreateValue(player);
        lock (entries)
        {
            if (entries.TryGetValue(runtime.QuestId, out QuestDirectorJournalQuest existing))
            {
                existing.Bind(runtime);
                player.Out.SendQuestUpdate(existing);
                return;
            }
            QuestDirectorJournalQuest entry = new(player, runtime);
            if (player.AddQuest(entry)) entries[runtime.QuestId] = entry;
            else
                player.Out.SendMessage(
                    $"{runtime.BoundDefinition.Name} is active, but your quest journal is full. Use /directorquest {runtime.QuestId} to view it.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
        }
    }

    public static void Refresh(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        if (player == null || runtime == null) return;
        if (!IsVisible(runtime.Status))
        {
            Detach(player, runtime.QuestId);
            return;
        }
        Dictionary<string, QuestDirectorJournalQuest> entries = Entries.GetOrCreateValue(player);
        lock (entries)
        {
            if (!entries.TryGetValue(runtime.QuestId, out QuestDirectorJournalQuest entry))
            {
                Attach(player, runtime);
                return;
            }
            entry.Bind(runtime);
            player.Out.SendQuestUpdate(entry);
        }
    }

    public static void Detach(GamePlayer player, string questId)
    {
        if (player == null || string.IsNullOrWhiteSpace(questId) || !Entries.TryGetValue(player, out Dictionary<string, QuestDirectorJournalQuest> entries)) return;
        lock (entries)
            if (entries.Remove(questId, out QuestDirectorJournalQuest entry)) player.RemoveQuest(entry, notifyPlayer: true);
    }

    public static bool IsVisible(QuestDirectorRuntimeStatus status) =>
        status is QuestDirectorRuntimeStatus.Active or QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending;

    public static string BuildDescription(QuestDirectorRuntimeState runtime)
    {
        if (runtime.Status == QuestDirectorRuntimeStatus.AwaitingRewardChoice)
            return $"Choose one completion reward with /questreward {runtime.QuestId} <item id>.";
        if (runtime.Status == QuestDirectorRuntimeStatus.RewardsPending)
            return "Your completion rewards are being delivered.";
        QuestDirectorStep step = runtime.CurrentStep;
        if (step == null) return "The current quest step is unavailable.";
        string instruction = string.IsNullOrWhiteSpace(step.Description) ? step.Title : step.Description;
        string status = runtime.GetPlayerStatusText();
        int firstLine = status.IndexOf('\n');
        int objectives = firstLine < 0 ? -1 : status.IndexOf('\n', firstLine + 1);
        string progress = objectives < 0 ? string.Empty : status[(objectives + 1)..].Trim();
        return string.IsNullOrWhiteSpace(progress) ? instruction : $"{instruction} {progress}";
    }
}

/// <summary>A transient journal row backed entirely by a Quest Director runtime.</summary>
public sealed class QuestDirectorJournalQuest : AbstractQuest, IQuestInstanceIdentity
{
    private QuestDirectorRuntimeState _runtime;

    internal QuestDirectorJournalQuest(GamePlayer player, QuestDirectorRuntimeState runtime)
    {
        m_questPlayer = player ?? throw new ArgumentNullException(nameof(player));
        Bind(runtime);
    }

    public string QuestInstanceIdentity => $"quest-director:{_runtime.QuestId}";
    public override string Name { get => _runtime.BoundDefinition.Name; set { } }
    public override int Level { get => Math.Clamp(_runtime.BoundDefinition.MinLevel, 1, 50); set { } }
    public override int Step { get => Math.Max(1, IndexOfCurrentStep() + 1); set { } }
    public override string QuestLogDescription { get => QuestDirectorJournalService.BuildDescription(_runtime); set { } }
    public override bool IsDoingQuest() => QuestDirectorJournalService.IsVisible(_runtime.Status);

    internal void Bind(QuestDirectorRuntimeState runtime) =>
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));

    public override bool CheckQuestQualification(GameObject giver, GamePlayer player) => true;
    public override void Notify(DOLEvent gameEvent, object sender, EventArgs args) { }
    public override void SaveIntoDatabase() { }
    public override void DeleteFromDatabase() { }
    public override void OnQuestAssigned(GamePlayer player) { }

    public override void AbortQuest()
    {
        if (!QuestDirectorNpcBehaviorService.Abandon(m_questPlayer, _runtime.QuestId, out string message))
            m_questPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }

    private int IndexOfCurrentStep()
    {
        IReadOnlyList<QuestDirectorStep> steps = _runtime.BoundDefinition.Steps;
        for (int i = 0; i < steps.Count; i++)
            if (string.Equals(steps[i].Id, _runtime.CurrentStepId, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }
}
