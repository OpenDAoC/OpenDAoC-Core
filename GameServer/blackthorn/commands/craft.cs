/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 * 
 */

using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
using BlackthornLauncher;
using DOL.GS.API;
using Newtonsoft.Json;
using WebSocketSharp.Server;

namespace DOL.GS.Commands
{
    [Cmd(
        "&craft",
        ePrivLevel.Player,
        "craft.",
        "craft"
        )]
    public class CraftWindowCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {

                player.Out.SendMessage($"you have no token", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Craft"
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = iii
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

            player.Out.SendMessage($"Trying to open CraftWindow ({BlackthornWebSocket.AccountTokens.Count} tokens)  ({BTWebSocketServer.AllOpenSockets.Count} AllOpenSockets)", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

        }
    }
}