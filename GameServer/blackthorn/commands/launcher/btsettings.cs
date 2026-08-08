using BlackthornLauncher;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&settings",
        new[] { "&btsettings" },
        ePrivLevel.Player,
        "Open the Blackthorn in-game settings window.",
        "btsettings"
        )]
    public class BTSettingsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            WebSocketMessageDto_OpenWindow dto = new()
            {
                WindowName = "InGameSettings",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }
    }
}
