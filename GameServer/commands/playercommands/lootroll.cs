using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&lootroll",
        ePrivLevel.Player,
        "Participate in active loot rolls without BTUI.",
        "/lootroll",
        "/lootroll list",
        "/lootroll roll [#]",
        "/lootroll need [#]",
        "/lootroll greed [#]",
        "/lootroll pass [#]",
        "/lootroll mode [raid|needgreed]",
        "/lootroll timer [seconds]")]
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

            int selectedIndex = 0;
            if (args.Length >= 3)
            {
                if (!int.TryParse(args[2], out int parsedIndex) || parsedIndex < 1 || parsedIndex > rolls.Count)
                {
                    DisplayMessage(client, $"Choose a loot roll number from 1 to {rolls.Count}.");
                    ShowActiveRolls(client, player);
                    return;
                }

                selectedIndex = parsedIndex - 1;
            }
            else if (rolls.Count > 1)
            {
                DisplayMessage(client, $"You have {rolls.Count} active loot rolls. Use /lootroll {action} #.");
                ShowActiveRolls(client, player);
                return;
            }

            LootRollPlayerState selectedRoll = rolls[selectedIndex];
            if (!GroupLootRollService.TrySubmitChoice(player, selectedRoll.rollId, choice, out string error, out LootRollPlayerState state))
            {
                DisplayMessage(client, error ?? "Could not submit loot roll choice.");
                if (state != null)
                    DisplayRoll(client, selectedIndex + 1, state);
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

        private void HandleModeCommand(GameClient client, BTPlayer player, string[] args)
        {
            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current loot roll mode: {GroupLootRollService.GetEffectiveMode(player)}. Use /lootroll mode <raid|needgreed> to change.");
                return;
            }

            if (!TryParseMode(args[2], out LootRollMode mode))
            {
                DisplayMessage(client, "Choose raid or needgreed.");
                return;
            }

            if (battleGroup != null)
            {
                if (!battleGroup.IsBGLeader(player))
                {
                    DisplayMessage(client, "Only the battlegroup leader can change the loot roll mode.");
                    return;
                }

                battleGroup.LootRollMode = mode;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the loot roll mode to {mode}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Group != null)
            {
                if (player.Group.Leader != player)
                {
                    DisplayMessage(client, "Only the group leader can change the loot roll mode.");
                    return;
                }

                player.Group.LootRollMode = mode;
                player.Group.SendMessageToGroupMembers($"{player.Name} set the loot roll mode to {mode}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DisplayMessage(client, "You must be in a group or battlegroup to set the loot roll mode.");
        }

        private void HandleTimerCommand(GameClient client, BTPlayer player, string[] args)
        {
            BattleGroup battleGroup = player.TempProperties.GetProperty<BattleGroup>(BattleGroup.BATTLEGROUP_PROPERTY);

            int minSeconds = GroupLootRollService.DecisionSeconds;
            int maxSeconds = GroupLootRollService.MaxDecisionSeconds;

            if (args.Length < 3)
            {
                DisplayMessage(client, $"Current loot roll timer: {GroupLootRollService.GetEffectiveTimerSeconds(player)} seconds. Use /lootroll timer <{minSeconds}-{maxSeconds}> to change.");
                return;
            }

            if (!int.TryParse(args[2], out int seconds) || seconds < minSeconds || seconds > maxSeconds)
            {
                DisplayMessage(client, $"Choose a loot roll timer between {minSeconds} and {maxSeconds} seconds.");
                return;
            }

            if (battleGroup != null)
            {
                if (!battleGroup.IsBGLeader(player))
                {
                    DisplayMessage(client, "Only the battlegroup leader can change the loot roll timer.");
                    return;
                }

                battleGroup.LootRollTimerSeconds = seconds;
                battleGroup.SendMessageToBattleGroupMembers($"{player.Name} set the loot roll timer to {seconds} seconds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.Group != null)
            {
                if (player.Group.Leader != player)
                {
                    DisplayMessage(client, "Only the group leader can change the loot roll timer.");
                    return;
                }

                player.Group.LootRollTimerSeconds = seconds;
                player.Group.SendMessageToGroupMembers($"{player.Name} set the loot roll timer to {seconds} seconds.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DisplayMessage(client, "You must be in a group or battlegroup to set the loot roll timer.");
        }

        private static bool TryParseMode(string value, out LootRollMode mode)
        {
            switch (value.ToLowerInvariant())
            {
                case "raid":
                    mode = LootRollMode.Raid;
                    return true;
                case "needgreed":
                case "need-greed":
                case "ng":
                    mode = LootRollMode.NeedGreed;
                    return true;
                default:
                    mode = LootRollMode.Raid;
                    return false;
            }
        }

        private static void ShowUsage(GameClient client)
        {
            int minSeconds = GroupLootRollService.DecisionSeconds;
            int maxSeconds = GroupLootRollService.MaxDecisionSeconds;

            string[] lines =
            {
                "Loot roll commands (use these when the BTUI window is unavailable):",
                "/lootroll list - Show your active loot rolls.",
                "Raid mode:",
                "  /lootroll roll [#] - Roll for an item.",
                "  /lootroll pass [#] - Decline (do not roll).",
                "Need/Greed mode:",
                "  /lootroll need [#] - Roll with priority; Need beats Greed.",
                "  /lootroll greed [#] - Roll only if no one needs it.",
                "  /lootroll pass [#] - Decline (do not roll).",
                "The [#] is optional when you have a single active roll; otherwise use the number shown in /lootroll list.",
                "Group/battlegroup leaders only:",
                "  /lootroll mode [raid|needgreed] - View or set the loot roll mode.",
                $"  /lootroll timer [seconds] - View or set the roll timer ({minSeconds}-{maxSeconds}s)."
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
            for (int i = 0; i < rolls.Count; i++)
                DisplayRoll(client, i + 1, rolls[i]);

            bool needGreed = rolls.Count > 0 && IsNeedGreed(rolls[0]);
            client.Out.SendMessage(needGreed
                ? "Use /lootroll need [#], /lootroll greed [#], or /lootroll pass [#]."
                : "Use /lootroll roll [#] or /lootroll close [#].", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void DisplayRoll(GameClient client, int index, LootRollPlayerState roll)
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
                $"{index}. {roll.itemName} [{roll.mode}] - {secondsRemaining}s left, {details}",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static bool IsNeedGreed(LootRollPlayerState roll)
        {
            return string.Equals(roll.mode, nameof(LootRollMode.NeedGreed), StringComparison.OrdinalIgnoreCase);
        }
    }
}
