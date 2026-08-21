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
        "quest load <fileName> - Load or reload a JSON quest from the quests folder",
        "quest daily - Show the current daily quest rotation for each realm",
        "quest daily roll [realm] [category] - Force a rotation roll now",
        "quest daily set <realm> <category> <questId> - Pin a specific quest as today's daily"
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
                case "daily":
                    HandleDailyCommand(player, args);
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

        private void HandleDailyCommand(BTPlayer player, string[] args)
        {
            string action = args.Length > 2 ? args[2].ToLower() : "show";

            try
            {
                switch (action)
                {
                    case "show":
                        ShowDailyRotation(player);
                        break;

                    case "roll":
                    {
                        eRealm realm = eRealm.None;

                        if (args.Length > 3 && !TryParseRealm(args[3], out realm))
                        {
                            player.Out.SendMessage("Invalid realm. Use alb, mid, hib, all, or 1/2/3.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        string category = args.Length > 4 ? ResolveCategory(args[4]) : null;

                        if (args.Length > 4 && category == null)
                        {
                            player.Out.SendMessage($"Unknown category '{args[4]}'. Configured: {string.Join(", ", DailyQuestRotationManager.GetCategories())}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        DailyQuestRotationManager.ForceRoll(realm, category);
                        player.Out.SendMessage($"Rolled the daily quest for {(realm == eRealm.None ? "all realms" : realm.ToString())}, {category ?? "all categories"}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        ShowDailyRotation(player);
                        break;
                    }

                    case "set":
                    {
                        if (args.Length < 6 || !TryParseRealm(args[3], out eRealm realm) || !int.TryParse(args[5], out int questId))
                        {
                            player.Out.SendMessage("Usage: quest daily set <realm> <category> <questId>", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (realm == eRealm.None)
                        {
                            player.Out.SendMessage("A specific realm is required when pinning a quest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        string category = ResolveCategory(args[4]);

                        if (category == null)
                        {
                            player.Out.SendMessage($"Unknown category '{args[4]}'. Configured: {string.Join(", ", DailyQuestRotationManager.GetCategories())}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        DailyQuestRotationManager.ForceRoll(realm, category, questId);
                        player.Out.SendMessage($"Pinned quest {questId} as the {category} daily for {realm}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        ShowDailyRotation(player);
                        break;
                    }

                    default:
                        player.Out.SendMessage("Usage: quest daily [roll <realm> [category] | set <realm> <category> <questId>]", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        break;
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error running quest daily command: {ex.Message}", ex);
                player.Out.SendMessage($"Error running quest daily command: {ex.Message}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        private static void ShowDailyRotation(BTPlayer player)
        {
            (DateTime windowStartUtc, int windowDay) = DailyQuestRotationManager.GetRotationWindow(
                utcNow: DateTime.UtcNow,
                rotationHour: ServerProperties.Properties.DAILY_QUEST_ROTATION_HOUR,
                utcOffsetHours: ServerProperties.Properties.DAILY_QUEST_ROTATION_UTC_OFFSET_HOURS);

            IReadOnlyList<string> categories = DailyQuestRotationManager.GetCategories();

            player.Out.SendMessage($"Daily quest rotation (enabled: {ServerProperties.Properties.DAILY_QUEST_ROTATION_ENABLED}, categories: {string.Join(", ", categories)})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"  Current window: day {windowDay}, started {windowStartUtc:u} (hour {ServerProperties.Properties.DAILY_QUEST_ROTATION_HOUR} at UTC{ServerProperties.Properties.DAILY_QUEST_ROTATION_UTC_OFFSET_HOURS:+0;-0})", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            foreach (string category in categories)
            {
                foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                {
                    (int questId, int previousQuestId, int rotationDay, DateTime rotationStartUtc) = DailyQuestRotationManager.GetRotationState(realm, category);
                    List<int> pool = DailyQuestRotationManager.GetPoolQuestIds(realm, category);
                    string questName = GameObject.DataQuestCache.FirstOrDefault(quest => quest != null && quest.ID == questId)?.Name ?? "<none>";

                    player.Out.SendMessage($"  {category}/{realm}: quest {questId} '{questName}', previous {previousQuestId}, day {rotationDay}, started {rotationStartUtc:u}, pool {pool.Count}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private static string ResolveCategory(string value)
        {
            foreach (string category in DailyQuestRotationManager.GetCategories())
            {
                if (string.Equals(category, value, StringComparison.OrdinalIgnoreCase))
                    return category;
            }

            return null;
        }

        private static bool TryParseRealm(string value, out eRealm realm)
        {
            switch (value.ToLower())
            {
                case "alb":
                case "albion":
                case "1":
                    realm = eRealm.Albion;
                    return true;
                case "mid":
                case "midgard":
                case "2":
                    realm = eRealm.Midgard;
                    return true;
                case "hib":
                case "hibernia":
                case "3":
                    realm = eRealm.Hibernia;
                    return true;
                case "all":
                    realm = eRealm.None;
                    return true;
                default:
                    realm = eRealm.None;
                    return false;
            }
        }

        private void ShowUsage(BTPlayer player)
        {
            player.Out.SendMessage("Quest command usage:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest refresh <id> - Refresh a quest by ID", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest load <fileName> - Load or reload a JSON quest from the quests folder", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest daily - Show the current daily quest rotation for each realm", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest daily roll [realm] [category] - Force a rotation roll now", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("  quest daily set <realm> <category> <questId> - Pin a specific quest as today's daily", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
} 