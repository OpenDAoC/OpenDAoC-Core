using System;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&loyalist",
        new[] { "&loy", "&loyal", "&l" },
        ePrivLevel.Player,
        "Sends a message to realm-mates who have sworn loyalty to your realm.",
        "/loyalist <text>")]
    public class LoyalistChatCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!RealmStandingService.IsAllowedFor(client))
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
                Send(client, "Swear loyalty to your current realm to use /loyalist.");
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
            int listeners = LoyalistChatService.SendToMembers(client.Player, message, respectIgnore: true);

            if (listeners <= 1)
                Send(client, "Nobody else on the loyalist channel is online right now.");
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
