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
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Services;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&discord",
        ePrivLevel.Player,
        "Link your game account to Discord",
        "/discord - Generate a 6-digit code to link your account to Discord")]
    public class DiscordCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType
        );

        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "discord"))
                return;

            if (client.Player == null)
                return;

            BTPlayer player = client.Player as BTPlayer;


            // Check if player already has a linked Discord account
            if (player.AccountSettings != null && !string.IsNullOrEmpty(player.AccountSettings.DiscordID))
            {
                client.Out.SendMessage("Your account is already linked to a Discord account.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Generate a random 6-digit code
            Random random = new Random();
            string code = random.Next(100000, 999999).ToString();

            // Set expiry time to 10 minutes from now
            DateTime expiry = DateTime.UtcNow.AddMinutes(10);

            // Get or create account settings
            var accountSettings = player.AccountSettings;
            
            // Store the link code in cache with the code as the key and account name as the value
            // This makes lookup much more efficient in the DiscordGatewayService
            BTCache.Set<string>(
                $"discord_link_{code}",
                () => client.Account.Name,
                600
            );
            BTCache.Set<string>(
                $"discord_link_expiry_{code}",
                () => expiry.ToString("o"),
                600
            );

            // Send the code to the player
            client.Out.SendMessage($"Your Discord link code is: {code}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("To link your account, send this code in the #discord-link channel on our Discord server.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            client.Out.SendMessage("This code will expire in 10 minutes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            log.Info($"Player {client.Player.Name} generated Discord link code: {code}");
        }
    }
}
