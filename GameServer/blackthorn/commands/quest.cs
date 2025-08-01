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
        "&quest",
        ePrivLevel.Admin,
        "Quest management commands.",
        "quest refresh <id> - Refresh a quest by ID"
        )]
    public class QuestCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            
            if (args.Length < 2)
            {
                ShowUsage(player);
                return;
            }

            string subCommand = args[1].ToLower();
            
            switch (subCommand)
            {
                case "refresh":
                    HandleRefreshCommand(player, args);
                    break;
                default:
                    ShowUsage(player);
                    break;
            }
        }

        private void HandleRefreshCommand(BTPlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: quest refresh <id>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!int.TryParse(args[2], out int questId))
            {
                player.Out.SendMessage("Invalid quest ID. Please provide a valid number.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            try
            {
                bool success = GameObject.RefreshQuest(questId);
                
                if (success)
                {
                    player.Out.SendMessage($"Quest {questId} has been refreshed successfully.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"Failed to refresh quest {questId}. Quest may not exist in the database.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error refreshing quest {questId}: {ex.Message}", ex);
                player.Out.SendMessage($"Error refreshing quest {questId}: {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private void ShowUsage(BTPlayer player)
        {
            player.Out.SendMessage("Quest command usage:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest refresh <id> - Refresh a quest by ID", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
} 