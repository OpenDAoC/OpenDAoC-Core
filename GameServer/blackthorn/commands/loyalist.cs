using System;
using System.Collections.Generic;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&loyalist",
        new[] { "&loy", "&loyal" },
        ePrivLevel.Player,
        "Sends a message to realm-mates who hold the realm standing chat channel.",
        "/loyalist <text>")]
    public class LoyalistChatCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!Properties.REALM_STANDING_ENABLED)
            {
                Send(client, "Realm standing is currently disabled.");
                return;
            }

            if (client.Player.IsMuted)
            {
                client.Player.Out.SendMessage("You have been muted and are not allowed to speak in this channel.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                return;
            }

            if (IsSpammingCommand(client.Player, "loyalist", 500))
                return;

            if (!RealmStandingBonusMgr.IsEligibleFor(player: client.Player, bonus: EStandingBonus.StandingChannel, value: out _))
            {
                Send(client, "You need the realm standing chat channel in your current realm to speak here.");
                return;
            }

            if (args.Length < 2)
            {
                Send(client, "Usage: /loyalist <message>");
                return;
            }

            string text = string.Join(" ", args, 1, args.Length - 1).Trim();

            if (text.Length == 0)
            {
                Send(client, "Usage: /loyalist <message>");
                return;
            }

            string message = $"[Loyalist] {client.Player.Name}: \"{text}\"";
            int listeners = 0;

            // Membership is a cached array read per player, so this stays off the database.
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player?.Client?.Account == null || player.Realm != client.Player.Realm)
                    continue;

                if (player.IsIgnoring(client.Player))
                    continue;

                if (!RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.StandingChannel, value: out _))
                    continue;

                player.Out.SendMessage(message, eChatType.CT_Chat, eChatLoc.CL_ChatWindow);
                listeners++;
            }

            if (listeners <= 1)
                Send(client, "Nobody else on the realm standing channel is online right now.");
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
