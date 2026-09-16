using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.AI.Brain;
using DOL.GS.Keeps;
using DOL.Logging;
using OpenDAoC.Pathing;
using static DOL.GS.GameNPC;

namespace DOL.GS.Commands
{
    [Cmd(
        "&fixnpcspawn",
        ePrivLevel.Admin,
        "Fix NPC positions and spawn points using navmesh.",
        "/fixnpcspawn [target|visible|zone|region|regionguards|director|world] <SnapDown> <SnapUp> <DryRun(true(default)/false)>",
        "/fixnpcspawn goto <index> - Teleport to a fixed NPC from the last run",
        "/fixnpcspawn result <page|clear> - Print results (2k per page) or clear memory")]
    public class FixNpcSpawnCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private const int PAGE_SIZE = 2000;

        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private static List<FixResult> _results;

        public void OnCommand(GameClient client, string[] args)
        {
            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            string subCommand = args[1].ToLower();

            if (subCommand is "goto")
            {
                ProcessTeleportSubCommand(client, args);
                return;
            }

            if (subCommand is "result")
            {
                ProcessResultSubCommand(client, args);
                return;
            }

            string scope = subCommand;
            float snapDown = 4096f;
            float snapUp = 4096f;
            bool dryRun = true;

            if (args.Length > 2)
                _ = float.TryParse(args[2], out snapDown);

            if (args.Length > 3)
                _ = float.TryParse(args[3], out snapUp);

            if (args.Length > 4)
                _ = bool.TryParse(args[4], out dryRun);

            if (_results == null)
                _results = new();
            else
                _results.Clear();

            Log(client, $"==== FixNpcSpawn: {scope.ToUpper()} ({nameof(snapDown)}: {snapDown}, {nameof(snapUp)}: {snapUp}, {nameof(dryRun)}: {dryRun}) ====");

            List<GameNPC> npcsToProcess = GetNpcsByScope(client, scope);

            if (npcsToProcess == null || npcsToProcess.Count == 0)
            {
                DisplayMessage(client, "No NPCs found for the selected scope.");
                return;
            }

            ProcessNpcs(client, npcsToProcess, snapDown, snapUp, dryRun);
        }

        private void ProcessTeleportSubCommand(GameClient client, string[] args)
        {
            if (_results == null || _results.Count == 0)
            {
                DisplayMessage(client, "No fix results in memory.");
                return;
            }

            if (args.Length < 3 || !int.TryParse(args[2], out int index))
            {
                DisplayMessage(client, "Invalid index.");
                return;
            }

            if (index < 0 || index >= _results.Count)
            {
                DisplayMessage(client, $"Index out of range. Valid range: 0 - {_results.Count - 1}");
                return;
            }

            FixResult result = _results[index];

            client.Player.MoveTo(
                result.Zone.ZoneRegion.ID,
                (int) Math.Round(result.NewPos.X),
                (int) Math.Round(result.NewPos.Y),
                (int) Math.Round(result.NewPos.Z),
                result.Npc.Heading);

            DisplayMessage(client, $"Teleported to result #{index}: {result.Npc.Name} in {result.Zone.Description}.");
        }

        private void ProcessResultSubCommand(GameClient client, string[] args)
        {
            if (_results == null || _results.Count == 0)
            {
                DisplayMessage(client, "No fix results in memory.");
                return;
            }

            string param = args.Length > 2 ? args[2].ToLower() : "1";

            if (param is "clear")
            {
                _results = null;
                DisplayMessage(client, "Cleared results.");
                return;
            }

            if (!int.TryParse(param, out int page))
                page = 1;

            int totalCount = _results.Count;
            int totalPages = (int) Math.Ceiling((double) totalCount / PAGE_SIZE);
            page = Math.Clamp(page, 1, totalPages);
            int startIndex = (page - 1) * PAGE_SIZE;
            int endIndex = Math.Min(startIndex + PAGE_SIZE, totalCount);

            DisplayMessage(client, $"==== Results Page {page}/{totalPages} (Total: {totalCount}) ====");

            for (int i = startIndex; i < endIndex; i++)
            {
                FixResult result = _results[i];
                DisplayResult(client, i, result);
            }

            if (page < totalPages)
                DisplayMessage(client, $"Type '/fixnpcspawn result {page + 1}' for the next page.");
        }

        private List<GameNPC> GetNpcsByScope(GameClient client, string scope)
        {
            GamePlayer player = client.Player;
            List<GameNPC> list = GameLoop.GetListForTick<GameNPC>();

            switch (scope)
            {
                case "target":
                {
                    if (player.TargetObject is GameNPC targetNpc)
                        list.Add(targetNpc);
                    else
                        DisplayMessage(client, "Your target is not an NPC.");

                    break;
                }
                case "visible":
                {
                    foreach (GameNPC npc in player.GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        list.Add(npc);

                    break;
                }
                case "zone":
                {
                    if (player.CurrentZone != null)
                        list.AddRange(GetZoneNpcs(player.CurrentZone));

                    break;
                }
                case "region":
                {
                    if (player.CurrentRegion != null)
                    {
                        foreach (Zone zone in player.CurrentRegion.Zones)
                            list.AddRange(GetZoneNpcs(zone));
                    }

                    break;
                }
                case "regionguards":
                {
                    if (client.Player.CurrentRegion != null)
                        list.AddRange(GetKeepGuardsOfRegion(client.Player.CurrentRegion.ID));

                    break;
                }
                case "director":
                {
                    List<GameNPC> worldNpcs = WorldMgr.GetAllNPCs();

                    for (int i = 0; i < worldNpcs.Count; i++)
                    {
                        GameNPC npc = worldNpcs[i];

                        if (npc?.Brain is NpcDirectorBrain)
                            list.Add(npc);
                    }

                    break;
                }
                case "world":
                {
                    foreach (Region region in WorldMgr.GetAllRegions())
                    {
                        foreach (Zone zone in region.Zones)
                            list.AddRange(GetZoneNpcs(zone));
                    }

                    break;
                }
                default:
                {
                    DisplayMessage(client, $"Unknown scope '{scope}'.");
                    return null;
                }
            }

            return list;
        }

        private static List<GameNPC> GetKeepGuardsOfRegion(ushort regionID)
        {
            List<GameNPC> list = GameLoop.GetListForTick<GameNPC>();

            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(regionID))
            {
                if (keep?.Guards == null)
                    continue;

                foreach (GameKeepGuard guard in keep.Guards.Values)
                    list.Add(guard);
            }

            return list;
        }

