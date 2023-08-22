using DOL.GS.PacketHandler;

namespace DOL.GS.Commands {
    [CmdAttribute(
        "&replaceturret",
        ePrivLevel.Player,
        "Toggle automatically overwriting your oldest turret when hitting placement cap",
        "/replaceturret <on|off>")]
    public class ReplaceTurretCommandHandler : AbstractCommandHandler, ICommandHandler {
        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            if (IsSpammingCommand(client.Player, "replaceturret"))
                return;

            if (args[1].ToLower().Equals("on"))
            {
                client.Player.ReplaceTurret = true;
                client.Out.SendMessage("You will now automatically replace your oldest turret when casting a new turret above placement cap.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            else if (args[1].ToLower().Equals("off"))
            {
                client.Player.ReplaceTurret = false;
                client.Out.SendMessage("You will no longer replace your oldest turret when casting a new turret above placement cap.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
    }
}