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
using Blackthorn.GS;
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
        "invadetown",
        "invadetown stop"
        )]
    public class invadetownhandler : AbstractCommandHandler, ICommandHandler
    {
        private const int MaxInvadingMonsters = 250;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;

            if (player?.CurrentZone == null)
            {
                DisplayMessage(client, "You must be in a zone to invade a town.");
                return;
            }

            NPCArea_TownInfluence town = FindNearestTown(player);

            if (town == null)
            {
                DisplayMessage(client, "No town influence area was found in this region.");
                return;
            }

            if (args.Length > 1 && args[1].Equals("stop", StringComparison.OrdinalIgnoreCase))
            {
                StopTownInvasion(client, player, town);
                return;
            }

            ushort zoneId = town.CurrentZone?.ID ?? player.CurrentZone.ID;
            List<GameNPC> zoneNpcs = NpcMgr.GetNPCOfZoneID(zoneId).ToList();
            List<GameNPC> invadingMonsters = zoneNpcs
                .Where(npc => CanInvadeTown(npc, town, out _))
                .OrderBy(npc => npc.GetDistanceTo(town))
                .Take(MaxInvadingMonsters)
                .ToList();

            int assigned = 0;
            int defenders = 0;

            foreach (GameNPC npc in invadingMonsters)
            {
                StandardMobBrain brain = npc.Brain as StandardMobBrain;
                brain.AssignTownInvasion(town);
                assigned++;
            }

            foreach (GameNPC npc in town.GetNPCsInRadius(2500))
            {
                if (!CanDefendTown(npc, town))
                    continue;

                StandardMobBrain brain = npc.Brain as StandardMobBrain;
                brain.AssignTownDefense(town);
                defenders++;
            }

            int eligible = zoneNpcs.Count(npc => CanInvadeTown(npc, town, out _));
            int skipped = Math.Max(0, eligible - assigned);

            BroadcastTownInvasion(town, $"{town.Name} is under attack! Monsters throughout {town.CurrentZone?.Description ?? "the zone"} are converging on the town.");
            DisplayMessage(client, $"Town invasion started for {town.Name}. Assigned {assigned}/{eligible} eligible mobs from zone {zoneId}; capped at {MaxInvadingMonsters}. Town defenders: {defenders}.");
            log.Info($"Admin {player.Name} started town invasion for {town.Name} in zone {zoneId}. Assigned {assigned}/{eligible}, capped at {MaxInvadingMonsters}, defenders {defenders}, skipped by cap {skipped}.");
        }

        private void StopTownInvasion(GameClient client, BTPlayer admin, NPCArea_TownInfluence town)
        {
            ushort zoneId = town.CurrentZone?.ID ?? admin.CurrentZone.ID;
            int stopped = 0;

            foreach (GameNPC npc in NpcMgr.GetNPCOfZoneID(zoneId))
            {
                if (npc?.Brain is not StandardMobBrain brain || !brain.IsAttackingTown)
                    continue;

                if (brain.TownInvasion?.Town != town)
                    continue;

                npc.StopAttack();
                npc.StopCurrentSpellcast();
                npc.TargetObject = null;
                npc.StopMoving();
                brain.ClearAggroList();
                brain.ClearTownInvasion(true);
                brain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                brain.NextThinkTick = GameLoop.GameLoopTime;
                stopped++;
            }

            int defendersStopped = 0;

            foreach (GameNPC npc in NpcMgr.GetNPCOfZoneID(zoneId))
            {
                if (npc?.Brain is not StandardMobBrain brain || !brain.IsDefendingTown)
                    continue;

                if (brain.TownDefense?.Town != town)
                    continue;

                npc.StopAttack();
                npc.StopCurrentSpellcast();
                npc.TargetObject = null;
                npc.StopMoving();
                brain.ClearAggroList();
                brain.ClearTownDefense(true);
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                brain.NextThinkTick = GameLoop.GameLoopTime;
                defendersStopped++;
            }

            BroadcastTownInvasion(town, $"The attack on {town.Name} has been called off. The monsters are retreating.");
            DisplayMessage(client, $"Town invasion stopped for {town.Name}. Sent {stopped} mobs back to spawn and released {defendersStopped} defenders.");
            log.Info($"Admin {admin.Name} stopped town invasion for {town.Name} in zone {zoneId}. Stopped {stopped} mobs and released {defendersStopped} defenders.");
        }

        private static NPCArea_TownInfluence FindNearestTown(GamePlayer player)
        {
            return NPCArea_TownInfluence.Towns
                .Where(town => town != null &&
                               town.ObjectState == GameObject.eObjectState.Active &&
                               town.CurrentRegionID == player.CurrentRegionID)
                .OrderBy(town => player.GetDistanceTo(town))
                .FirstOrDefault();
        }

        private static bool CanInvadeTown(GameNPC npc, NPCArea_TownInfluence town, out string reason)
        {
            reason = string.Empty;

            if (npc == null || town == null)
            {
                reason = "missing npc or town";
                return false;
            }

            if (npc == town || npc is NPCArea || npc is GameTaxi || npc is GameTrainingDummy)
            {
                reason = "utility npc";
                return false;
            }

            if (npc.ObjectState != GameObject.eObjectState.Active || !npc.IsAlive || npc.IsRespawning)
            {
                reason = "inactive";
                return false;
            }

            if (npc.CurrentZone == null || town.CurrentZone == null || npc.CurrentZone.ID != town.CurrentZone.ID)
            {
                reason = "wrong zone";
                return false;
            }

            if (npc.Realm != eRealm.None)
            {
                reason = "not a monster";
                return false;
            }

            if (npc.Brain is not StandardMobBrain)
            {
                reason = "unsupported brain";
                return false;
            }

            if (npc.Brain is IControlledBrain)
            {
                reason = "controlled npc";
                return false;
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE) ||
                npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET) ||
                npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME))
            {
                reason = "non-combat flag";
                return false;
            }

            if (npc.MaxSpeed <= 0)
            {
                reason = "immobile";
                return false;
            }

            return true;
        }

        private static bool CanDefendTown(GameNPC npc, NPCArea_TownInfluence town)
        {
            if (npc == null || town == null || npc == town)
                return false;

            if (npc is NPCArea or GameTaxi or GameTrainingDummy)
                return false;

            if (npc.ObjectState != GameObject.eObjectState.Active || !npc.IsAlive || npc.IsRespawning)
                return false;

            if (npc.Realm is not (>= eRealm.Albion and <= eRealm.Hibernia))
                return false;

            if (npc.Brain is not StandardMobBrain || npc.Brain is IControlledBrain)
                return false;

            if (npc.CurrentRegionID != town.CurrentRegionID)
                return false;

            if (npc.MaxSpeed <= 0)
                return false;

            return true;
        }

        private static void BroadcastTownInvasion(NPCArea_TownInfluence town, string message)
        {
            eRealm realm = town.GetNPCsInRadius(2500)
                .Where(npc => npc != null && npc.Realm is >= eRealm.Albion and <= eRealm.Hibernia)
                .Select(npc => npc.Realm)
                .FirstOrDefault();

            foreach (GamePlayer player in realm == eRealm.None
                         ? ClientService.Instance.GetPlayersOfZone(town.CurrentZone)
                         : ClientService.Instance.GetPlayersOfRealm(realm))
            {
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
