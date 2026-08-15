using System;
using System.Collections.Generic;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&exploredebug",
        ePrivLevel.Admin,
        "Dumps the live sources behind a zone's exploration total so areas/named counts can be reconciled",
        "/exploredebug - Summarise the zone you are standing in",
        "/exploredebug <zoneId> - Summarise the given zone",
        "/exploredebug areas [zoneId] - List every counted exploration area",
        "/exploredebug named [zoneId] - List every named roster entry")]
    public class ExploreDebugCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int NamedProximityRange = 10000;

        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player is not BTPlayer player)
            {
                return;
            }

            string mode = "summary";
            int zoneArgIndex = 1;

            if (args.Length > 1 && !ushort.TryParse(args[1], out _))
            {
                mode = args[1].ToLowerInvariant();
                zoneArgIndex = 2;

                if (mode is not ("areas" or "named"))
                {
                    DisplaySyntax(client);
                    return;
                }
            }

            Zone zone;
            if (args.Length > zoneArgIndex)
            {
                if (!ushort.TryParse(args[zoneArgIndex], out ushort zoneId))
                {
                    DisplaySyntax(client);
                    return;
                }

                zone = WorldMgr.GetZone(zoneId);
                if (zone == null)
                {
                    Send(client, $"No zone with id {zoneId}.");
                    return;
                }
            }
            else
            {
                zone = player.CurrentZone;
                if (zone == null)
                {
                    Send(client, "You are not in a zone.");
                    return;
                }
            }

            switch (mode)
            {
                case "areas":
                    ShowAreas(client, player, zone);
                    break;
                case "named":
                    ShowNamed(client, player, zone);
                    break;
                default:
                    ShowSummary(client, player, zone);
                    break;
            }
        }

        private void ShowSummary(GameClient client, BTPlayer player, Zone zone)
        {
            Send(client, $"=== Exploration totals for {zone.Description} (zone {zone.ID}, region {zone.ZoneRegion?.ID}) ===");

            if (zone.IsDungeon)
            {
                Send(client, "Dungeon zone: area progress is a single flag, not the area index.");
            }

            int countedAreas = ExplorationAreaControllerNPC.GetAreaCountForZone(zone.ID);
            List<ExplorationAreaControllerNPC> areas = ExplorationAreaControllerNPC.GetAreasForZone(zone.ID);
            (int namedCurrent, int namedMax) = ExplorationProgressService.GetNamedProgress(player, zone.ID);
            ExploreZoneProgress areaProgress = ExplorationAreaControllerNPC.BuildAreaProgressForZone(zone.ID, player.ExploreList);

            Send(client, $"Areas: {areaProgress.current}/{areaProgress.max} (counter {countedAreas}, indexed objects {areas.Count})");
            Send(client, $"Named: {namedCurrent}/{namedMax}");
            Send(client, $"Combined (what the launcher shows): {areaProgress.current + namedCurrent}/{areaProgress.max + namedMax}");

            if (countedAreas != areas.Count)
            {
                Send(client, $"! Area counter disagrees with the indexed objects ({countedAreas} vs {areas.Count}).");
            }

            int missingAreaIds = 0;
            for (int i = 0; i < areas.Count; i++)
            {
                if (string.IsNullOrEmpty(areas[i].InternalID))
                {
                    missingAreaIds++;
                }
            }

            if (missingAreaIds > 0)
            {
                Send(client, $"! {missingAreaIds} area(s) have no InternalID: they raise max but can never be discovered.");
            }

            int suspectNamed = 0;
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> roster = ExplorationProgressService.GetNamedRosterForZone(zone.ID);
            for (int i = 0; i < roster.Count; i++)
            {
                if (DescribeNamedSuspicion(zone.ID, roster[i]) != null)
                {
                    suspectNamed++;
                }
            }

            if (suspectNamed > 0)
            {
                Send(client, $"! {suspectNamed} named roster entry(s) would not qualify as named right now - use /exploredebug named {zone.ID}.");
            }
        }

        private void ShowAreas(GameClient client, BTPlayer player, Zone zone)
        {
            List<ExplorationAreaControllerNPC> areas = ExplorationAreaControllerNPC.GetAreasForZone(zone.ID);
            Send(client, $"=== {areas.Count} exploration area(s) in {zone.Description} (counter says {ExplorationAreaControllerNPC.GetAreaCountForZone(zone.ID)}) ===");

            for (int i = 0; i < areas.Count; i++)
            {
                ExplorationAreaControllerNPC area = areas[i];
                string internalId = string.IsNullOrEmpty(area.InternalID) ? "<no InternalID - unreachable>" : area.InternalID;
                bool found = !string.IsNullOrEmpty(area.InternalID) && player.ExploreList?.Contains(area.InternalID) == true;
                int range = area.Brain is StandardMobBrain brain ? brain.AggroRange : 0;
                Send(client, $"{i + 1,2}. [{(found ? "x" : " ")}] {area.Name} @ {area.X},{area.Y} r{range} {internalId}");
            }
        }

        private void ShowNamed(GameClient client, BTPlayer player, Zone zone)
        {
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> roster = ExplorationProgressService.GetNamedRosterForZone(zone.ID);
            (int namedCurrent, int namedMax) = ExplorationProgressService.GetNamedProgress(player, zone.ID);
            Send(client, $"=== {roster.Count} named roster entry(s) in {zone.Description}, counting for max {namedMax} ===");

            for (int i = 0; i < roster.Count; i++)
            {
                ExplorationProgressService.NamedRosterEntry entry = roster[i];
                bool killed = !string.IsNullOrEmpty(entry.KillExploreKey) && player.ExploreList?.Contains(entry.KillExploreKey) == true;
                string suspicion = DescribeNamedSuspicion(zone.ID, entry);
                string suffix = suspicion == null ? string.Empty : $"  <- {suspicion}";
                Send(client, $"{i + 1,2}. [{(killed ? "x" : " ")}] {entry.Name} @ {entry.X},{entry.Y} {entry.InternalID}{suffix}");
            }

            Send(client, $"Player progress: {namedCurrent}/{namedMax}");
        }

        /// <summary>
        /// IsNamed is latched once in OnAfterAddToWorld and the roster never drops entries, so a mob can sit in
        /// the roster long after it would stop qualifying. Re-run the heuristic and report why an entry looks stale.
        /// </summary>
        private static string DescribeNamedSuspicion(ushort zoneId, ExplorationProgressService.NamedRosterEntry entry)
        {
            GameNPC npc = entry.Npc ?? WorldMgr.GetNPCByInternalID(entry.InternalID);

            if (npc == null)
            {
                return "no live NPC for this InternalID";
            }

            if (npc.ObjectState != GameObject.eObjectState.Active)
            {
                return "NPC is not active in the world";
            }

            if (npc.CurrentZone == null)
            {
                return "NPC has no current zone";
            }

            if (npc.CurrentZone.ID != zoneId)
            {
                return $"NPC is now in zone {npc.CurrentZone.ID}, not {zoneId}";
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
            {
                return "NPC is PEACE flagged";
            }

            List<GameNPC> near = npc.GetNPCsInRadius(NamedProximityRange);
            int sameNamed = 0;
            for (int i = 0; i < near.Count; i++)
            {
                GameNPC other = near[i];
                if (other != npc
                    && !other.Flags.HasFlag(GameNPC.eFlags.PEACE)
                    && string.Equals(other.Name, npc.Name, StringComparison.OrdinalIgnoreCase))
                {
                    sameNamed++;
                }
            }

            if (sameNamed > 0)
            {
                return $"{sameNamed} same-named NPC(s) within {NamedProximityRange}: it is a pack mob, not a named";
            }

            return null;
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
