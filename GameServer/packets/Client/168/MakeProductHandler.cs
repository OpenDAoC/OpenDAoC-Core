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
using DOL.Database;
using Newtonsoft.Json;

namespace DOL.GS.PacketHandler.Client.v168
{
	/// <summary>
	/// makeproducthandler handle the crafted product start
	/// </summary>
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CraftRequest, "Handles the crafted product answer", eClientStatus.PlayerInGame)]
	public class MakeProductHandler : IPacketHandler
	{
		public void HandlePacket(GameClient client, GSPacketIn packet)
		{
			ushort ItemID = packet.ReadShort();
            client.Player.CraftItem(ItemID);
            /*
            string token = BlackthornWebSocket.GetPlayerToken(client.Player);
            if (string.IsNullOrEmpty(token))
            {

                client.Player.CraftItem(ItemID);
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
            bool usingLauncherUI =  BTWebSocketServer.SendTo(token, str).Result;
            if (!usingLauncherUI)
            {
                client.Player.CraftItem(ItemID);
            }*/

        }
	}
}
