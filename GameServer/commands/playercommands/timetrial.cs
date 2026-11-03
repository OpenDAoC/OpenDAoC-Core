using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&timetrial",
        ePrivLevel.Player,
        "/timetrial",
        "/timetrial start",
        "/timetrial types",
        "/timetrial leaderboard",
        "/timetrial finish",
        "/timetrial leave",
        "/timetrial return - go back into your running trial (e.g. after going linkdead)",
        "/timetrial kill (GM only)",
        "/timetrial jump (GM only)")]
    public class TimeTrialCommandHandler : ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null)
                return;

            if (args.Length <= 1)
            {
                ShowCurrent(player);
                return;
            }

            string subCommand = args[1];
            if (subCommand.Equals("types", StringComparison.OrdinalIgnoreCase))
            {
                player.Out.SendMessage("Trial types: clear (kill_all_mobs), timed kills (kill_count), and escalating waves (wave_survival). Use /timetrial to see available trials.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }
            if (subCommand.Equals("start", StringComparison.OrdinalIgnoreCase))
            {
                if (!TimeTrialService.Instance.TryStartSelectedTrial(player, args.Length > 2 ? args[2] : null, out string message))
                    player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                return;
            }

            if (subCommand.Equals("return", StringComparison.OrdinalIgnoreCase))
            {
                bool returned = TimeTrialService.Instance.TryReturnToTrial(player, out string message);
                player.Out.SendMessage(message, returned ? eChatType.CT_Important : eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (subCommand.Equals("leaderboard", StringComparison.OrdinalIgnoreCase)
                || subCommand.Equals("lb", StringComparison.OrdinalIgnoreCase))
            {
                ShowLeaderboard(player, args.Length > 2 ? args[2] : null);
                return;
            }

            if (subCommand.Equals("leave", StringComparison.OrdinalIgnoreCase))
            {
                TimeTrialService.Instance.TryLeaveTrial(player, out string message);
                player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (subCommand.Equals("finish", StringComparison.OrdinalIgnoreCase))
            {
                if (!TimeTrialService.Instance.TryFinishWithPenalty(player, out string message))
                    player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                else
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                return;
            }

            if (subCommand.Equals("kill", StringComparison.OrdinalIgnoreCase)
                || subCommand.Equals("jump", StringComparison.OrdinalIgnoreCase))
            {
                if (client.Account == null || client.Account.PrivLevel < (uint)ePrivLevel.GM)
                {
                    player.Out.SendMessage("This Time Trial command is GM-only.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (subCommand.Equals("kill", StringComparison.OrdinalIgnoreCase))
                    TimeTrialService.Instance.QueueGmKill(player);
                else
                    TimeTrialService.Instance.QueueGmJump(player);
                return;
            }

            player.Out.SendMessage("Usage: /timetrial types, /timetrial start, /timetrial leaderboard, /timetrial finish, or /timetrial leave"
                + (client.Account != null && client.Account.PrivLevel >= (uint)ePrivLevel.GM ? "; GM: /timetrial kill, /timetrial jump" : string.Empty),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ShowCurrent(GamePlayer player)
        {
            TimeTrialDefinition definition = TimeTrialService.Instance.GetCurrentTrial(player.Realm);
            if (definition == null)
            {
                player.Out.SendMessage("There is no Time Trial currently available for your realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            foreach (TimeTrialDefinition available in TimeTrialService.Instance.GetCurrentTrials(player.Realm))
                player.Out.SendMessage($"{available.DefinitionId}: {available.DisplayName} [{available.ObjectiveType}] | {available.Rules.MinPlayers}-{available.Rules.MaxPlayers} players | {available.Rules.Describe(available.ObjectiveType)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Current Time Trial: {definition.DisplayName}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Schedule (UTC): {FormatSchedule(definition)} | Objective: {definition.ObjectiveType} | Mob level bonus: +{definition.Rules.MobLevelBonus} | Melee cleave: {definition.MeleeCleaveRadius}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Use /timetrial start [definitionId] to begin.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ShowLeaderboard(GamePlayer player, string definitionId)
        {
            TimeTrialDefinition definition = TimeTrialService.Instance.GetCurrentTrial(player.Realm);
            if (!string.IsNullOrWhiteSpace(definitionId))
            {
                definition = null;
                foreach (TimeTrialDefinition available in TimeTrialService.Instance.GetCurrentTrials(player.Realm))
                    if (available.DefinitionId.Equals(definitionId, StringComparison.OrdinalIgnoreCase))
                        definition = available;
            }
            if (definition == null)
            {
                player.Out.SendMessage("There is no Time Trial currently available for your realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            IReadOnlyList<TimeTrialLeaderboardEntry> entries = TimeTrialService.Instance.GetLeaderboard(definition.DefinitionId, 10);

            player.Out.SendMessage($"Time Trial Leaderboard: {definition.DisplayName}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            if (entries.Count <= 0)
            {
                player.Out.SendMessage("No completed runs yet.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            foreach (TimeTrialLeaderboardEntry entry in entries)
                player.Out.SendMessage($"{entry.Rank}. {entry.LeaderName} ({entry.GroupSize}{(entry.BotCount > 0 ? $", {entry.BotCount} bots" : "")}) [{string.Join(", ", entry.ParticipantNames)}] - {entry.Duration} | {entry.KilledMobs} kills"
                    + (entry.ObjectiveType == "wave_survival" ? $" | {entry.WavesCompleted} waves cleared" : string.Empty)
                    + (entry.ForfeitedMobs > 0 ? $" | {entry.ForfeitedMobs} forfeited (+{TimeTrialService.FormatDuration(TimeSpan.FromMilliseconds(entry.PenaltyMilliseconds))})" : string.Empty), eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static string FormatSchedule(TimeTrialDefinition definition)
        {
            string start = definition.StartsAtUtc == DateTime.MinValue ? "any time" : definition.StartsAtUtc.ToString("yyyy-MM-dd HH:mm");
            string end = definition.EndsAtUtc == DateTime.MinValue ? "until disabled" : definition.EndsAtUtc.ToString("yyyy-MM-dd HH:mm");
            return $"{start} to {end}";
        }
    }
}
