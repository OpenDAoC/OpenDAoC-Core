using DOL.GS.PacketHandler;
using System.Collections;
using System.Collections.Generic;
using DOL.Language;
using DOL.GS.Keeps;
using DOL.GS.ServerRules;
using BlackthornLauncher;
using System;
using System.Diagnostics;
using System.Net.Http;
using Newtonsoft.Json;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&charbuilder",
        new string[] { "&char" },
        ePrivLevel.Player,
        "The command redirects you to the charbuilder on the website.", "/charbuilder")]
    public class CharBuilderCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "charbuilder"))
                return;
            
            const string charBuilderLink = "https://blackthorn-daoc.com/class"; 
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {

                player.Out.SendMessage($"Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            WebSocketMessageDto_OpenWebsite openLink = new WebSocketMessageDto_OpenWebsite()
            {
                Link = charBuilderLink
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenLink,
                Data = openLink
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }
    }
}
