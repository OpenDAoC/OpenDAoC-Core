using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Scripts;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&resourcegather",
        ePrivLevel.GM,
        "Resource gathering node commands",
        "/resourcegather spawn <auto|ore|wood|leather|herb> [nodesPerMob] [mobRadius] [spawnRadius] - Spawn resource nodes around nearby mobs",
        "/resourcegather target <auto|ore|wood|leather|herb> [count] [spawnRadius] - Spawn resource nodes around the targeted mob",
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
                case "info":
                    ShowInfo(client);
                    break;
                default:
                    DisplaySyntax(client);
                    break;
            }
        }

        private static void SpawnAroundNearbyMobs(GameClient client, string[] args)
        {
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