        private static List<GameNPC> GetZoneNpcs(Zone zone)
        {
            return zone.GetNPCsOfZone([eRealm.None, eRealm.Albion, eRealm.Midgard, eRealm.Hibernia], 0, 0, 0, 0, false);
        }

        private void ProcessNpcs(GameClient client, List<GameNPC> npcs, float snapDown, float snapUp, bool dryRun)
        {
            int processed = 0;
            int fixedCount = 0;
            bool hasScriptedNpc = false;

            foreach (GameNPC npc in npcs)
            {
                processed++;

                if (ShouldNpcBeExcluded(npc))
                    continue;

                Zone zone = npc.CurrentZone;

                if (zone == null || !zone.IsPathfindingEnabled)
                    continue;

                FixResult result = CheckAndFixNpc(zone, npc, snapDown, snapUp, dryRun);

                if (result != null)
                {
                    if (result.IsScripted)
                        hasScriptedNpc = true;

                    if (fixedCount < PAGE_SIZE)
                        DisplayResult(client, fixedCount, result);

                    _results.Add(result);
                    fixedCount++;
                }
            }

            Log(client, $"Scanned {processed} NPCs. Issues found: {fixedCount}.");

            if (fixedCount > 0)
                DisplayMessage(client, $"Total results: {_results.Count}. Type '/fixnpcspawn result <page>' to view details or '/fixnpcspawn goto <index>' to teleport.");

            if (hasScriptedNpc)
                DisplayMessage(client, "Notice: Scripted NPCs will not be moved by this command and must be fixed in the code.");
        }

        private static FixResult CheckAndFixNpc(
            Zone zone,
            GameNPC npc,
            float snapMaxDistanceDown,
            float snapMaxDistanceUp,
            bool dryRun)
        {
            Point3D spawnPoint = npc.SpawnPoint;
            Vector3 pos = new(spawnPoint.X, spawnPoint.Y, spawnPoint.Z);
            EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;

            Vector3? fixedPos = CalculateFixedPosition(zone, pos, snapMaxDistanceDown, snapMaxDistanceUp, filters);

            if (!fixedPos.HasValue)
                return null;

            float distance = (pos - fixedPos.Value).Length();

            if (distance < 16f)
                return null;

            if (!dryRun && !npc.LoadedFromScript)
            {
                npc.MoveInRegion(
                    zone.ZoneRegion.ID,
                    (int) Math.Round(fixedPos.Value.X),
                    (int) Math.Round(fixedPos.Value.Y),
                    (int) Math.Round(fixedPos.Value.Z),
                    npc.SpawnHeading);
                npc.SpawnPoint = new(npc);
                npc.SaveIntoDatabase();
            }

            return new()
            {
                Npc = npc,
                OriginalPos = pos,
                NewPos = fixedPos.Value,
                Zone = zone,
                Distance = distance,
                IsScripted = npc.LoadedFromScript
            };
        }

        private void DisplayResult(GameClient client, int index, FixResult result)
        {
            string scriptedTag = result.IsScripted ? " [Scripted]" : string.Empty;
            DisplayMessage(client, $"[{index}]:{scriptedTag} {result.Npc.Name} (Dist: {result.Distance:F1}) in {result.Zone.Description}");
        }

        private static Vector3? CalculateFixedPosition(
            Zone zone,
            Vector3 pos,
            float snapMaxDistanceDown,
            float snapMaxDistanceUp,
            EDtPolyFlags[] filters)
        {
            Vector3? posDown = null;
            Vector3? posUp = null;

            if (snapMaxDistanceDown > 0)
                posDown = PathfindingProvider.Instance.GetFloorBeneath(zone, pos, snapMaxDistanceDown, filters);

            if (snapMaxDistanceUp > 0)
                posUp = PathfindingProvider.Instance.GetRoofAbove(zone, pos, snapMaxDistanceUp, filters);

            if (posDown.HasValue && posUp.HasValue)
            {
                float distDown = Vector3.DistanceSquared(pos, posDown.Value);
                float distUp = Vector3.DistanceSquared(pos, posUp.Value);

                return distDown <= distUp ? posDown : posUp;
            }

            return posDown ?? posUp;
        }

        private static bool ShouldNpcBeExcluded(GameNPC npc)
        {
            return npc == null ||
                (npc.Flags & (eFlags.FLYING | eFlags.SWIMMING)) != 0 ||
                npc is GameConsignmentMerchant ||
                npc.InHouse ||
                npc is not GameKeepGuard && npc.Brain is not NpcDirectorBrain && npc.RespawnInterval == 0;
        }

        private void Log(GameClient client, string message)
        {
            if (log.IsInfoEnabled)
                log.Info(message);

            DisplayMessage(client, message);
        }

        private class FixResult
        {
            public GameNPC Npc;
            public Vector3 OriginalPos;
            public Vector3 NewPos;
            public Zone Zone;
            public float Distance;
            public bool IsScripted;
        }
    }
}
