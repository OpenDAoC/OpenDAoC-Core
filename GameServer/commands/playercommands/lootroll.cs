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
        "/lootroll close [#]")]
    public class LootRollCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
                return;

            if (IsSpammingCommand(player, "lootroll", 500))
                return;

            string action = args.Length >= 2 ? args[1].ToLowerInvariant() : "list";
            if (action is "list" or "status")
            {
                ShowActiveRolls(client, player);
                return;
            }

            if (action is not ("roll" or "close"))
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
            string choice = action == "roll" ? "Roll" : "Close";
            if (!GroupLootRollService.TrySubmitChoice(player, selectedRoll.rollId, choice, out string error, out LootRollPlayerState state))
            {
                DisplayMessage(client, error ?? "Could not submit loot roll choice.");
                if (state != null)
                    DisplayRoll(client, selectedIndex + 1, state);
                return;
            }

            DisplayMessage(client, choice == "Roll"
                ? $"You rolled for {selectedRoll.itemName}."
                : $"You closed the loot roll for {selectedRoll.itemName}.");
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

            client.Out.SendMessage("Use /lootroll roll [#] or /lootroll close [#].", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void DisplayRoll(GameClient client, int index, LootRollPlayerState roll)
        {
            int secondsRemaining = Math.Max(0, (int)Math.Ceiling((roll.endsAtUtc - DateTime.UtcNow).TotalSeconds));
            int cooldownRemaining = Math.Max(0, (int)Math.Ceiling((roll.cooldownUntilUtc - DateTime.UtcNow).TotalSeconds));
            int rollBonus = Math.Max(0, roll.pityBonus) * GroupLootRollService.PityBonusPerPoint;
            string cooldownText = cooldownRemaining > 0 ? $", cooldown {cooldownRemaining}s" : string.Empty;

            client.Out.SendMessage(
                $"{index}. {roll.itemName} - {secondsRemaining}s left, choice {roll.choice}, pity +{rollBonus}{cooldownText}",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }
    }
}
