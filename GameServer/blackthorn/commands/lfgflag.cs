using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&lfgflag",
        new[] { "&btlfg" },
        ePrivLevel.Player,
        "Flag yourself as looking for a group without opening the Launcher window",
        "/lfgflag - Show your current LFG status",
        "/lfgflag on [note] - Flag this character as LFG, with an optional note",
        "/lfgflag off - Remove the LFG flag from this character")]
    public class LFGFlagCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
                return;

            if (IsSpammingCommand(player, "lfgflag", 2000))
                return;

            string accountName = client.Account?.Name;
            if (string.IsNullOrEmpty(accountName))
                return;

            if (args.Length < 2)
            {
                ShowStatus(player, accountName);
                return;
            }

            if (args[1].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                string note = args.Length > 2 ? string.Join(" ", args, 2, args.Length - 2) : null;
                FlagOn(player, accountName, note);
                return;
            }

            if (args[1].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                FlagOff(player, accountName);
                return;
            }

            DisplaySyntax(client);
        }

        private static void ShowStatus(BTPlayer player, string accountName)
        {
            GroupWindowDto window = LiveGroupFinderService.Instance.BuildWindow(accountName, player);
            GroupWindowCharacterDto self = window?.currentPlayer;

            if (self == null)
            {
                SendMessage(player, "Could not read your LFG status.");
                return;
            }

            if (self.isFlaggedLfg)
            {
                SendMessage(player, string.IsNullOrEmpty(self.lfgNote)
                    ? "You are flagged as looking for a group."
                    : $"You are flagged as looking for a group. Note: {self.lfgNote}");
            }
            else if (!self.canFlagLfg)
            {
                SendMessage(player, string.IsNullOrEmpty(self.lfgUnavailableReason)
                    ? "You cannot be flagged as looking for a group right now."
                    : self.lfgUnavailableReason);
            }
            else
            {
                SendMessage(player, "You are not flagged as looking for a group. Use /lfgflag on to flag yourself.");
            }

            int otherFlagged = CountOtherFlaggedCharacters(window, self.characterId);
            if (otherFlagged > 0)
                SendMessage(player, $"You also have {otherFlagged} other character(s) on this account flagged as LFG.");

            if (window.lfgCandidates.Count > 0)
                SendMessage(player, $"There are {window.lfgCandidates.Count} player(s) currently flagged as LFG in your realm.");
        }

        private static void FlagOn(BTPlayer player, string accountName, string note)
        {
            GroupWindowDto current = LiveGroupFinderService.Instance.BuildWindow(accountName, player);
            List<string> characterIds = new();
            Dictionary<string, string> notesByCharacterId = new();

            foreach (GroupWindowCharacterDto character in current.myCharacters)
            {
                if (character == null || !character.isFlaggedLfg || character.isCurrent)
                    continue;

                characterIds.Add(character.characterId);
                if (!string.IsNullOrEmpty(character.lfgNote))
                    notesByCharacterId[character.characterId] = character.lfgNote;
            }

            string selfNote = note;
            if (string.IsNullOrWhiteSpace(selfNote))
                selfNote = current.currentPlayer?.lfgNote;

            characterIds.Add(player.InternalID);
            if (!string.IsNullOrWhiteSpace(selfNote))
                notesByCharacterId[player.InternalID] = selfNote;

            GroupWindowDto result = LiveGroupFinderService.Instance.ReplaceFlags(
                accountName: accountName,
                currentPlayer: player,
                characterIds: characterIds,
                notesByCharacterId: notesByCharacterId);

            if (!result.success)
            {
                SendMessage(player, string.IsNullOrEmpty(result.error) ? "Could not flag you as LFG." : result.error);
                return;
            }

            if (result.currentPlayer?.isFlaggedLfg != true)
            {
                SendMessage(player, string.IsNullOrEmpty(result.currentPlayer?.lfgUnavailableReason)
                    ? "Could not flag you as LFG."
                    : result.currentPlayer.lfgUnavailableReason);
                return;
            }

            SendMessage(player, $"You are now flagged as looking for a group for the next {LiveGroupFinderService.FlagExpirationHours} hours. Use /lfgflag off to clear it.");

            if (!string.IsNullOrWhiteSpace(selfNote))
                SendMessage(player, $"Your LFG note: {result.currentPlayer.lfgNote}");
        }

        private static void FlagOff(BTPlayer player, string accountName)
        {
            GroupWindowDto result = LiveGroupFinderService.Instance.RemoveFlags(
                accountName: accountName,
                currentPlayer: player,
                characterIds: new[] { player.InternalID });

            if (!result.success)
            {
                SendMessage(player, string.IsNullOrEmpty(result.error) ? "Could not clear your LFG flag." : result.error);
                return;
            }

            SendMessage(player, "You are no longer flagged as looking for a group.");
        }

        private static int CountOtherFlaggedCharacters(GroupWindowDto window, string currentCharacterId)
        {
            int count = 0;

            foreach (GroupWindowCharacterDto character in window.myCharacters)
            {
                if (character != null && character.isFlaggedLfg && character.characterId != currentCharacterId)
                    count++;
            }

            return count;
        }

        private static void SendMessage(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
