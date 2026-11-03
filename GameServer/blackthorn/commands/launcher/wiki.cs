using BlackthornLauncher;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd("&wiki", ePrivLevel.Player, "Search and read the Blackthorn wiki in game.", "/wiki")]
    public class WikiCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null || IsSpammingCommand(client.Player, "wiki"))
                return;
            string token = BlackthornWebSocket.GetPlayerToken(client.Player);
            if (string.IsNullOrEmpty(token))
            {
                client.Player.Out.SendMessage("Please reconnect using the Blackthorn Launcher to open the wiki.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            BlackthornWebSocket.PushOpenWindow(token, new WebSocketMessageDto_OpenWindow { WindowName = "Wiki", Scale = 100 });
        }
    }
}
