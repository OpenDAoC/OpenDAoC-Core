using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.ServerProperties;

namespace DOL.GS.Scripts
{
    public static class ResourceGatheringSpawner
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int DefaultSpawnRadius = 900;
        private const int DefaultKeepSpawnRadius = 3200;
        private const int DefaultKeepMinDistance = 3001;
        private const int DefaultMinDistance = 180;
        private const int KeepExclusionRadius = 3000;
        private const int PlacementAttempts = 30;
        private static readonly HashSet<int> KeepReforgeResourceZoneIds = new()
        {
            15, 178, 14, 177,
            115, 167, 113, 168,
            171, 214, 172, 212
        };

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

                node.MarkAsKeepReforgeSupplyNode(BTUtils.GetRealmFromRegionId(keep.Region));
                node.SaveIntoDatabase();
                node.AddToWorld();
                spawned++;
            }

            return spawned;
        }

        public static int ReconcileKeepReforgeFrontierResources()
        {
            if (!Properties.ENABLE_KEEP_REFORGE)
                return 0;

            int baseTarget = Math.Max(0, Properties.KEEP_REFORGE_RESOURCE_NODES_PER_ZONE);
            int activeTarget = Math.Max(0, Properties.KEEP_REFORGE_RESOURCE_NODES_PER_ACTIVE_ZONE);
            int changed = 0;

            foreach (Zone zone in WorldMgr.Zones.Values.Where(IsKeepReforgeFrontierZone))
            {
                int target = IsKeepReforgeResourceZone(zone)
                    ? IsActiveKeepReforgeResourceZone(zone) ? activeTarget : baseTarget
                    : 0;
                changed += ReconcileKeepReforgeFrontierResources(zone, target);
            }

            if (changed > 0 && log.IsInfoEnabled)
                log.Info($"Reconciled keep reforge frontier resources; changed {changed} node(s).");

            return changed;
        }

        private static int ReconcileKeepReforgeFrontierResources(Zone zone, int target)
        {
            if (zone == null || target < 0)
                return 0;

            List<ResourceGatheringNode> existing = GetKeepReforgeResourceNodes(zone);
            List<KeepReforgeResourceAnchor> anchors = GetKeepReforgeResourceAnchors(zone);
            int changed = 0;

            foreach (ResourceGatheringNode node in existing.Where(IsWithinKeepExclusion).ToList())
            {
                node.Delete();
                node.DeleteFromDatabase();
                existing.Remove(node);
                changed++;
            }

            foreach (ResourceGatheringNode node in existing.Where(node => GetAnchorForNode(node, anchors) == null).ToList())
            {
                node.Delete();
                node.DeleteFromDatabase();
                existing.Remove(node);
                changed++;
            }

            foreach (KeepReforgeResourceAnchor anchor in anchors)
            {
                foreach (ResourceGatheringNode node in existing
                    .Where(node => node.GetDistanceTo(anchor) <= KeepReforgeResourceAnchor.ResourceSpawnRadius)
                    .OrderBy(node => node.GetDistanceTo(anchor))
                    .ThenBy(node => node.InternalID ?? string.Empty)
                    .Skip(1)
                    .ToList())
                {
                    node.Delete();
                    node.DeleteFromDatabase();
                    existing.Remove(node);
                    changed++;
                }
            }

            target = Math.Min(target, anchors.Count);

            if (existing.Count > target)
            {
                foreach (ResourceGatheringNode node in existing
                    .OrderByDescending(node => node.InternalID ?? string.Empty)
                    .Take(existing.Count - target))
                {
                    node.Delete();
                    node.DeleteFromDatabase();
                    changed++;
                }

                existing = existing.Take(target).ToList();
            }

            int missing = target - existing.Count;
            if (missing <= 0)
                return changed;

            List<KeepReforgeResourceAnchor> availableAnchors = anchors.OrderBy(_ => Util.Random(int.MaxValue - 1)).ToList();

            for (int i = 0; i < availableAnchors.Count && missing > 0; i++)
            {
                if (existing.Any(node => node.GetDistanceTo(availableAnchors[i]) <= KeepReforgeResourceAnchor.ResourceSpawnRadius))
                    continue;

                ResourceGatheringNode node = CreateKeepReforgeNodeNearAnchor(availableAnchors[i]);
                if (node == null)
                    continue;

                node.SaveIntoDatabase();
                node.AddToWorld();
                existing.Add(node);
                changed++;
                missing--;
            }

            return changed;
        }

        private static ResourceGatheringNode CreateKeepReforgeNodeNearAnchor(KeepReforgeResourceAnchor anchor)
        {
            if (anchor?.CurrentZone == null)
                return null;

            ResourceGatheringNode node = CreateNodeNearPoint(anchor, ResourceGatheringKind.Wood, 0, KeepReforgeResourceAnchor.ResourceSpawnRadius, 180, 900);
            node?.MarkAsKeepReforgeSupplyNode(GetFrontierResourceRealm(anchor.CurrentZone));
            return node;
        }

        private static ResourceGatheringNode CreateNodeNearPoint(GameObject anchor, ResourceGatheringKind kind, int tier, int radius, int respawnMinSeconds, int respawnMaxSeconds)
        {
            if (anchor == null || anchor.CurrentRegionID <= 0)
                return null;

            for (int attempt = 0; attempt < PlacementAttempts; attempt++)
            {
                int distance = Util.Random(DefaultMinDistance, Math.Max(DefaultMinDistance, radius));
                int angle = Util.Random(0, 359);
                double radians = angle * Math.PI / 180d;

                ResourceGatheringNode node = new();
                node.Configure(kind, tier, 1, GetYieldMax(kind), respawnMinSeconds, respawnMaxSeconds);
                node.X = anchor.X + (int)(Math.Cos(radians) * distance);
                node.Y = anchor.Y + (int)(Math.Sin(radians) * distance);
                node.Z = anchor.Z;
                node.Heading = (ushort)Util.Random(0, 4095);
                node.CurrentRegionID = anchor.CurrentRegionID;
                node.Realm = eRealm.None;
                node.LoadedFromScript = false;
                SnapNodeToGround(node, anchor.Z);

                if (!IsWithinKeepExclusion(node))
                    return node;
            }

            return null;
        }

        private static eRealm GetFrontierResourceRealm(Zone zone)
        {
            eRealm regionRealm = BTUtils.GetRealmFromRegionId(zone?.ZoneRegion?.ID ?? 0);
            if (regionRealm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
                return regionRealm;

            if (zone?.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
                return zone.Realm;

            return eRealm.None;
        }

        private static ResourceGatheringNode CreateNodeInZone(Zone zone, ResourceGatheringKind kind, int tier, int respawnMinSeconds = 180, int respawnMaxSeconds = 900)
        {
            if (zone?.ZoneRegion == null)
                return null;

            for (int attempt = 0; attempt < PlacementAttempts; attempt++)
            {
                ResourceGatheringNode node = new();
                node.Configure(kind, tier, 1, GetYieldMax(kind), respawnMinSeconds, respawnMaxSeconds);
                node.X = zone.XOffset + Util.Random(512, Math.Max(512, zone.Width - 512));
                node.Y = zone.YOffset + Util.Random(512, Math.Max(512, zone.Height - 512));
                node.Z = Math.Max(0, zone.Waterlevel + 64);
                node.Heading = (ushort)Util.Random(0, 4095);
                node.CurrentRegionID = zone.ZoneRegion.ID;
                node.Realm = eRealm.None;
                node.LoadedFromScript = false;
                SnapNodeToGround(node, node.Z);

                if (!IsWithinKeepExclusion(node))
                    return node;
            }

            return null;
        }

        private static List<ResourceGatheringNode> GetKeepReforgeResourceNodes(Zone zone)
        {
            if (zone?.ZoneRegion == null)
                return [];

            return zone.ZoneRegion.Objects
                .OfType<ResourceGatheringNode>()
                .Where(node => node.ObjectState == GameObject.eObjectState.Active)
                .Where(node => node.IsKeepReforgeSupplyNode)
                .Where(node => node.CurrentZone?.ID == zone.ID)
                .ToList();
        }

        private static List<KeepReforgeResourceAnchor> GetKeepReforgeResourceAnchors(Zone zone)
        {
            if (zone?.ZoneRegion == null)
                return [];

            return zone.GetNPCsOfZone([eRealm.None, eRealm.Albion, eRealm.Midgard, eRealm.Hibernia], 0, 0, 0, 0, false)
                .OfType<KeepReforgeResourceAnchor>()
                .Where(anchor => anchor.ObjectState == GameObject.eObjectState.Active)
                .Where(anchor => anchor.CurrentZone?.ID == zone.ID)
                .Where(anchor => !IsWithinKeepExclusion(anchor))
                .ToList();
        }

        private static KeepReforgeResourceAnchor GetAnchorForNode(ResourceGatheringNode node, List<KeepReforgeResourceAnchor> anchors)
        {
            return anchors
                .Where(anchor => anchor.CurrentRegionID == node.CurrentRegionID)
                .Where(anchor => node.GetDistanceTo(anchor) <= KeepReforgeResourceAnchor.ResourceSpawnRadius)
                .OrderBy(anchor => node.GetDistanceTo(anchor))
                .FirstOrDefault();
        }

        private static bool IsKeepReforgeResourceZone(Zone zone)
        {
            return IsKeepReforgeFrontierZone(zone)
                && KeepReforgeResourceZoneIds.Contains(zone.ID);
        }

        private static bool IsKeepReforgeFrontierZone(Zone zone)
        {
            return zone != null
                && zone.InGame
                && zone.IsRvR
                && zone.IsOF
                && !zone.IsBG;
        }

        private static bool IsActiveKeepReforgeResourceZone(Zone zone)
        {
            return zone != null
                && (FrontierPortalService.IsPrimaryZone(zone)
                    || FrontierPortalService.IsSecondaryZone(zone)
                    || IsKnownActivePortalZone(zone));
        }

        private static bool IsKnownActivePortalZone(Zone zone)
        {
            return zone.ID switch
            {
                15 or 178 => FrontierPortalService.AlbPrimaryActive || FrontierPortalService.AlbSecondaryActive,
                14 or 177 => FrontierPortalService.AlbSecondaryActive,
                115 or 167 => FrontierPortalService.MidPrimaryActive || FrontierPortalService.MidSecondaryActive,
                113 or 168 => FrontierPortalService.MidSecondaryActive,
                214 or 171 => FrontierPortalService.HibPrimaryActive || FrontierPortalService.HibSecondaryActive,
                212 or 172 => FrontierPortalService.HibSecondaryActive,
                _ => false,
            };
        }

        public static ResourceGatheringNode CreateNodeNearMob(GameNPC mob, ResourceGatheringKind kind, int tier, int radius = DefaultSpawnRadius, int respawnMinSeconds = 300, int respawnMaxSeconds = 1800)
        {
            if (!IsValidAnchorMob(mob))
                return null;

            for (int attempt = 0; attempt < PlacementAttempts; attempt++)
            {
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
                SnapNodeToGround(node, mob.Z);

                if (!IsWithinKeepExclusion(node))
                    return node;
            }

            return null;
        }

        public static ResourceGatheringNode CreateNodeNearKeep(AbstractGameKeep keep, ResourceGatheringKind kind, int tier, int radius = DefaultKeepSpawnRadius, int respawnMinSeconds = 180, int respawnMaxSeconds = 900)
        {
            if (keep == null || keep.Region <= 0)
                return null;

            for (int attempt = 0; attempt < PlacementAttempts; attempt++)
            {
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
                SnapNodeToGround(node, keep.Z);

                if (!IsWithinKeepExclusion(node))
                    return node;
            }

            return null;
        }

        private static bool IsWithinKeepExclusion(GameObject obj)
        {
            return obj != null
                && GameServer.KeepManager.GetClosestKeepToSpot(obj.CurrentRegionID, obj.X, obj.Y, obj.Z, KeepExclusionRadius) != null;
        }

        private static void SnapNodeToGround(ResourceGatheringNode node, int hintZ)
        {
            Zone zone = WorldMgr.GetRegion(node.CurrentRegionID)?.GetZone(node.X, node.Y);
            if (zone == null || !zone.IsPathfindingEnabled)
                return;

            const float snapUp = 4096f;
            const float snapDown = 8192f;
            const float closestRange = 8192f;
            EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
            Vector3 searchFrom = new(node.X, node.Y, hintZ + snapUp);
            Vector3? fixedPos = PathfindingProvider.Instance.GetFloorBeneath(zone, searchFrom, snapDown, filters);

            if (!fixedPos.HasValue)
                fixedPos = PathfindingProvider.Instance.GetRoofAbove(zone, new Vector3(node.X, node.Y, hintZ), snapUp, filters);

            if (!fixedPos.HasValue)
                fixedPos = PathfindingProvider.Instance.GetClosestPoint(zone, new Vector3(node.X, node.Y, hintZ), 32f, 32f, closestRange, filters);

            if (!fixedPos.HasValue)
                return;

            node.Z = (int)Math.Round(fixedPos.Value.Z);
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
