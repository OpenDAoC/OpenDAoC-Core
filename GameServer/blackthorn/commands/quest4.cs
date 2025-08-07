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

/*
 * Dynamic Quest Example - Creates an in-memory quest to kill 10 boars
 * 
 * Flow: Player kills boar -> EnemyKilled event -> TriggerManager checks -> Quest advances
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
    [Cmd("&quest4", ePrivLevel.Admin, "quest4.", "quest4")]
    public class quest4handler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
             
            
            var charQuest = new DbCharacterXRewardQuest(player.QuestPlayerID, 999999)
            {
                Count = 0,
                Step = 1,
                CustomPropertiesString = ""
            };

            // Create and configure dynamic quest
            var quest = new DynamicQuest(player, charQuest);
            quest.Name = "Boar Elimination";
            quest.QuestLogDescription = $"Slay some boars bro";
            DQRQuestGoal step1 = new DQRQuestGoal(player, null, quest)
            {
                Description = $"Slay some bars",
                Target = 10,
                Current = 0,
            };
            quest.Goals.Add(step1);
            // Setup kill trigger for quest progression
            var triggerId = $"dynamic" + System.Guid.NewGuid().ToString();
                
            var killTrigger = new DBTrigger()
            {
                OwnerType = ETriggerOwnerType.QuestStep.GetStringValue(),
                OwnerID = step1.ID.ToString(),
                Type = EPlayerAction.KillMob.GetStringValue(),
                CustomActionPredicate = "args => args.Target.Name == \"small boar\"",
                Target = "small boar",
                AllowAdd = true,
                ObjectId = triggerId
            };

            var advanceResult = new DBTriggerResult()
            {
                TriggerID = triggerId,
                Type = ETriggerResult.AdvanceQuestStep.ToString(),
                Data = step1.ID.ToString(),
                ObjectId = System.Guid.NewGuid().ToString()
            };

            var trigger = new Trigger(killTrigger, new List<DBTriggerResult> { advanceResult });
            trigger.Load();
            TriggerManager.AddTrigger(trigger);
            step1.Triggers.Add(trigger);

            var firstUncompleteStep =quest.Goals.OrderBy(A => A.GoalIndex).Where(A => A.Current < A.Target).FirstOrDefault();
            if (firstUncompleteStep != null)
            {
                quest.CurrentGoal = firstUncompleteStep;
                quest.CurrentGoal.Load();
            }
            Console.WriteLine($"Step1 id{step1.ID}");


            // Give quest to player
            player.AddQuest(quest);
            player.Out.SendMessage("You have been given the quest 'Boar Elimination' - Kill 10 boars!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
            player.OnQuestsChanged();
        }
    }
}