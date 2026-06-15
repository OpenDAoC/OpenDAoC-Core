using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&loyalist",
        new[] { "&loy", "&loyal" },
        ePrivLevel.Player,
        "Sends a message to Loyalist II+ realm-mates in your realm.",
        "/loyalist <text>")]
    public class LoyalistChatCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (client.Player.IsMuted)
            {
                client.Player.Out.SendMessage("You have been muted and are not allowed to speak in this channel.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsSpammingCommand(client.Player, "loyalist", 500))
                return;

            if (args.Length < 2)
            {
                client.Out.SendMessage("Usage: /loyalist <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            RealmLoyaltyState senderLoyalty = RealmLoyaltyService.GetState(client);
            if (!senderLoyalty.IsActive || senderLoyalty.Realm != (int)client.Player.Realm)
            {
                client.Out.SendMessage("You must have active loyalty to your current realm to use the loyalist channel.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (senderLoyalty.Tier < 2)
            {
                client.Out.SendMessage("You must be Loyalist II to use the loyalist channel.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string text = string.Join(" ", args, 1, args.Length - 1).Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                client.Out.SendMessage("Usage: /loyalist <message>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<GamePlayer> realmPlayers = ClientService.Instance
                .GetPlayers()
                .Where(player => player?.Client?.Account != null
                    && player.Realm == client.Player.Realm
                    && !player.IsIgnoring(client.Player))
                .ToList();

            HashSet<string> loyalAccounts = RealmLoyaltyService.GetLoyalAccountNamesAtOrAboveTier(
                client.Player.Realm,
                realmPlayers.Select(player => player.Client.Account.Name),
                2);

            string message = $"[Loyalist] {client.Player.Name}: \"{text}\"";
            foreach (GamePlayer player in realmPlayers)
            {
                string accountName = NormalizeAccountName(player.Client.Account.Name);
                if (!loyalAccounts.Contains(accountName))
                    continue;

                player.Out.SendMessage(message, eChatType.CT_Chat, eChatLoc.CL_ChatWindow);
            }
        }

        private static string NormalizeAccountName(string accountName)
        {
            return string.IsNullOrWhiteSpace(accountName) ? string.Empty : accountName.Trim().ToLowerInvariant();
        }
    }
}
