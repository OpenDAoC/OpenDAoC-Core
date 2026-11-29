using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&lootroll",
        ePrivLevel.Player,
        "Participate in active loot rolls without BTUI, or change lootroll settings.",
        "/lootroll",
        "/lootroll list",
        "/lootroll info",
        "/lootroll window",
        "/lootroll roll [#]",
        "/lootroll need [#]",
        "/lootroll greed [#]",
        "/lootroll pass [#]",
        "/lootroll mode [raid|needgreed|treasurer]",
        "/lootroll timer [seconds]",
        "/lootroll level [#|default]",
        "/lootroll maxrolls [#]",
        "/lootroll utility [#]",
        "/lootroll pause",
        "/lootroll start")]
    public class LootRollCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
                return;

            if (IsSpammingCommand(player, "lootroll", 500))
                return;

            if (args.Length < 2)
            {
                ShowUsage(client);
                return;
            }

            string action = args[1].ToLowerInvariant();
            if (action is "list" or "status")
            {
                ShowActiveRolls(client, player);
                return;
            }

            if (action == "info")
            {
                HandleInfoCommand(client, player);
                return;
            }

            if (action == "window")
            {
                GroupLootRollService.OpenWindowForPlayer(player);
                DisplayMessage(client, "Opening the loot roll window.");
                return;
            }

            if (action == "mode")
            {
                HandleModeCommand(client, player, args);
                return;
            }

            if (action == "timer")
            {
                HandleTimerCommand(client, player, args);
                return;
            }

            if (action == "level")
            {
                HandleLevelCommand(client, player, args);
                return;
            }

            if (action == "maxrolls")
            {
                HandleMaxRollsCommand(client, player, args);
                return;
            }

            if (action == "utility")
            {
                HandleUtilityCommand(client, player, args);
                return;
            }

            if (action == "pause")
            {
                if (GroupLootRollService.TryPauseLootRolls(player, out string pauseError))
                    DisplayMessage(client, "Loot rolls are now paused. Raid drops will be held until you use /lootroll start.");
                else
                    DisplayMessage(client, pauseError);
                return;
            }

            if (action is "start" or "resume" or "unpause")
            {
                if (GroupLootRollService.TryResumeLootRolls(player, out string resumeError))
                    DisplayMessage(client, "Loot rolls resumed. Any held drops have been released for rolling.");
                else
                    DisplayMessage(client, resumeError);
                return;
            }

            string choice = action switch
            {
                "roll" => "Roll",
                "close" => "Close",
                "need" => "Need",
                "greed" => "Greed",
                "pass" => "Pass",
                _ => null
            };

            if (choice == null)
            {
                DisplaySyntax(client);
                return;
            }

            List<LootRollPlayerState> rolls = GroupLootRollService.GetActiveRollsForPlayer(player);
            if (rolls.Count == 0)
            {
                DisplayMessage(client, "You have no active loot rolls.");
                return;
            }

            // Rolls are picked by their fixed number (as /lootroll list shows it), never by position: positions
            // shift as other rolls end, which sent choices to the wrong item.
            LootRollPlayerState selectedRoll = rolls[0];
            if (args.Length >= 3)
            {
                selectedRoll = int.TryParse(args[2], out int number) ? rolls.Find(r => r.number == number) : null;
                if (selectedRoll == null)
                {
                    DisplayMessage(client, $"You have no open loot roll number {args[2]}.");
                    ShowActiveRolls(client, player);
                    return;
                }
            }
            else if (rolls.Count > 1)
            {
                DisplayMessage(client, $"You have {rolls.Count} active loot rolls. Use /lootroll {action} #.");
                ShowActiveRolls(client, player);
                return;
            }

            if (!GroupLootRollService.TrySubmitChoice(player, selectedRoll.rollId, choice, out string error, out LootRollPlayerState state))
            {
                DisplayMessage(client, error ?? "Could not submit loot roll choice.");
                if (state != null)
                    DisplayRoll(client, state);
                return;
            }

            DisplayMessage(client, choice switch
            {
                "Roll" => $"You rolled for {selectedRoll.itemName}.",
                "Need" => $"You chose Need for {selectedRoll.itemName}.",
                "Greed" => $"You chose Greed for {selectedRoll.itemName}.",
                "Pass" => $"You passed on {selectedRoll.itemName}.",
                _ => $"You passed on loot roll for {selectedRoll.itemName}."
            });
        }

        private void HandleInfoCommand(GameClient client, BTPlayer player)
        {
            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

            if (battleGroup == null && player.Group == null)
            {
                DisplayMessage(client, "Loot roll settings are not applicable - you are not in a group or battlegroup.");
                return;
            }

            // The effective getters already enforce battlegroup-over-group precedence, so a battlegroup member
            // sees battlegroup settings even while grouped.
            string scope = battleGroup != null ? "battlegroup" : "group";
            LootRollMode mode = GroupLootRollService.GetEffectiveMode(player);
            int timerSeconds = GroupLootRollService.GetEffectiveTimerSeconds(player);
            int minimumLevel = GroupLootRollService.GetEffectiveMinimumLevel(player);
            int defaultMinimumLevel = GroupLootRollService.GetDefaultMinimumLevel(mode);

            List<string> lines = new()
            {
                $"Loot roll settings ({scope}):",
                $"  Mode: {mode}",
                $"  Roll timer: {timerSeconds} seconds",
                $"  Minimum mob level: {minimumLevel} ({mode} default is {defaultMinimumLevel})"
            };

            if (mode == LootRollMode.Raid)
            {
                lines.Add($"  Max rolls per {timerSeconds}s quota window: {GroupLootRollService.GetEffectiveMaxRolls(player)}");
                lines.Add($"  Minimum item utility: {GroupLootRollService.GetEffectiveMinUtility(player)} (default {GroupLootRollService.MinimumUtility})");

                if (GroupLootRollService.GetEffectiveIsPaused(player))
                    lines.Add($"  Paused: yes ({GroupLootRollService.GetEffectivePausedCount(player)} drop(s) held) - use /lootroll start to resume.");
                else
                    lines.Add("  Paused: no");
            }

            foreach (string line in lines)
                client.Out.SendMessage(line, eChatType.CT_Group, eChatLoc.CL_ChatWindow);
        }

        private void HandleModeCommand(GameClient client, BTPlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current loot roll mode: {GroupLootRollService.GetEffectiveMode(player)}. Use /lootroll mode <raid|needgreed|treasurer> to change.");
                return;
            }

            if (!GroupLootRollService.TryParseMode(args[2], out LootRollMode mode))
            {
                DisplayMessage(client, "Choose raid, needgreed, or treasurer.");
                return;
            }

            if (!GroupLootRollService.TrySetMode(player, mode, out string error))
                DisplayMessage(client, error);
        }

        private void HandleTimerCommand(GameClient client, BTPlayer player, string[] args)
        {
            int minSeconds = GroupLootRollService.DecisionSeconds;
            int maxSeconds = GroupLootRollService.MaxDecisionSeconds;

            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current loot roll timer: {GroupLootRollService.GetEffectiveTimerSeconds(player)} seconds. Use /lootroll timer <{minSeconds}-{maxSeconds}> to change.");
                return;
            }

            if (!int.TryParse(args[2], out int seconds))
            {
                DisplayMessage(client, $"Choose a loot roll timer between {minSeconds} and {maxSeconds} seconds.");
                return;
            }

            if (!GroupLootRollService.TrySetTimerSeconds(player, seconds, out string error))
                DisplayMessage(client, error);
        }

        private void HandleLevelCommand(GameClient client, BTPlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                LootRollMode currentMode = GroupLootRollService.GetEffectiveMode(player);
                DisplayMessage(client, $"Current minimum mob level for loot rolls: {GroupLootRollService.GetEffectiveMinimumLevel(player)} ({currentMode} default is {GroupLootRollService.GetDefaultMinimumLevel(currentMode)}). Use /lootroll level <0-{GroupLootRollService.MaxMinimumLevel}> or /lootroll level default.");
                return;
            }

            // "default" clears the override so the level follows whichever mode is active.
            bool clearOverride = string.Equals(args[2], "default", StringComparison.OrdinalIgnoreCase);
            int level = 0;

            if (!clearOverride && !int.TryParse(args[2], out level))
            {
                DisplayMessage(client, $"Choose a minimum mob level between 0 and {GroupLootRollService.MaxMinimumLevel}, or 'default'.");
                return;
            }

            if (!GroupLootRollService.TrySetMinimumLevel(player, clearOverride ? null : level, out string error))
                DisplayMessage(client, error);
        }

        private void HandleMaxRollsCommand(GameClient client, BTPlayer player, string[] args)
        {
            int minRolls = GroupLootRollService.MinRollsPerCooldownWindow;
            int maxRolls = GroupLootRollService.MaxRollsPerCooldownWindow;

            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current max rolls per {GroupLootRollService.GetEffectiveTimerSeconds(player)}s quota window: {GroupLootRollService.GetEffectiveMaxRolls(player)}. Use /lootroll maxrolls <{minRolls}-{maxRolls}> to change.");
                return;
            }

            if (!int.TryParse(args[2], out int rolls))
            {
                DisplayMessage(client, $"Choose a max roll count between {minRolls} and {maxRolls}.");
                return;
            }

            if (!GroupLootRollService.TrySetMaxRolls(player, rolls, out string error))
                DisplayMessage(client, error);
        }

        private void HandleUtilityCommand(GameClient client, BTPlayer player, string[] args)
        {
            int minUtility = GroupLootRollService.MinLootRollUtility;
            int maxUtility = GroupLootRollService.MaxLootRollUtility;

            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current minimum item utility for Raid loot rolls: {GroupLootRollService.GetEffectiveMinUtility(player)} (default {GroupLootRollService.MinimumUtility}). Use /lootroll utility <{minUtility}-{maxUtility}> to change.");
                return;
            }

            if (!int.TryParse(args[2], out int utility))
            {
                DisplayMessage(client, $"Choose a minimum roll utility between {minUtility} and {maxUtility}.");
                return;
            }

            if (!GroupLootRollService.TrySetMinUtility(player, utility, out string error))
                DisplayMessage(client, error);
        }

        private static void ShowUsage(GameClient client)
        {
            int minSeconds = GroupLootRollService.DecisionSeconds;
            int maxSeconds = GroupLootRollService.MaxDecisionSeconds;

            string[] lines =
            {
                "Loot roll commands (use these when the BTUI window is unavailable):",
                "/lootroll list - Show your active loot rolls.",
                "/lootroll info - Show your group's or battlegroup's loot roll settings.",
                "/lootroll window - Open the loot roll window even with no active rolls.",
                "Raid mode:",
                "  /lootroll roll [#] - Roll for an item.",
                "  /lootroll pass [#] - Decline (do not roll).",
                "Need/Greed mode:",
                "  /lootroll need [#] - Roll with priority; Need beats Greed.",
                "  /lootroll greed [#] - Roll only if no one needs it.",
                "  /lootroll pass [#] - Decline (do not roll).",
                "The [#] is optional when you have a single active roll; otherwise use the number shown in /lootroll list.",
                "Group/battlegroup leaders only:",
                "  /lootroll mode [raid|needgreed|treasurer] - View or set the loot roll mode.",
                "    treasurer - No loot rolls; loot goes to the battlegroup treasurer if set, otherwise autosplit.",
                $"  /lootroll timer [seconds] - View or set the roll timer ({minSeconds}-{maxSeconds}s).",
                "  /lootroll level [#|default] - View or set the minimum mob level whose loot is rolled for.",
                $"    Defaults: Raid {GroupLootRollService.RaidDefaultMinimumLevel}, Need/Greed {GroupLootRollService.NeedGreedDefaultMinimumLevel}.",
                $"  /lootroll maxrolls [#] - View or set Raid rolls allowed per quota window ({GroupLootRollService.MinRollsPerCooldownWindow}-{GroupLootRollService.MaxRollsPerCooldownWindow}, default {GroupLootRollService.RollsPerCooldownWindow}).",
                "    The quota window length always matches the roll timer above.",
                $"  /lootroll utility [#] - View or set the minimum item utility a Raid drop needs to be rolled for ({GroupLootRollService.MinLootRollUtility}-{GroupLootRollService.MaxLootRollUtility}, default {GroupLootRollService.MinimumUtility}).",
                "  /lootroll pause - (Raid mode) Hold Raid drops instead of rolling for them.",
                "  /lootroll start - Resume loot rolls and release any held drops for rolling."
            };

            foreach (string line in lines)
                client.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ShowActiveRolls(GameClient client, BTPlayer player)
        {
            List<LootRollPlayerState> rolls = GroupLootRollService.GetActiveRollsForPlayer(player);
            if (rolls.Count == 0)
            {
                client.Out.SendMessage("You have no active loot rolls.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage("Active loot rolls:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            foreach (LootRollPlayerState roll in rolls)
                DisplayRoll(client, roll);

            // Rolls keep the mode they started with, so a mode change can leave both kinds open at once.
            if (rolls.Exists(IsNeedGreed))
                client.Out.SendMessage("Need/Greed rolls: use /lootroll need [#], /lootroll greed [#], or /lootroll pass [#].", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (!rolls.TrueForAll(IsNeedGreed))
                client.Out.SendMessage("Raid rolls: use /lootroll roll [#] or /lootroll pass [#].", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void DisplayRoll(GameClient client, LootRollPlayerState roll)
        {
            int secondsRemaining = Math.Max(0, (int)Math.Ceiling((roll.endsAtUtc - DateTime.UtcNow).TotalSeconds));

            string details;
            if (IsNeedGreed(roll))
            {
                details = $"choice {roll.choice}";
            }
            else
            {
                int cooldownRemaining = Math.Max(0, (int)Math.Ceiling((roll.cooldownUntilUtc - DateTime.UtcNow).TotalSeconds));
                int rollBonus = Math.Max(0, roll.pityBonus) * GroupLootRollService.PityBonusPerPoint;
                string cooldownText = cooldownRemaining > 0 ? $", cooldown {cooldownRemaining}s" : string.Empty;
                details = $"choice {roll.choice}, pity +{rollBonus}{cooldownText}";
            }

            client.Out.SendMessage(
                $"{roll.number}. {roll.itemName} [{roll.mode}] - {secondsRemaining}s left, {details}",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static bool IsNeedGreed(LootRollPlayerState roll)
        {
            return string.Equals(roll.mode, nameof(LootRollMode.NeedGreed), StringComparison.OrdinalIgnoreCase);
        }
    }
}
