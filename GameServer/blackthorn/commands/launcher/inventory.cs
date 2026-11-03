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
using BlackthornLauncher;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;

namespace DOL.GS.Commands
{
    [Cmd(
        "&bagpack",
        new[] { "&inventory", "&invent", "&bags", "&btbagpack", "&btinventory", "&btinvent", "&btbags", "&bag" },
        ePrivLevel.Player,
        "Open the BTUI inventory and bag window.",
        "/bagpack",
        "/inventory",
        "/invent",
        "/bags",
        "/btbagpack",
        "/btinventory",
        "/btinvent",
        "/btbags",
        "/bag"
        )]
    public class InventoryWindowCommandHandler : AbstractCommandHandler, ICommandHandler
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

            int scale = 100;
            if (args.Length > 1)
            {
                if (int.TryParse(args[1], out int parsedScale))
                {
                    if (parsedScale >= 25 && parsedScale <= 200)
                    {
                        scale = parsedScale;
                    }
                }
            }

            WebSocketMessageDto_OpenWindow dto = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Inventory",
                Scale = scale,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }
    }
}
