using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts
{
    public static class ResourceGatheringSpawner
    {
        private const int DefaultSpawnRadius = 900;
        private const int DefaultKeepSpawnRadius = 3200;
        private const int DefaultKeepMinDistance = 900;
        private const int DefaultMinDistance = 180;

        public static int SpawnAroundMobs(IEnumerable<GameNPC> mobs, ResourceGatheringKind? kind, int nodesPerMob, int radius = DefaultSpawnRadius, int respawnMinSeconds = 300, int respawnMaxSeconds = 1800)
        {
            if (!Properties.ENABLE_KEEP_REFORGE)
                return 0;

            if (mobs == null)
                return 0;

            int spawned = 0;
            foreach (GameNPC mob in mobs.Where(IsValidAnchorMob))
            {
                int tier = GetTierForMob(mob);
                for (int i = 0; i < nodesPerMob; i++)
                {
                    ResourceGatheringKind nodeKind = kind ?? PickKindForMob(mob);

                    ResourceGatheringNode node = CreateNodeNearMob(mob, nodeKind, tier, radius, respawnMinSeconds, respawnMaxSeconds);
                    if (node == null)
                        continue;

                    node.SaveIntoDatabase();
                    node.AddToWorld();
                    spawned++;
                }
            }

            return spawned;
        }

        public static int SpawnForKeepReforge(AbstractGameKeep keep, ResourceGatheringKind kind, int tier, int nodeCount, int radius = DefaultKeepSpawnRadius, int respawnMinSeconds = 180, int respawnMaxSeconds = 900)
        {
            if (!Properties.ENABLE_KEEP_REFORGE)
                return 0;

            if (keep == null || nodeCount <= 0)
                return 0;

            int spawned = 0;
            for (int i = 0; i < nodeCount; i++)
            {
                ResourceGatheringNode node = CreateNodeNearKeep(keep, kind, tier, radius, respawnMinSeconds, respawnMaxSeconds);
                if (node == null)
                    continue;

                node.SaveIntoDatabase();
                node.AddToWorld();
                spawned++;
            }

            return spawned;
        }

        public static ResourceGatheringNode CreateNodeNearMob(GameNPC mob, ResourceGatheringKind kind, int tier, int radius = DefaultSpawnRadius, int respawnMinSeconds = 300, int respawnMaxSeconds = 1800)
        {
            if (!IsValidAnchorMob(mob))
                return null;

            int distance = Util.Random(DefaultMinDistance, Math.Max(DefaultMinDistance, radius));
            int angle = Util.Random(0, 359);
            double radians = angle * Math.PI / 180d;

            ResourceGatheringNode node = new();
            node.Configure(kind, tier, 1, GetYieldMax(kind), respawnMinSeconds, respawnMaxSeconds);
            node.X = mob.X + (int)(Math.Cos(radians) * distance);
            node.Y = mob.Y + (int)(Math.Sin(radians) * distance);
            node.Z = mob.Z;
            node.Heading = (ushort)Util.Random(0, 4095);
            node.CurrentRegionID = mob.CurrentRegionID;
            node.Realm = eRealm.None;
            node.LoadedFromScript = false;
            return node;
        }

        public static ResourceGatheringNode CreateNodeNearKeep(AbstractGameKeep keep, ResourceGatheringKind kind, int tier, int radius = DefaultKeepSpawnRadius, int respawnMinSeconds = 180, int respawnMaxSeconds = 900)
        {
            if (keep == null || keep.Region <= 0)
                return null;

            int distance = Util.Random(DefaultKeepMinDistance, Math.Max(DefaultKeepMinDistance, radius));
            int angle = Util.Random(0, 359);
            double radians = angle * Math.PI / 180d;

            ResourceGatheringNode node = new();
            node.Configure(kind, tier, 1, GetYieldMax(kind), respawnMinSeconds, respawnMaxSeconds);
            node.BindToKeep(keep.KeepID, keep.Name);
            node.X = keep.X + (int)(Math.Cos(radians) * distance);
            node.Y = keep.Y + (int)(Math.Sin(radians) * distance);
            node.Z = keep.Z;
            node.Heading = (ushort)Util.Random(0, 4095);
            node.CurrentRegionID = keep.Region;
            node.Realm = eRealm.None;
            node.LoadedFromScript = false;
            return node;
        }

        private static bool IsValidAnchorMob(GameNPC mob)
        {
            return mob != null
                && mob.ObjectState == GameObject.eObjectState.Active
                && mob.CurrentRegionID > 0
                && mob.Level > 0
                && mob.Realm == eRealm.None
                && mob.Brain is StandardMobBrain
                && mob.Brain is not IControlledBrain;
        }

        private static ResourceGatheringKind PickKindForMob(GameNPC mob)
        {
            string name = mob.Name?.ToLowerInvariant() ?? string.Empty;
            int bodyType = mob.BodyType;

            if (bodyType is 4 or 5 or 6 or 7 || name.Contains("wolf") || name.Contains("bear") || name.Contains("boar") || name.Contains("cat") || name.Contains("hound"))
                return ResourceGatheringKind.Leather;

            if (bodyType is 10 or 11 || name.Contains("tree") || name.Contains("root") || name.Contains("briar") || name.Contains("plant"))
                return ResourceGatheringKind.Wood;

            if (name.Contains("druid") || name.Contains("herbalist") || name.Contains("faerie") || name.Contains("sprite"))
                return ResourceGatheringKind.Herb;

            return Util.Random(0, 2) switch
            {
                0 => ResourceGatheringKind.Ore,
                1 => ResourceGatheringKind.Wood,
                _ => ResourceGatheringKind.Herb
            };
        }

        private static int GetTierForMob(GameNPC mob)
        {
            return Math.Clamp((mob.Level - 1) / 5, 0, 9);
        }

        private static int GetYieldMax(ResourceGatheringKind kind)
        {
            return kind switch
            {
                ResourceGatheringKind.Ore => 2,
                ResourceGatheringKind.Wood => 3,
                ResourceGatheringKind.Leather => 2,
                ResourceGatheringKind.Herb => 3,
                _ => 2
            };
        }
    }
}
