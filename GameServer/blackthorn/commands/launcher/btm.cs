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

using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [Cmd(
        "&bto",
        new[] { "&btm" },
        ePrivLevel.Player,
        "Show the Blackthorn BT menu.",
        "bto"
        )]
    public class BTMiniMenuCommandHandler : AbstractCommandHandler, ICommandHandler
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
            WebSocketMessageDto_OpenWindow dto = new()
            {
                WindowName = "BTMenu",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }

        public static void SetBtuiMenuOnLoginEnabled(GamePlayer player, bool btuiMenuEnabled)
        {
            if (player == null)
                return;

            player.HideBtuiMenu = !btuiMenuEnabled;
            GameServer.Database.SaveObject(player.Client.Account);
            player.Out.SendMessage(
                btuiMenuEnabled
                    ? "The Blackthorn UI menu will open on login."
                    : "The Blackthorn UI menu will no longer open on login. Use /bto to open it manually.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public static bool TrySetBtuiMenuOnLoginEnabled(string accountName, bool btuiMenuEnabled, out string error)
        {
            error = string.Empty;
            string normalizedAccountName = accountName?.Trim();

            if (string.IsNullOrWhiteSpace(normalizedAccountName))
            {
                error = "Account not found.";
                return false;
            }

            GameClient client = ClientService.Instance.GetClientFromAccountName(normalizedAccountName);

            if (client?.Player != null)
            {
                SetBtuiMenuOnLoginEnabled(client.Player, btuiMenuEnabled);
                return true;
            }

            DbAccount account = client?.Account ?? GameServer.Database.FindObjectByKey<DbAccount>(normalizedAccountName);

            if (account == null)
            {
                error = "Account not found.";
                return false;
            }

            account.HideBtuiMenu = !btuiMenuEnabled;
            GameServer.Database.SaveObject(account);
            return true;
        }

        public static void OpenMiniMenu(GamePlayer gamePlayer)
        {
            if (gamePlayer is not BTPlayer player)
                return;

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                player.Out.SendMessage("Please reconnect to the server using the Blackthorn Launcher", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            WebSocketMessageDto_OpenWindow dto = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "MiniMenuToggle",
                Scale = 100,
            };

            BlackthornWebSocket.PushOpenWindow(token, dto);
        }
    }
}
