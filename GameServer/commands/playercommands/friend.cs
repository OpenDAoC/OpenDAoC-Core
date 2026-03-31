using System;
using System.Linq;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&friend",
        ePrivLevel.Player,
        "Set a display name and manage account-level friends.",
        "/friend <charactername>",
        "/friend list",
        "/friend displayname <name>",
        "/friend accept <charactername>",
        "/friend decline <charactername>",
        "/friend remove <charactername>")]
    public class FriendCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            if (player?.Client?.Account == null)
            {
                DisplayMessage(client, "You must be logged in to use friends.");
                return;
            }

            if (args.Length >= 2 && string.Equals(args[1], "displayname", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 3)
                {
                    DisplayMessage(client, "Usage: /friend displayname <name>");
                    return;
                }

                string requestedDisplayName = string.Join(" ", args, 2, args.Length - 2);
                string error;
                bool updated = AccountFriendService.TrySetDisplayName(player.Client.Account.Name, requestedDisplayName, out error);
                DisplayMessage(client, updated ? "Display name updated." : error);
                if (updated)
                {
                    AccountFriendService.SendFriendOverview(player);
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(player.Client.Account.DisplayName))
            {
                DisplayMessage(client, "Set a display name first with /friend displayname <name> before using /friend.");
                return;
            }

            if (args.Length < 2)
            {
                AccountFriendService.SendFriendOverview(player);
                return;
            }

            string action = args[1].ToLowerInvariant();
            if (action == "list")
            {
                AccountFriendService.SendFriendOverview(player);
                return;
            }

            if (action == "accept" || action == "decline")
            {
                if (args.Length < 3)
                {
                    DisplayMessage(client, $"Usage: /friend {action} <charactername>");
                    return;
                }

                string requesterName = string.Join(" ", args, 2, args.Length - 2);
                string responseMessage;
                bool success = AccountFriendService.TryRespondToFriendRequestByCharacter(player, requesterName, action == "accept", out responseMessage);
                DisplayMessage(client, responseMessage);
                if (success)
                {
                    AccountFriendService.SendFriendOverview(player);
                }
                return;
            }

            if (action == "remove")
            {
                if (args.Length < 3)
                {
                    DisplayMessage(client, "Usage: /friend remove <charactername>");
                    return;
                }

                string targetName = string.Join(" ", args, 2, args.Length - 2);
                string responseMessage;
                bool success = AccountFriendService.TryRemoveFriend(player, targetName, out responseMessage);
                DisplayMessage(client, responseMessage);
                if (success)
                {
                    AccountFriendService.SendFriendOverview(player);
                }
                return;
            }

            string characterName = string.Join(" ", args, 1, args.Length - 1);
            FriendOperationResult result = AccountFriendService.SendFriendRequest(player, characterName);
            DisplayMessage(client, result.Message);
            player.Out.SendMessage($"{result.Message}", PacketHandler.eChatType.CT_Important, PacketHandler.eChatLoc.CL_ChatWindow);
            if (result.Success)
            {
                AccountFriendService.SendFriendOverview(player);
            }
        }
    }
}
