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
using Blackthorn.GS;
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
        "quest refresh <id> - Refresh a quest by ID",
        "quest load <fileName> - Load or reload a JSON quest from the quests folder"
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
                case "load":
                    HandleLoadCommand(player, args);
                    break;
                default:
                    ShowUsage(player);
                    break;
            }
        }

        private void HandleLoadCommand(BTPlayer player, string[] args)
        {
            if (args.Length < 3)
            {
                player.Out.SendMessage("Usage: quest load <fileName>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string fileName = string.Join(" ", args.Skip(2));
            try
            {
                if (!JsonQuestLoader.TryLoadQuestPreview(fileName, GameObject.DataQuestCache.Select(quest => quest.ID), out JsonQuestLoader.ImportedQuestDefinition previewQuest, out string error))
                {
                    player.Out.SendMessage($"Failed to load quest file '{fileName}': {error}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                GameObject.FillDataQuestCache();

                if (JsonQuestLoader.TryGetLoadedQuestByFileName(fileName, out JsonQuestLoader.ImportedQuestDefinition loadedQuest))
                {
                    player.Out.SendMessage($"Loaded quest '{loadedQuest.Quest.Name}' from {loadedQuest.FileName} as ID {loadedQuest.Quest.ID}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Out.SendMessage($"Quest cache reloaded for '{previewQuest.FileName}', but the imported quest could not be found afterwards.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            catch (Exception ex)
            {
                log.Error($"Error loading quest file '{fileName}': {ex.Message}", ex);
                player.Out.SendMessage($"Error loading quest file '{fileName}': {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            player.Out.SendMessage("  quest load <fileName> - Load or reload a JSON quest from the quests folder", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
} 