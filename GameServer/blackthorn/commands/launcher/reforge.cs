using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [Cmd(
        "&reforge",
        new[] { "&btreforge" },
        ePrivLevel.Player,
        "Open the BTUI keep reforge window.",
        "/reforge",
        "/btreforge"
    )]
    public class KeepReforgeWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (!Properties.ENABLE_KEEP_REFORGE)
            {
                player.Out.SendMessage("Keep reforging is not enabled.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            WebSocketMessageDto_OpenWindow dto = new()
            {
                WindowName = "KeepReforge",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }
    }
}
