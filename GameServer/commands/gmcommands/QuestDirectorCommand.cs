using Blackthorn.GS.QuestDirector;
using System.Collections.Generic;

namespace DOL.GS.Commands;

[Cmd("&questdirector", ePrivLevel.GM, "Validates, reloads, and tests XML Quest Director quests.", "/questdirector reload", "/questdirector validate", "/questdirector status", "/questdirector errors", "/questdirector start <questId>", "/questdirector step <questId> <stepId>", "/questdirector stop <questId>", "/questdirector rewards <questId> - show how the reward calculator prices a quest")]
public sealed class QuestDirectorCommandHandler : AbstractCommandHandler, ICommandHandler
{
    private const int MaxReloadMessageLength = 1500;

    public void OnCommand(GameClient client, string[] args)
    {
        if (client == null || !client.IsPlaying) return;
        if (args.Length == 2 && args[1].Equals("reload", System.StringComparison.OrdinalIgnoreCase)) { QuestDirectorRegistry.Reload(null, true, out string m); DisplayMessages(client, m); return; }
        if (args.Length == 2 && args[1].Equals("validate", System.StringComparison.OrdinalIgnoreCase)) { QuestDirectorRegistry.Validate(null, out string m); DisplayMessages(client, m); return; }
        if (args.Length == 2 && args[1].Equals("status", System.StringComparison.OrdinalIgnoreCase)) { DisplayMessages(client, $"Quest Director: {QuestDirectorRegistry.Count} definition(s), path '{QuestDirectorRegistry.DirectoryPath}', last success {QuestDirectorRegistry.LastSuccessfulReload?.ToString("O") ?? "never"}. {QuestDirectorRegistry.LastDiagnostic}"); return; }
        if (args.Length == 2 && args[1].Equals("errors", System.StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<QuestDirectorLoadIssue> issues = QuestDirectorRegistry.Issues;
            if (issues.Count == 0) { DisplayMessage(client, "Quest Director has no rejected quest definitions."); return; }
            for (int index = 0; index < issues.Count; index++)
            {
                QuestDirectorLoadIssue issue = issues[index];
                string id = string.IsNullOrWhiteSpace(issue.QuestId) ? System.IO.Path.GetFileName(issue.SourceFile) : issue.QuestId;
                string message = $"[{index + 1}/{issues.Count}] {id}: {issue.FailureReason} ({issue.SourceFile})";
                if (message.Length > MaxReloadMessageLength) message = message[..MaxReloadMessageLength];
                DisplayMessage(client, message);
            }
            return;
        }
        if (args.Length == 3 && args[1].Equals("start", System.StringComparison.OrdinalIgnoreCase))
        {
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(client.Player, args[2], out _)) { DisplayMessage(client, $"Quest '{args[2]}' is already active for you."); return; }
            try { QuestDirectorRuntimeState runtime = QuestDirectorRegistry.CreateRuntime(args[2], client.Player); DisplayMessage(client, $"Started Quest Director '{args[2]}' on step '{runtime.CurrentStepId}'. Embedded NPC behavior is active for this player."); }
            catch (System.Exception ex) { DisplayMessage(client, ex.Message); }
            return;
        }
        if (args.Length == 4 && args[1].Equals("step", System.StringComparison.OrdinalIgnoreCase))
        {
            QuestDirectorNpcBehaviorService.FlushEvents(client.Player);
            if (!QuestDirectorNpcBehaviorService.TryGetRuntime(client.Player, args[2], out QuestDirectorRuntimeState runtime)) { DisplayMessage(client, $"Quest '{args[2]}' is not active for you."); return; }
            DisplayMessage(client, runtime.TrySetCurrentStep(args[3]) ? $"Moved '{args[2]}' to step '{runtime.CurrentStepId}'." : $"Step '{args[3]}' was not found."); return;
        }
        if (args.Length == 3 && args[1].Equals("rewards", System.StringComparison.OrdinalIgnoreCase))
        {
            if (!QuestDirectorRegistry.TryGet(args[2], out var quest)) { DisplayMessage(client, $"Unknown Quest Director '{args[2]}'."); return; }
            var result = QuestDirectorRewardCalculator.Calculate(quest);
            string kind = QuestDirectorRewardCalculator.UsesEpicExperience(quest) ? " (epic xp, scales with player level)" : QuestDirectorRewardCalculator.UsesAutoExperience(quest) ? $" (auto, priced at the player's level up to {System.Math.Min(50, quest.MinLevel + QuestDirectorRewardCalculator.AutoLevelWindow)})" : quest.Rewards.AutoExperience || quest.Rewards.AutoMoney ? " (auto)" : "";
            DisplayMessages(client, $"Rewards now: {quest.Rewards.Experience:N0} xp, {quest.Rewards.Money} copper{kind}. Calculator:");
            foreach (string line in result.Lines) DisplayMessage(client, "  " + line);
            return;
        }
        if (args.Length == 3 && args[1].Equals("stop", System.StringComparison.OrdinalIgnoreCase)) { DisplayMessage(client, QuestDirectorNpcBehaviorService.Detach(client.Player, args[2]) ? $"Stopped Quest Director '{args[2]}'." : $"Quest '{args[2]}' is not active for you."); return; }
        DisplaySyntax(client);
    }

    private void DisplayMessages(GameClient client, string result)
    {
        foreach (string message in SplitResult(result)) DisplayMessage(client, message);
    }

    internal static IEnumerable<string> SplitResult(string result)
    {
        if (string.IsNullOrEmpty(result)) yield break;
        string[] parts = result.Split(" | ", System.StringSplitOptions.None);
        foreach (string part in parts)
            for (int offset = 0; offset < part.Length; offset += MaxReloadMessageLength)
                yield return part.Substring(offset, System.Math.Min(MaxReloadMessageLength, part.Length - offset));
    }
}
