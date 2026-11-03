using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&mark",
        ePrivLevel.Player,
        "Report your targeted enemy's larger group to your realm.",
        "/mark - mark the group of the enemy player you have targeted")]
    public class MarkCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (IsSpammingCommand(client.Player, "mark"))
                return;

            if (!MarkEnemyPolicy.TryMark(player: client.Player, message: out string message))
                client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
