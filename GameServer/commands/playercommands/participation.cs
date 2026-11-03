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
using System.Text;
using DOL.GS;
using DOL.GS.PacketHandler;
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&participation",
        ePrivLevel.Player,
        "Displays current participation progress in frontier and Thidranki activities")]
    public class ParticipationCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "participation"))
                return;

            if (client?.Player == null) return;

            if (!(client.Player is BTPlayer btPlayer))
            {
                DisplayMessage(client, "Participation tracking is not available.");
                return;
            }

            var message = new StringBuilder();
            message.Append("=== Participation Status ===\n");
            
            // OF Participation
            if (btPlayer.FrontierParticipant != null && btPlayer.FrontierParticipant.TotalEffort > 0)
            {
                var fp = btPlayer.FrontierParticipant;
                message.Append($"Frontier: {fp.TotalEffort}/100 effort | BP Pool: {fp.PersonalBountyPool:N0} | Stealable: {fp.StealableBountyPool:N0}\n");
                
                long nextTick = FrontierParticipationService.NextTick;
                long currentTime = GameLoop.GameLoopTime;
                if (nextTick > currentTime)
                {
                    TimeSpan timeUntilTick = TimeSpan.FromMilliseconds(nextTick - currentTime);
                    message.Append($"  Next tick: {timeUntilTick.Minutes:D2}:{timeUntilTick.Seconds:D2}\n");
                }
            }

            // Thidranki Participation
            if (btPlayer.ThidParticipant != null && btPlayer.ThidParticipant.TotalEffort > 0)
            {
                var tp = btPlayer.ThidParticipant;
                message.Append($"Thidranki: {tp.TotalEffort}/100 effort\n");
                
                long nextTick = ThidrankiParticipationService.NextTick;
                long currentTime = GameLoop.GameLoopTime;
                if (nextTick > currentTime)
                {
                    TimeSpan timeUntilTick = TimeSpan.FromMilliseconds(nextTick - currentTime);
                    message.Append($"  Next tick: {timeUntilTick.Minutes:D2}:{timeUntilTick.Seconds:D2}\n");
                }
            }

            // Taskmaster Quest
            var taskmasterQuest = TaskmasterService.GetPlayerTask(btPlayer);
            if (taskmasterQuest != null)
            {
                string location = "Unknown";
                if (TaskmasterService.IsTaskmasterActive && TaskmasterService.ActiveTaskmasterBt != null)
                {
                    location = TaskmasterService.ActiveTaskmasterBt.Realm switch
                    {
                        eRealm.Albion => "Albion",
                        eRealm.Midgard => "Midgard",
                        eRealm.Hibernia => "Hibernia",
                        _ => "Unknown"
                    };
                }
                else
                {
                    location = "Inactive";
                }

                message.Append($"Taskmaster: {taskmasterQuest.CurrentTaskPoints}/{TaskmasterQuest.MAX_TASK_POINTS} points | {taskmasterQuest.GroupSizeAtTaskStart} group | Location: {location}");
            }
            else
            {
                message.Append("Taskmaster: No active assignment");
            }

            DisplayMessage(client, message.ToString());
        }
    }
}