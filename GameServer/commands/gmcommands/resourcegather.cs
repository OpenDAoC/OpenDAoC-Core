using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Scripts;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&resourcegather",
        ePrivLevel.GM,
        "Resource gathering node commands",
        "/resourcegather spawn - Ensure keep reforge resource nodes are spawned in each configured frontier zone",
        "/resourcegather spawn <auto|ore|wood|leather|herb> [nodesPerMob] [mobRadius] [spawnRadius] - Spawn resource nodes around nearby mobs",
        "/resourcegather target <auto|ore|wood|leather|herb> [count] [spawnRadius] - Spawn resource nodes around the targeted mob",
        "/resourcegather giveresources - Give yourself 5 of each keep reforge frontier resource",
        "/resourcegather finishall - Finish all cooking keep reforge orders",
        "/resourcegather finishmine - Finish your cooking keep reforge orders",
        "/resourcegather despawnall - Admin only: delete every resource node from the world and database",
        "/resourcegather nearest [maxRadius] - Admin only: jump to the nearest active resource node in this region",
        "/resourcegather info - Show resource node info for the targeted node")]
    public class ResourceGatherCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (client?.Player == null)
                return;

            if (!Properties.ENABLE_KEEP_REFORGE)
            {
                client.Out.SendMessage("Resource gathering is disabled by the enable_keep_reforge server property.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (args.Length < 2)
            {
                DisplaySyntax(client);
                return;
            }

            switch (args[1].ToLowerInvariant())
            {
                case "spawn":
                    SpawnAroundNearbyMobs(client, args);
                    break;
                case "target":
                    SpawnAroundTarget(client, args);
                    break;
                case "giveresources":
                    GiveResources(client);
                    break;
                case "finishall":
                    FinishAll(client);
                    break;
                case "finishmine":
                    FinishMine(client);
                    break;
                case "despawnall":
                    DespawnAll(client);
                    break;
                case "info":
                    ShowInfo(client);
                    break;
                case "nearest":
                case "jump":
                    JumpToNearestNode(client, args);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void SpawnAroundNearbyMobs(GameClient client, string[] args)
        {
            if (args.Length == 2)
            {
                int changed = ResourceGatheringSpawner.ReconcileKeepReforgeFrontierResources();
                client.Out.SendMessage($"Reconciled keep reforge resource nodes across frontier zones. Changed {changed} node(s).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!TryParseKind(client, args, 2, out ResourceGatheringKind? kind))
                return;

            int nodesPerMob = GetInt(args, 3, 1, 1, 10);
            int mobRadius = GetInt(args, 4, 2500, 250, 10000);
            int spawnRadius = GetInt(args, 5, 900, 200, 5000);

            List<GameNPC> mobs = client.Player.GetNPCsInRadius((ushort)Math.Min(ushort.MaxValue, mobRadius))
                .Where(mob => mob != null && mob.Realm == eRealm.None)
                .ToList();

            int spawned = ResourceGatheringSpawner.SpawnAroundMobs(mobs, kind, nodesPerMob, spawnRadius);
            client.Out.SendMessage($"Spawned {spawned} resource nodes around {mobs.Count} nearby mobs.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void SpawnAroundTarget(GameClient client, string[] args)
        {
            if (client.Player.TargetObject is not GameNPC mob)
            {
                client.Out.SendMessage("You must target a mob.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!TryParseKind(client, args, 2, out ResourceGatheringKind? kind))
                return;

            int count = GetInt(args, 3, 3, 1, 25);
            int spawnRadius = GetInt(args, 4, 900, 200, 5000);

            int spawned = ResourceGatheringSpawner.SpawnAroundMobs([mob], kind, count, spawnRadius);
            client.Out.SendMessage($"Spawned {spawned} resource nodes around {mob.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void GiveResources(GameClient client)
        {
            if (client?.Player == null)
                return;

            int albionGiven = GiveResource(client, eRealm.Albion);
            int midgardGiven = GiveResource(client, eRealm.Midgard);
            int hiberniaGiven = GiveResource(client, eRealm.Hibernia);

            client.Out.SendMessage(
                $"Granted keep reforge resources: {albionGiven} Highland Lumber, {midgardGiven} Runic Ore, {hiberniaGiven} Verdant Fiber.",
                eChatType.CT_System,
                eChatLoc.CL_SystemWindow);
        }

        private static int GiveResource(GameClient client, eRealm realm)
        {
            KeepReforgeService.TryGiveFrontierResource(
                client.Player,
                realm,
                KeepReforgeService.FrontierResourceCarryCap,
                out int given);

            return given;
        }

        private static void FinishAll(GameClient client)
        {
            List<string> completed = KeepReforgeService.DebugFinishAllCookingOrders();
            SendFinishedOrders(client, completed, "No cooking keep reforge orders were found.");
        }

        private static void FinishMine(GameClient client)
        {
            if (client.Player is not BTPlayer player)
            {
                client.Out.SendMessage("Only Blackthorn players can finish keep reforge orders.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<string> completed = KeepReforgeService.DebugFinishCookingOrdersForOwner(player);
            SendFinishedOrders(client, completed, "You have no cooking keep reforge orders.");
        }

        private static void SendFinishedOrders(GameClient client, List<string> completed, string emptyMessage)
        {
            if (completed.Count == 0)
            {
                client.Out.SendMessage(emptyMessage, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            client.Out.SendMessage($"Finished {completed.Count} cooking keep reforge order(s):", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            foreach (string line in completed)
                client.Out.SendMessage(line, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void DespawnAll(GameClient client)
        {
            if (client.Account.PrivLevel < (uint)ePrivLevel.Admin)
            {
                client.Out.SendMessage("Only admins can despawn all resource nodes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<ResourceGatheringNode> loadedNodes = WorldMgr.GetAllRegions()
                .SelectMany(region => region.Objects.OfType<ResourceGatheringNode>())
                .Distinct()
                .ToList();

            int loadedDeleted = 0;
            foreach (ResourceGatheringNode node in loadedNodes)
            {
                node.Delete();
                node.DeleteFromDatabase();
                loadedDeleted++;
            }

            IList<DbWorldObject> databaseNodes = GameServer.Database.SelectObjects<DbWorldObject>(
                DB.Column("ClassType").IsEqualTo(typeof(ResourceGatheringNode).FullName)
                    .Or(DB.Column("LootTableName").IsLike("resource|%")));

            int databaseDeleted = databaseNodes?.Count ?? 0;
            if (databaseDeleted > 0)
                GameServer.Database.DeleteObject(databaseNodes);

            client.Out.SendMessage($"Deleted {loadedDeleted} loaded resource node(s) and {databaseDeleted} database resource node row(s).", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void JumpToNearestNode(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (client.Account.PrivLevel < (uint)ePrivLevel.Admin)
            {
                client.Out.SendMessage("Only admins can jump to resource nodes.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            if (player.CurrentRegion == null)
            {
                client.Out.SendMessage("You are not in a loaded region.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int maxRadius = GetInt(args, 2, 0, 0, int.MaxValue);
            ResourceGatheringNode nearest = player.CurrentRegion.Objects
                .OfType<ResourceGatheringNode>()
                .Where(node => node.ObjectState == GameObject.eObjectState.Active)
                .Where(node => maxRadius <= 0 || node.GetDistanceTo(player) <= maxRadius)
                .OrderBy(node => node.GetDistanceTo(player))
                .FirstOrDefault();

            if (nearest == null)
            {
                string radiusText = maxRadius > 0 ? $" within {maxRadius} units" : string.Empty;
                client.Out.SendMessage($"No active resource nodes found in this region{radiusText}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int distance = nearest.GetDistanceTo(player);
            player.MoveTo(nearest.CurrentRegionID, nearest.X, nearest.Y, nearest.Z, nearest.Heading);
            client.Out.SendMessage($"Jumped to {nearest.Name} ({nearest.ResourceKind}, tier {nearest.ResourceTier}) at {nearest.CurrentRegionID} {nearest.X}, {nearest.Y}, {nearest.Z}. Distance was {distance}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static void ShowInfo(GameClient client)
        {
            if (client.Player.TargetObject is not ResourceGatheringNode node)
            {
                client.Out.SendMessage("You must target a resource gathering node.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            List<string> info =
            [
                $"Name: {node.Name}",
                $"Kind: {node.ResourceKind}",
                $"Tier: {node.ResourceTier}",
                $"Yield: {node.YieldCountMin}-{node.YieldCountMax}",
                $"Gather time: {node.GatherSeconds}s",
                $"Respawn: {node.RespawnMinSeconds}-{node.RespawnMaxSeconds}s",
                $"Location: {node.CurrentRegionID} {node.X}, {node.Y}, {node.Z}",
                $"InternalID: {node.InternalID ?? "(unsaved)"}"
            ];

            client.Out.SendCustomTextWindow("Resource Node Info", info);
        }

        private static bool TryParseKind(GameClient client, string[] args, int index, out ResourceGatheringKind? kind)
        {
            kind = null;

            if (args.Length <= index)
            {
                client.Out.SendMessage("Missing resource kind. Use auto, ore, wood, leather, or herb.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            string raw = args[index].ToLowerInvariant();
            if (raw is "auto" or "all")
                return true;

            raw = raw switch
            {
                "mining" or "mine" or "metal" => "ore",
                "timber" or "tree" or "trees" => "wood",
                "hide" or "hides" or "skin" or "skins" => "leather",
                "herbs" or "plant" or "plants" => "herb",
                _ => raw
            };

            if (Enum.TryParse(raw, true, out ResourceGatheringKind parsed))
            {
                kind = parsed;
                return true;
            }

            client.Out.SendMessage("Unknown resource kind. Use auto, ore, wood, leather, or herb.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private static int GetInt(string[] args, int index, int defaultValue, int min, int max)
        {
            if (args.Length <= index || !int.TryParse(args[index], out int value))
                return defaultValue;

            return Math.Clamp(value, min, max);
        }
    }
}
