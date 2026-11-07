using BlackthornLauncher;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&questsview",
        new[] { "&quests", "&btquestsview", "&qv", "&questview", "/questsview", "/btquestsview", "/qv", "/questview" },
        ePrivLevel.Player,
        "Open the compact BTUI quest objectives overlay.",
        "/quests", "/qv", "/questsview",
        "/btquestsview","/questview")]
    public class QuestLogWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null) return;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage(
                    "Please reconnect to the server using the Blackthorn Launcher",
                    eChatType.CT_Advise,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            int scale = 100;
            if (args.Length > 1 && int.TryParse(args[1], out int parsedScale))
            {
                if (parsedScale >= 50 && parsedScale <= 150)
                {
                    scale = parsedScale;
                }
            }

            WebSocketMessageDto_OpenWindow dto = new WebSocketMessageDto_OpenWindow
            {
                WindowName = "QuestLog",
                Scale = scale,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }
    }
}
