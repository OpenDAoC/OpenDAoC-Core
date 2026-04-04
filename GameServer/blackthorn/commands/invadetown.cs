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

using BlackthornLauncher;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using log4net;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using WebSocketSharp.Server;

namespace DOL.GS.Commands
{
    [Cmd(
        "&invadetown",
        ePrivLevel.Admin,
        "invadetown.",
        "invadetown"
        )]
    public class invadetownhandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            List<GameNPC> friendlyNPCs = player.GetNPCsInRadius(5000).Where(a => !a.Flags.HasFlag(GameNPC.eFlags.PEACE) && !GameServer.ServerRules.IsAllowedToAttack(player, a, true)).ToList();
            List<GameNPC> enemyNPCs = player.GetNPCsInRadius(15000).Where(a => GameServer.ServerRules.IsAllowedToAttack(player, a, true)).ToList();

            if (player.TargetObject != null && player.TargetObject is GameNPC)
            {
                enemyNPCs = new List<GameNPC>()
                {
                    player.TargetObject as GameNPC
                };
            }
            foreach (GameNPC enemy in enemyNPCs)//.Take(25))
            {
                StandardMobBrain brain = enemy.Brain as StandardMobBrain;
                if (brain == null) continue;

                if (enemy.Brain is StandardMobBrain b && b.HasAggro) continue;
                GameNPC npc = friendlyNPCs[Util.Random(0, friendlyNPCs.Count - 1)];
                if (!GameServer.ServerRules.IsAllowedToAttack(enemy, npc, true))
                {

                   // player.Out.SendMessage($"cant ttack {enemy.Name} to kill {npc.Name}", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                }
                else
                {
                   // player.Out.SendMessage($"Wow, sent  {enemy.Name} to kill {npc.Name}", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                }
                brain.AddToAggroList(npc, 10000);
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                npc.WalkTo(new Point3D(npc.X, npc.Y, npc.Z), npc.MaxSpeed);
            }
            player.Out.SendMessage($"Wow, sent {enemyNPCs.Count} enemy npcs", eChatType.CT_Items, eChatLoc.CL_ChatWindow);


        }
    }
}