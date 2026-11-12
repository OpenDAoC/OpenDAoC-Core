using BlackthornLauncher;
using DOL.GS.API.Realtime;

namespace DOL.GS.Commands
{
    // The game client answers a typed /help itself with its old help.txt window;
    // btmod skips that local match so /help reaches the server and opens BTUI Help.
    [CmdAttribute(
        "&bthelp",
        new[] { "&help", "&guide" },
        ePrivLevel.Player,
        "Open the Blackthorn help guide.",
        "Usage: /help")]
    public class HelpCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            string token = BlackthornWebSocket.GetClientToken(client);
            if (string.IsNullOrWhiteSpace(token))
            {
                DisplayMessage(client, "The help guide needs the Blackthorn Launcher. Use /cmdhelp for a list of commands.");
                return;
            }

            _ = LauncherSignalRNotifier.NotifyOpenWindowAsync(token, "Help");
        }
    }
}
