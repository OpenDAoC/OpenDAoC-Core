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
using Blackthorn.GS;

namespace DOL.GS.Commands
{
    [Cmd(
        "&share",
        ePrivLevel.Player,
        "Tries to share your quests with your group.",
        "/share"
        )]
    public class questsharehandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player.Group == null)
            {
                player.Out.SendMessage($"You need to be in a group to use this command!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }
            // Get all group members except the sender
            var groupMembers = player.Group.GetPlayersInTheGroup();
            var targetPlayers = groupMembers.Where(p => p is BTPlayer && p.ObjectId != player.ObjectId).Cast<BTPlayer>().ToList();
            if (player.Group == null)
            {
                player.Out.SendMessage($"You need to be in a group to use this command!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            var playerQuests = player.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).Select(a => a as PlayerRewardQuestProgress).Where(a => a.Step == 1).ToList();
            if (playerQuests.Count == 0)
            {
                player.Out.SendMessage($"You have no shareable quests! You can only share quests which are on the first step.", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                return;
            }

            int sharedCount = 0;
            foreach (var btPlayer in targetPlayers)
            {
                foreach (var quest in playerQuests)
                {
                    var existingQuest = btPlayer.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).Select(a => a as PlayerRewardQuestProgress).Where(a => a.ID == quest.ID).FirstOrDefault();
                    if (existingQuest != null)
                    {
                        continue; // Skip players who already have the quest
                    }
                    if (!quest.CheckQuestQualification(null, btPlayer))
                    {
                        player.Out.SendMessage($"{btPlayer.Name} can not receive {quest.Name}!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        btPlayer.Out.SendMessage($"You can not receive {quest.Name}!", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                        continue;
                    }
                    player.Out.SendMessage($"You have shared {quest.Name} with {btPlayer.Name}", eChatType.CT_System, eChatLoc.CL_ChatWindow);
                    btPlayer.Out.SendCustomDialog(
                                $"{player.Name} wants to share the quest '{quest.Name}' with you. Do you want to accept it?",
                                (p, response) =>
                                {
                                    BTPlayer btp = p as BTPlayer;
                                    var existingQuest = btp.QuestList.Keys.FirstOrDefault(a => a is PlayerRewardQuestProgress rq && rq.ID == quest.ID);
                                    if (existingQuest != null)
                                    {

                                        btp.Out.SendMessage($"You already have that quest!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                        return;

                                    }
                                    bool accepted = response == 0x01;
                                    if (accepted)
                                    {
                                        // Give the quest with 0 progress (silent mode)
                                        btp.GiveQuest(quest.ID, false, false);

                                        // Set progress to 0 for the first goal
                                        var newQuest = p.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).Select(a => a as PlayerRewardQuestProgress).Where(a => a.ID == quest.ID).FirstOrDefault();
                                        if (newQuest != null && newQuest.CurrentGoal != null)
                                        {
                                            newQuest.CurrentGoal.Current = 0;
                                            btp.OnQuestsChanged();
                                            btp.Out.SendQuestListUpdate();
                                        }

                                        btp.Out.SendMessage($"You have accepted the quest '{quest.Name}' from {player.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        player.Out.SendMessage($"{btp.Name} has accepted your quest share!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                    else
                                    {
                                        btp.Out.SendMessage($"You declined the quest '{quest.Name}'.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                        player.Out.SendMessage($"{btp.Name} declined your quest share.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    }
                                });

                    sharedCount++;
                }
            }

        }
    }
}