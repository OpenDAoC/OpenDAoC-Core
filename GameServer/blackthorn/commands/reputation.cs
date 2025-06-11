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
using DOL.GS;
using DOL.GS.PacketHandler;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [Cmd(
        "&reputation",
        ePrivLevel.Player,
        "Display your reputation with all entities.",
        "reputation"
        )]
    public class ReputationCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            var player = client.Player;
            
            if (!(player is BTPlayer btPlayer))
            {
                player.Out.SendMessage("This command is only available for enhanced players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            var entityInfluences = btPlayer.EntityInfluences;
            
            if (entityInfluences == null || !entityInfluences.Any())
            {
                player.Out.SendMessage("You have no reputation with any entities.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage("Your reputation standings:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("========================", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            // Sort entities by name for better readability
            var sortedInfluences = entityInfluences.OrderBy(e => e.EntityName);
            
            foreach (var influence in sortedInfluences)
            {
                TownReputationTier tier = TownInfluenceInteractions.GetPlayerReputationTier(btPlayer, influence.EntityName);
                eChatType chatType = GetReputationChatType(influence.Value);
                
                player.Out.SendMessage($"{influence.EntityName}: {influence.Value} ({tier})", 
                                     chatType, eChatLoc.CL_SystemWindow);
            }
            
            player.Out.SendMessage("========================", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        /// <summary>
        /// Gets the appropriate chat color based on reputation value
        /// </summary>
        /// <param name="value">The influence value</param>
        /// <returns>The chat type for coloring</returns>
        private eChatType GetReputationChatType(int value)
        {
            if (value >= 250) return eChatType.CT_Loot;        // Green for high positive reputation
            if (value > 0) return eChatType.CT_Say;            // White for positive reputation
            if (value == 0) return eChatType.CT_System;        // Gray for neutral
            if (value >= -250) return eChatType.CT_Important;  // Yellow for negative reputation
            return eChatType.CT_Damaged;                       // Red for very negative reputation
        }
    }
} 