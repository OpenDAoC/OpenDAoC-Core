using DOL.GS.PacketHandler;
using BlackthornLauncher;
using DOL.GS.ServerProperties;

namespace DOL.GS.Commands
{
    [Cmd(
        "&btchat",
        ePrivLevel.Player,
        "Open the Blackthorn chat window.",
        "/btchat [scale]",
        "/btchat gmtest"
    )]
    public class BTChatWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (!Properties.ENABLE_BTCHAT)
            {
                player.Out.SendMessage("BTChat is currently disabled.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length > 1 && args[1].ToLowerInvariant() == "gmtest")
            {
                if (client.Account.PrivLevel < (uint)ePrivLevel.GM)
                {
                    player.Out.SendMessage("You need GM privileges to use /btchat gmtest.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (player is not BTPlayer btPlayer)
                {
                    return;
                }

                OpenGmNpcWindow(token, player.TargetObject as GameNPC);
                btPlayer.Out.SendMessage("Opening GM NPC editor.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            int scale = 100;
            if (args.Length > 1 && int.TryParse(args[1], out int parsedScale) && parsedScale >= 25 && parsedScale <= 200)
            {
                scale = parsedScale;
            }

            OpenChatWindow(token, scale);
        }

        private static void OpenChatWindow(string token, int scale)
        {
            WebSocketMessageDto_OpenWindow openWindowDto = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Chat",
                Scale = scale,
            };

            BlackthornWebSocket.PushOpenWindow(token, openWindowDto);
        }

        private static void OpenGmNpcWindow(string token, GameNPC targetNpc)
        {
            WebSocketMessageDto_OpenWindow openWindowDto = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "GmNpc",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, openWindowDto, targetNpc == null ? null : new
            {
                npcId = targetNpc.InternalID,
            });
        }
    }
}
