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

using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using WebSocketSharp.Server;

namespace DOL.GS.Commands
{
    [Cmd(
        "&genq",
        ePrivLevel.Admin,
        "genq.",
        "genq"
        )]
    public class genqhandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            player.Out.SendMessage($"generating", eChatType.CT_Say, eChatLoc.CL_ChatWindow);
            
            var newQuests = GameLoopAsyncHelper.GetResult(QuestGenTimer.TryGenerate(1, player, player.TargetObject as GameNPC));
            player.Out.SendMessage($"Generated {newQuests.Count} quests", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            foreach (RewardQuestTemplate quest in newQuests)
            {
                player.Out.SendMessage($"{quest.Name} Level {quest.Level} Starts at {quest.Givers[0]?.Name} in {quest.Givers[0]?.CurrentZone.Description}, {quest.Goals.Count} steps", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                foreach (var step in quest.Goals)
                {
                    player.Out.SendMessage($"step: {step.Description} id: {step.ID}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                }
                player.Out.SendMessage($"REwards: {quest.OptionalRewards.Count} {string.Join(',', quest.OptionalRewards.Select(a => a.Name))}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

            }
            player.Out.SendMessage($" ", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            

        }
    }
}
