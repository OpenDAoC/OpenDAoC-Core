using BlackthornLauncher;
using DOL.GS.API.Realtime;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&keys",
        new[] { "&keybindings" },
        ePrivLevel.Player,
        "Opens the BTUI keybindings window.",
        "Usage: /keys",
        "Usage: /keybindings")]
    public class KeyBindingsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
            {
                return;
            }

            string token = BlackthornWebSocket.GetClientToken(client);
            if (string.IsNullOrWhiteSpace(token))
            {
                DisplayMessage(client, "No launcher connection is available for this account.");
                return;
            }

            _ = LauncherSignalRNotifier.NotifyOpenWindowAsync(token, "KeyBindings");
        }
    }
}
