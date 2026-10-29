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

            int missingAreaIds = 0;
            HashSet<string> uniqueAreaIds = new(StringComparer.Ordinal);
            for (int i = 0; i < areas.Count; i++)
            {
                if (string.IsNullOrEmpty(areas[i].InternalID))
                {
                    missingAreaIds++;
                }
                else
                {
                    uniqueAreaIds.Add(areas[i].InternalID);
                }
            }

            if (missingAreaIds > 0)
            {
                Send(client, $"! {missingAreaIds} area object(s) have no InternalID and are excluded from the completion total.");
            }

            int duplicateAreaIds = areas.Count - missingAreaIds - uniqueAreaIds.Count;
            if (duplicateAreaIds > 0)
            {
                Send(client, $"! {duplicateAreaIds} area object(s) reuse an InternalID; each distinct ID counts once.");
            }

            int mismatchedNamed = 0;
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> roster = ExplorationProgressService.GetNamedRosterForZone(zone.ID);
            for (int i = 0; i < roster.Count; i++)
            {
                if (DescribeNamedMismatch(zone.ID, roster[i]) != null)
                {
                    mismatchedNamed++;
                }
            }

            if (mismatchedNamed > 0)
            {
                Send(client, $"! {mismatchedNamed} named roster entry(s) disagree with the live world - use /exploredebug named {zone.ID}.");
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
                string mismatch = DescribeNamedMismatch(zone.ID, entry);
                string suffix = mismatch != null ? $"  <- {mismatch}" : entry.Npc == null ? "  (dead or not spawned)" : string.Empty;
                Send(client, $"{i + 1,2}. [{(killed ? "x" : " ")}] {entry.Name} @ {entry.X},{entry.Y} {entry.InternalID}{suffix}");
            }

            Send(client, $"Player progress: {namedCurrent}/{namedMax}");
        }

        /// <summary>
        /// The roster is built from the authored Mob.IsNamed rows at startup, so an entry having no live
        /// NPC just means the mob is dead or awaiting respawn - that is normal and costs the player nothing.
        /// Report only the cases where the live world contradicts the authored data.
        /// </summary>
        private static string DescribeNamedMismatch(ushort zoneId, ExplorationProgressService.NamedRosterEntry entry)
        {
            GameNPC npc = entry.Npc;

            if (npc == null)
            {
                return null;
            }

            if (!npc.IsNamed)
            {
                return "live NPC is not flagged named: Mob.IsNamed was changed without a restart";
            }

            if (npc.CurrentZone != null && npc.CurrentZone.ID != zoneId)
            {
                return $"NPC is now in zone {npc.CurrentZone.ID}, not {zoneId}: the roster uses its spawn point";
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
            {
                return "NPC is PEACE flagged but is on the named roster";
            }

            return null;
        }

        private static void Send(GameClient client, string message)
        {
            client.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
