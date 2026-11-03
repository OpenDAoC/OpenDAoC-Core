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
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Command handler for /lfgpost - LFG Posting Board commands
    /// </summary>
    [CmdAttribute(
        "&lfgpost",
        ePrivLevel.Player,
        "Manage LFG postings",
        "/lfgpost help - Show all commands",
        "/lfgpost quick [activity] - Quick create posting with defaults",
        "/lfgpost cancel - Cancel your active posting",
        "/lfgpost list [filter] - Browse postings",
        "/lfgpost join <id> - Request to join a posting",
        "/lfgpost info - View your posting details",
        "/lfgpost requests - View pending join requests",
        "/lfgpost accept <player> - Accept a join request",
        "/lfgpost deny <player> - Deny a join request",
        "/lfgpost refresh - Extend posting expiration",
        "/lfgpost update objective <text> - Update objective",
        "/lfgpost update roles <roles> - Update needed roles")]
    public class LFGPostCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            GamePlayer player = client.Player;

            if (args.Length < 2)
            { 
                return;
            }

            string subcommand = args[1].ToLower();

            
        } 
        #region Helper Methods
         

        #endregion
    }
}