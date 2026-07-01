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

using DOL.GS.API;
using DOL.GS.PacketHandler;
using BlackthornLauncher;

namespace DOL.GS.Commands
{
    [Cmd(
        "&lfgroup",
        new[] { "&btlfgroup" },
        ePrivLevel.Admin,
        "Open the LFG window in the Blackthorn launcher.",
        "/lfgroup",
        "/btlfgroup"
        )]
    public class LFGroupWindowCommandHandler : AbstractCommandHandler, ICommandHandler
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

            WebSocketMessageDto_OpenWindow openWindowDto = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "LFG",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, openWindowDto);
        }
    }
}
