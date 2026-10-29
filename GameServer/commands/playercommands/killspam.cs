using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute("&killspam", ePrivLevel.Player,
        "Set account-wide frontier kill messages.",
        "/killspam - Show your setting and available modes",
        "/killspam global|pvp|zone|off - Set frontier kill messages for your account")]
    public class KillSpamCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player) return;

            if (args.Length == 1)
            {
                client.Out.SendMessage("Frontier kill spam for your account: " + KillSpamSettingsService.Name(player.KillSpamMode)
                    + ". /killspam global (everywhere), pvp (in PvP zones), zone (same zone), off. Your own kill/death messages still appear.",
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length != 2 || !KillSpamSettingsService.TryParse(args[1], out KillSpamMode mode))
            {
                client.Out.SendMessage("Usage: /killspam [global|pvp|zone|off]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            bool success = KillSpamSettingsService.TrySetMode(client.Account.Name, mode, out string error);
            client.Out.SendMessage(success ? "Frontier kill spam for all characters on your account: " + KillSpamSettingsService.Name(mode) + "." : error,
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
