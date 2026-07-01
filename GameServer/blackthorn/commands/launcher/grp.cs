using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&grp",
        new[] { "&btgrp" },
        ePrivLevel.Player,
        "Open the Group window in the Blackthorn launcher.",
        "/grp",
        "/btgrp"
    )]
    public class GroupWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            var openWindowDto = new WebSocketMessageDto_OpenWindow
            {
                WindowName = "Group",
                Scale = 100
            };

            BlackthornWebSocket.PushOpenWindow(token, openWindowDto);
        }
    }
}
