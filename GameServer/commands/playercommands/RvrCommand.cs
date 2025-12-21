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
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    /// <summary>
    /// Command handler for /rvr - RvR Queue commands
    /// </summary>
    [CmdAttribute(
        "&rvr",
        ePrivLevel.Player,
        "Join the RvR queue or teleport during late entry window",
        "/rvr - Show queue status and join queue or teleport")]
    public class RvrCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            GamePlayer player = client.Player;

            // GM-only: Show all queued players
            if (player.Client.Account.PrivLevel > 1)
            {
                ShowGMQueueInfo(player);
                //return;
            }

            // Check if late entry window is active
            bool isLateEntryActive = RvrQueueService.Instance.IsLateEntryWindowActive();

            if (isLateEntryActive)
            {
                HandleLateEntryJoin(player);
                return;
            }

            // Normal queue mode
            HandleNormalQueueJoin(player);
        }

        private void ShowGMQueueInfo(GamePlayer gm)
        {
            var queueEntries = RvrQueueService.Instance.GetAllQueueEntries();
            var (total, realmCounts) = RvrQueueService.Instance.GetQueueStats();
            bool isLateEntryActive = RvrQueueService.Instance.IsLateEntryWindowActive();

            gm.Out.SendMessage("=== RvR Queue Status (GM View) ===", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            gm.Out.SendMessage($"Total in Queue: {total}", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            gm.Out.SendMessage($"Albion: {realmCounts[eRealm.Albion]}, Midgard: {realmCounts[eRealm.Midgard]}, Hibernia: {realmCounts[eRealm.Hibernia]}", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            
            if (isLateEntryActive)
            {
                int timeRemaining = RvrQueueService.Instance.GetLateEntryTimeRemaining();
                gm.Out.SendMessage($"Late Entry Window: ACTIVE ({timeRemaining} min remaining)", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            }
            else
            {
                gm.Out.SendMessage("Late Entry Window: Inactive", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            }

            if (queueEntries.Count == 0)
            {
                gm.Out.SendMessage("No players in queue.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            }
            else
            {
                gm.Out.SendMessage("\nQueued Players:", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                foreach (var entry in queueEntries)
                {
                    TimeSpan waitTime = DateTime.UtcNow - entry.JoinedTime;
                    string onlineStatus = entry.Player != null ? "Online" : "Offline";
                    gm.Out.SendMessage($"  [{entry.Realm}] {entry.CharacterName} ({entry.AccountName}) - {onlineStatus} - Waiting: {(int)waitTime.TotalMinutes}m {waitTime.Seconds}s", 
                        eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                }
            }
        }

        private void HandleLateEntryJoin(GamePlayer player)
        {
            int timeRemaining = RvrQueueService.Instance.GetLateEntryTimeRemaining();
            var teleportCounts = RvrQueueService.Instance.GetLateEntryTeleportCounts();

            // Check if player's realm can join
            if (!RvrQueueService.Instance.CanJoinLateEntry(player, out string errorMessage))
            {
                player.Out.SendMessage($"RvR Late Entry Window Active! ({timeRemaining} minutes remaining)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Teleported: Albion: {teleportCounts[eRealm.Albion]}, Midgard: {teleportCounts[eRealm.Midgard]}, Hibernia: {teleportCounts[eRealm.Hibernia]}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(errorMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Teleport player
            player.Out.SendMessage($"RvR Late Entry Window Active! ({timeRemaining} minutes remaining)", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"Teleported: Albion: {teleportCounts[eRealm.Albion]}, Midgard: {teleportCounts[eRealm.Midgard]}, Hibernia: {teleportCounts[eRealm.Hibernia]}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Teleporting you to RvR now...", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            RvrQueueService.Instance.ProcessLateEntryJoin(player);
        }

        private void HandleNormalQueueJoin(GamePlayer player)
        {
            // Check if player can join queue
            if (!RvrQueueService.Instance.CanJoinQueue(player, out string errorMessage))
            {
                player.Out.SendMessage(errorMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            // Get queue stats
            var (totalInQueue, realmCounts) = RvrQueueService.Instance.GetQueueStats();

            // Add player to queue
            if (RvrQueueService.Instance.AddToQueue(player))
            {
                player.Out.SendMessage("RvR Queue Status:", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"- Queue Size: {totalInQueue + 1} (Albion: {realmCounts[eRealm.Albion] + (player.Realm == eRealm.Albion ? 1 : 0)}, Midgard: {realmCounts[eRealm.Midgard] + (player.Realm == eRealm.Midgard ? 1 : 0)}, Hibernia: {realmCounts[eRealm.Hibernia] + (player.Realm == eRealm.Hibernia ? 1 : 0)})", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("- You have been added to the queue.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                
                log.Info($"[RVR-QUEUE] {player.Name} joined queue via /rvr command");
            }
            else
            {
                player.Out.SendMessage("Failed to join queue. Please try again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
