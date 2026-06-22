using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    internal sealed class PolygonTooltipQuestSummary
    {
        public int inRangeCount { get; set; }
        public int areaQuestCount { get; set; }
        public int areaQuestDiscoveredCount { get; set; }
    }

    internal sealed class PolygonTooltipMonsterSummary
    {
        public int yellowCount { get; set; }
        public int orangeCount { get; set; }
        public int redCount { get; set; }
        public int purpleCount { get; set; }
        public int namedCount { get; set; }
        public int namedDiscoveredCount { get; set; }
    }

    internal sealed class PolygonTooltipSummary
    {
        public PolygonTooltipQuestSummary quests { get; set; } = new();
        public PolygonTooltipMonsterSummary monsters { get; set; } = new();
    }

    internal sealed class PolygonPointDto
    {
        public int x { get; set; }
        public int y { get; set; }
    }

    internal sealed class ExplorationPolygonDefinition
    {
        public string NpcId { get; set; }
        public string Name { get; set; }
        public int AggroRange { get; set; }
        public int CenterX { get; set; }
        public int CenterY { get; set; }
        public int MinX { get; set; }
        public int MaxX { get; set; }
        public int MinY { get; set; }
        public int MaxY { get; set; }
        public VoronoiComputer.Pt[] Cell { get; set; } = Array.Empty<VoronoiComputer.Pt>();
        public PolygonPointDto[] Points { get; set; } = Array.Empty<PolygonPointDto>();
    }

    internal sealed class ExplorationZonePolygonCacheEntry
    {
        public ushort ZoneId { get; set; }
        public ExplorationPolygonDefinition[] Polygons { get; set; } = Array.Empty<ExplorationPolygonDefinition>();
        public GameNPC[][] MonstersByPolygon { get; set; } = Array.Empty<GameNPC[]>();
    }

    internal sealed class ExplorationPolygonLevelCacheEntry
    {
        public HashSet<int>[] AvailableQuestIdsByPolygon { get; set; } = Array.Empty<HashSet<int>>();
        public HashSet<int>[] AvailableAreaQuestIdsByPolygon { get; set; } = Array.Empty<HashSet<int>>();
        public PolygonTooltipMonsterSummary[] MonsterSummaries { get; set; } = Array.Empty<PolygonTooltipMonsterSummary>();
    }

    internal static class VoronoiComputer
    {
        internal readonly record struct Pt(double X, double Y);

        /// <summary>
        /// Computes the Voronoi cell for site[index], clipped to the zone bounding box
        /// [0, boundsW] x [0, boundsH], then further clipped to a circle of radius aggroRange.
        /// Uses Sutherland-Hodgman half-plane clipping.
        /// </summary>
        public static List<Pt> ComputeCell(int index, IReadOnlyList<Pt> sites, double aggroRange, double boundsW, double boundsH)
        {
            // Start with the bounding box as the initial polygon (CCW in screen  coords)
            var cell = new List<Pt>
            {
                new(0, 0), new(boundsW, 0), new(boundsW, boundsH), new(0, boundsH)
            };

            var si = sites[index];

            // Clip against each perpendicular bisector (keep the half closer to si)
            for (int j = 0; j < sites.Count; j++)
            {
                if (j == index) continue;
                cell = ClipByBisector(cell, si, sites[j]);
                if (cell.Count < 3) return cell;
            }

            // Clip to circle of radius aggroRange centred on si
            if (aggroRange > 5)
                cell = ClipByCircle(cell, si, aggroRange);

            return cell;
        }

        private static List<Pt> ClipByBisector(List<Pt> poly, Pt si, Pt sj)
        {
            // Perpendicular bisector midpoint and outward normal (pointing from si toward sj)
            double mx = (si.X + sj.X) * 0.5;
            double my = (si.Y + sj.Y) * 0.5;
            double nx = sj.X - si.X;
            double ny = sj.Y - si.Y;
            // Keep the side closer to si: dist(p) = n dot (p - mid) <= 0
            return SutherlandHodgman(poly, p => nx * (p.X - mx) + ny * (p.Y - my));
        }

        private static List<Pt> ClipByCircle(List<Pt> poly, Pt center, double radius, int segments = 32)
        {
            // Approximate the circle as an N-gon and clip against each of its edges
            for (int i = 0; i < segments; i++)
            {
                double a0 = 2 * Math.PI * i / segments;
                double a1 = 2 * Math.PI * (i + 1) / segments;
                var pa = new Pt(center.X + radius * Math.Cos(a0), center.Y + radius * Math.Sin(a0));
                var pb = new Pt(center.X + radius * Math.Cos(a1), center.Y + radius * Math.Sin(a1));

                double ex = pb.X - pa.X, ey = pb.Y - pa.Y;
                // Determine which side the center is on for this edge
                double dCenter = ex * (center.Y - pa.Y) - ey * (center.X - pa.X);

                // SutherlandHodgman keeps points where dist <= 0;
                // negate so that "same side as center" gives a negative value
                poly = SutherlandHodgman(poly, p =>
                {
                    double d = ex * (p.Y - pa.Y) - ey * (p.X - pa.X);
                    return dCenter >= 0 ? -d : d;
                });

                if (poly.Count < 3) return poly;
            }
            return poly;
        }

        private static List<Pt> SutherlandHodgman(List<Pt> poly, Func<Pt, double> dist)
        {
            var output = new List<Pt>(poly.Count + 1);
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % n];
                double da = dist(a), db = dist(b);
                bool aIn = da <= 0, bIn = db <= 0;
                if (aIn) output.Add(a);
                if (aIn != bIn)
                {
                    double t = da / (da - db);
                    output.Add(new Pt(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
                }
            }
            return output;
        }
    }


    [APIRoute(APIMethod.POST, "/map/exploration-polygons", "Voronoi exploration polygons for a zone")]
    public class GetExplorationPolygons : InGameRouteHandler
    {
        private const double ZoneBounds = 65536.0;
        private const long LevelCacheSeconds = 60;
        internal const string DungeonZoneKeyPrefix = "zonedb_";

        private static ConcurrentDictionary<ushort, ExplorationZonePolygonCacheEntry> _zonePolygonCacheByZone = new();
        private static readonly ConcurrentDictionary<ushort, Lazy<ExplorationZonePolygonCacheEntry>> ZonePolygonCacheBuildsByZone = new();

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            WarmZonePolygonCaches();
        }

        private static bool PointInPolygon(int x, int y, IReadOnlyList<VoronoiComputer.Pt> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var pi = polygon[i];
                var pj = polygon[j];

                if ((pi.Y > y) != (pj.Y > y) &&
                    x < (pj.X - pi.X) * (y - pi.Y) / ((pj.Y - pi.Y) == 0 ? 1 : (pj.Y - pi.Y)) + pi.X)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        internal static void WarmZonePolygonCaches(IEnumerable<GameNPC> worldNpcs = null)
        {
            Dictionary<ushort, List<GameNPC>> worldNpcsByZone = BuildWorldNpcLookup(worldNpcs);
            var zoneIds = ExplorationAreaControllerNPC.Areas
                .Where(npc => npc.CurrentZone != null && npc.Brain is NPCAreaBrain areaBrain && areaBrain.AggroRange >= 1000)
                .Select(npc => npc.CurrentZone.ID)
                .Concat(worldNpcsByZone
                    .Where(entry => WorldMgr.GetZone(entry.Key)?.IsDungeon == true)
                    .Select(entry => entry.Key))
                .Distinct()
                .ToList();

            var zoneCaches = new ConcurrentDictionary<ushort, ExplorationZonePolygonCacheEntry>();
            foreach (ushort zoneId in zoneIds)
            {
                zoneCaches[zoneId] = BuildZonePolygonCache(zoneId, worldNpcsByZone);
            }

            Volatile.Write(ref _zonePolygonCacheByZone, zoneCaches);
        }

        private static Dictionary<ushort, List<GameNPC>> BuildWorldNpcLookup(IEnumerable<GameNPC> worldNpcs)
        {
            return (worldNpcs ?? WorldMgr.GetAllNPCs())
                .Where(npc => npc?.CurrentZone != null)
                .GroupBy(npc => npc.CurrentZone.ID)
                .ToDictionary(group => group.Key, group => group.ToList());
        }

        private static ExplorationZonePolygonCacheEntry GetOrBuildZonePolygonCache(ushort zoneId)
        {
            ConcurrentDictionary<ushort, ExplorationZonePolygonCacheEntry> zoneCaches = Volatile.Read(ref _zonePolygonCacheByZone);
            if (zoneCaches.TryGetValue(zoneId, out ExplorationZonePolygonCacheEntry cachedZone))
            {
                return cachedZone;
            }

            Lazy<ExplorationZonePolygonCacheEntry> zoneBuild = ZonePolygonCacheBuildsByZone.GetOrAdd(
                zoneId,
                static zone => new Lazy<ExplorationZonePolygonCacheEntry>(
                    () => BuildZonePolygonCache(zone),
                    LazyThreadSafetyMode.ExecutionAndPublication));

            try
            {
                ExplorationZonePolygonCacheEntry builtZone = zoneBuild.Value;
                zoneCaches = Volatile.Read(ref _zonePolygonCacheByZone);
                return zoneCaches.GetOrAdd(zoneId, builtZone);
            }
            finally
            {
                RemoveZonePolygonCacheBuild(zoneId, zoneBuild);
            }
        }

        private static void RemoveZonePolygonCacheBuild(ushort zoneId, Lazy<ExplorationZonePolygonCacheEntry> zoneBuild)
        {
            ((ICollection<KeyValuePair<ushort, Lazy<ExplorationZonePolygonCacheEntry>>>)ZonePolygonCacheBuildsByZone)
                .Remove(new KeyValuePair<ushort, Lazy<ExplorationZonePolygonCacheEntry>>(zoneId, zoneBuild));
        }

        private static ExplorationZonePolygonCacheEntry BuildZonePolygonCache(ushort zoneId)
        {
            return BuildZonePolygonCache(zoneId, BuildWorldNpcLookup(null));
        }

        private static ExplorationZonePolygonCacheEntry BuildZonePolygonCache(ushort zoneId, IReadOnlyDictionary<ushort, List<GameNPC>> worldNpcsByZone)
        {
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                return new ExplorationZonePolygonCacheEntry
                {
                    ZoneId = zoneId,
                    Polygons = Array.Empty<ExplorationPolygonDefinition>()
                };
            }

            if (zone.IsDungeon)
            {
                return BuildDungeonZonePolygonCache(zone, worldNpcsByZone);
            }

            var zoneSites = ExplorationAreaControllerNPC.Areas
                .Where(npc => npc.CurrentZone?.ID == zoneId && npc.Brain is NPCAreaBrain areaBrain && areaBrain.AggroRange >= 1000)
                .ToList();

            if (zoneSites.Count == 0)
            {
                return new ExplorationZonePolygonCacheEntry
                {
                    ZoneId = zoneId,
                    Polygons = Array.Empty<ExplorationPolygonDefinition>()
                };
            }

            var sites = zoneSites
                .Select(npc => new VoronoiComputer.Pt(npc.X - zone.XOffset, npc.Y - zone.YOffset))
                .ToList();

            var polygons = new List<ExplorationPolygonDefinition>(sites.Count);
            for (int i = 0; i < sites.Count; i++)
            {
                ExplorationAreaControllerNPC npc = zoneSites[i];
                int aggroRange = npc.Brain is NPCAreaBrain areaBrain ? areaBrain.AggroRange : 0;
                List<VoronoiComputer.Pt> cell = VoronoiComputer.ComputeCell(i, sites, 0, ZoneBounds, ZoneBounds);
                if (cell.Count < 3)
                {
                    continue;
                }

                var cellPoints = cell.ToArray();
                var polygonPoints = cellPoints
                    .Select(point => new PolygonPointDto
                    {
                        x = (int)Math.Round(point.X),
                        y = (int)Math.Round(point.Y)
                    })
                    .ToArray();

                polygons.Add(new ExplorationPolygonDefinition
                {
                    NpcId = npc.InternalID,
                    Name = npc.Name,
                    AggroRange = aggroRange,
                    CenterX = (int)Math.Round(sites[i].X),
                    CenterY = (int)Math.Round(sites[i].Y),
                    MinX = polygonPoints.Min(point => point.x),
                    MaxX = polygonPoints.Max(point => point.x),
                    MinY = polygonPoints.Min(point => point.y),
                    MaxY = polygonPoints.Max(point => point.y),
                    Cell = cellPoints,
                    Points = polygonPoints
                });
            }

            var zoneCache = new ExplorationZonePolygonCacheEntry
            {
                ZoneId = zoneId,
                Polygons = polygons.ToArray()
            };

            zoneCache.MonstersByPolygon = BuildMonstersByPolygon(zoneCache, zone, worldNpcsByZone);
            return zoneCache;
        }

        private static ExplorationZonePolygonCacheEntry BuildDungeonZonePolygonCache(Zone zone, IReadOnlyDictionary<ushort, List<GameNPC>> worldNpcsByZone)
        {
            int zoneWidth = zone.Width > 0 ? zone.Width : (int)ZoneBounds;
            int zoneHeight = zone.Height > 0 ? zone.Height : (int)ZoneBounds;
            var cellPoints = new[]
            {
                new VoronoiComputer.Pt(0, 0),
                new VoronoiComputer.Pt(zoneWidth, 0),
                new VoronoiComputer.Pt(zoneWidth, zoneHeight),
                new VoronoiComputer.Pt(0, zoneHeight),
            };

            var polygon = new ExplorationPolygonDefinition
            {
                NpcId = $"{DungeonZoneKeyPrefix}{zone.ID}",
                Name = zone.Description,
                AggroRange = 0,
                CenterX = zoneWidth / 2,
                CenterY = zoneHeight / 2,
                MinX = 0,
                MaxX = zoneWidth,
                MinY = 0,
                MaxY = zoneHeight,
                Cell = cellPoints,
                Points = cellPoints
                    .Select(point => new PolygonPointDto
                    {
                        x = (int)Math.Round(point.X),
                        y = (int)Math.Round(point.Y)
                    })
                    .ToArray()
            };

            var zoneCache = new ExplorationZonePolygonCacheEntry
            {
                ZoneId = zone.ID,
                Polygons = new[] { polygon }
            };

            zoneCache.MonstersByPolygon = BuildMonstersByPolygon(zoneCache, zone, worldNpcsByZone);
            return zoneCache;
        }

        private static GameNPC[][] BuildMonstersByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            Zone zone,
            IReadOnlyDictionary<ushort, List<GameNPC>> worldNpcsByZone)
        {
            var monstersByPolygon = zoneCache.Polygons
                .Select(_ => new List<GameNPC>())
                .ToArray();

            if (zone == null || zoneCache.Polygons.Length == 0 || worldNpcsByZone == null || !worldNpcsByZone.TryGetValue(zone.ID, out List<GameNPC> zoneNpcs))
            {
                return monstersByPolygon.Select(monsters => monsters.ToArray()).ToArray();
            }

            foreach (GameNPC zoneNpc in zoneNpcs)
            {
                if (zoneNpc?.CurrentZone?.ID != zone.ID || zoneNpc.Realm != eRealm.None)
                {
                    continue;
                }

                int zoneX = zoneNpc.X - zone.XOffset;
                int zoneY = zoneNpc.Y - zone.YOffset;
                int polygonIndex = FindPolygonIndex(zoneCache, zoneX, zoneY);
                if (polygonIndex >= 0)
                {
                    monstersByPolygon[polygonIndex].Add(zoneNpc);
                }
            }

            return monstersByPolygon.Select(monsters => monsters.ToArray()).ToArray();
        }

        private static IReadOnlyList<GameNPC> GetCachedMonstersForPolygon(ExplorationZonePolygonCacheEntry zoneCache, int polygonIndex)
        {
            if (zoneCache.MonstersByPolygon == null
                || polygonIndex < 0
                || polygonIndex >= zoneCache.MonstersByPolygon.Length
                || zoneCache.MonstersByPolygon[polygonIndex] == null)
            {
                return Array.Empty<GameNPC>();
            }

            return zoneCache.MonstersByPolygon[polygonIndex];
        }

        private static bool ContainsPoint(ExplorationPolygonDefinition polygon, int x, int y)
        {
            if (x < polygon.MinX || x > polygon.MaxX || y < polygon.MinY || y > polygon.MaxY)
            {
                return false;
            }

            return PointInPolygon(x, y, polygon.Cell);
        }

        private static int FindPolygonIndex(ExplorationZonePolygonCacheEntry zoneCache, int x, int y)
        {
            for (int i = 0; i < zoneCache.Polygons.Length; i++)
            {
                if (ContainsPoint(zoneCache.Polygons[i], x, y))
                {
                    return i;
                }
            }

            return -1;
        }

        internal static IReadOnlyList<GameNPC> GetHostileMobsInPolygon(ushort zoneId, int x, int y)
        {
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            int polygonIndex = FindPolygonIndex(zoneCache, x, y);
            if (polygonIndex < 0)
            {
                return Array.Empty<GameNPC>();
            }

            return GetCachedMonstersForPolygon(zoneCache, polygonIndex);
        }

        private static bool HasExaminedMonsterInPolygon(BTPlayer player, ExplorationZonePolygonCacheEntry zoneCache, int polygonIndex)
        {
            if (player == null)
            {
                return false;
            }

            return GetCachedMonstersForPolygon(zoneCache, polygonIndex)
                .Any(mob => ExplorationProgressService.HasExplored(player, ExplorationProgressService.GetMobExaminedKey(mob)));
        }

        private static List<BTUIQuest> GetQuestsInLevelRange(IEnumerable<BTUIQuest> quests, byte playerLevel)
        {
            int minimumRecommendedLevel = Math.Max(0, playerLevel - 1);
            int maximumRecommendedLevel = playerLevel + 5;

            return quests
                .Where(quest => quest.RecommendedLevel >= minimumRecommendedLevel && quest.RecommendedLevel <= maximumRecommendedLevel)
                .ToList();
        }

        private static ExplorationPolygonLevelCacheEntry GetOrBuildLevelCache(ExplorationZonePolygonCacheEntry zoneCache, eRealm realm, byte playerLevel)
        {
            string cacheKey = $"EXPLORE_POLYGON_ZONE_{zoneCache.ZoneId}_REALM_{(int)realm}_LEVEL_{playerLevel}";
            return BTCache.GetOrUpdate(cacheKey, () => BuildLevelCache(zoneCache, realm, playerLevel), LevelCacheSeconds);
        }

        private static ExplorationPolygonLevelCacheEntry BuildLevelCache(ExplorationZonePolygonCacheEntry zoneCache, eRealm realm, byte playerLevel)
        {
            HashSet<int>[] availableQuestIdsByPolygon = new HashSet<int>[zoneCache.Polygons.Length];
            HashSet<int>[] availableAreaQuestIdsByPolygon = new HashSet<int>[zoneCache.Polygons.Length];

            if (realm != eRealm.None)
            {
                List<BTUIQuest> availableQuests = GetQuests.GetAvailableQuests(realm, playerLevel);

                foreach (BTUIQuest quest in GetQuestsInLevelRange(availableQuests, playerLevel))
                {
                    if (quest.Markers == null)
                    {
                        continue;
                    }

                    foreach (BTUIMapMarker marker in quest.Markers)
                    {
                        if (marker.zoneId != zoneCache.ZoneId)
                        {
                            continue;
                        }

                        int polygonIndex = FindPolygonIndex(zoneCache, marker.x, marker.y);
                        if (polygonIndex >= 0)
                        {
                            availableQuestIdsByPolygon[polygonIndex] ??= new HashSet<int>();
                            availableQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                            if (quest.IsAreaQuest)
                            {
                                availableAreaQuestIdsByPolygon[polygonIndex] ??= new HashSet<int>();
                                availableAreaQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                            }
                        }
                    }
                }
            }

            PolygonTooltipMonsterSummary[] monsterSummaries = BuildMonsterSummaries(zoneCache, playerLevel);
            return new ExplorationPolygonLevelCacheEntry
            {
                AvailableQuestIdsByPolygon = availableQuestIdsByPolygon,
                AvailableAreaQuestIdsByPolygon = availableAreaQuestIdsByPolygon,
                MonsterSummaries = monsterSummaries
            };
        }

        private static PolygonTooltipMonsterSummary[] BuildMonsterSummaries(ExplorationZonePolygonCacheEntry zoneCache, byte playerLevel)
        {
            var monsterSummaries = zoneCache.Polygons
                .Select(_ => new PolygonTooltipMonsterSummary())
                .ToArray();

            if (zoneCache.Polygons.Length == 0)
            {
                return monsterSummaries;
            }

            for (int polygonIndex = 0; polygonIndex < zoneCache.Polygons.Length; polygonIndex++)
            {
                PolygonTooltipMonsterSummary monsterSummary = monsterSummaries[polygonIndex];
                foreach (GameNPC zoneMob in GetCachedMonstersForPolygon(zoneCache, polygonIndex))
                {
                    ConColor conColor = (ConColor)GameObject.GetCharacterConLevel(playerLevel, zoneMob.LevelToUse);
                    switch (conColor)
                    {
                        case ConColor.YELLOW:
                            monsterSummary.yellowCount++;
                            break;
                        case ConColor.ORANGE:
                            monsterSummary.orangeCount++;
                            break;
                        case ConColor.RED:
                            monsterSummary.redCount++;
                            break;
                        case ConColor.PURPLE:
                            monsterSummary.purpleCount++;
                            break;
                    }

                    if (zoneMob.IsNamed)
                    {
                        monsterSummary.namedCount++;
                    }
                }
            }

            return monsterSummaries;
        }

        private static HashSet<int>[] BuildPlayerQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, IEnumerable<BTUIQuest> playerQuests)
        {
            HashSet<int>[] playerQuestIdsByPolygon = new HashSet<int>[zoneCache.Polygons.Length];

            if (playerQuests == null)
            {
                return playerQuestIdsByPolygon;
            }

            foreach (BTUIQuest quest in playerQuests)
            {
                if (quest.Markers == null)
                {
                    continue;
                }

                foreach (BTUIMapMarker marker in quest.Markers)
                {
                    if (marker.zoneId != zoneCache.ZoneId)
                    {
                        continue;
                    }

                    int polygonIndex = FindPolygonIndex(zoneCache, marker.x, marker.y);
                    if (polygonIndex >= 0)
                    {
                        playerQuestIdsByPolygon[polygonIndex] ??= new HashSet<int>();
                        playerQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                    }
                }
            }

            return playerQuestIdsByPolygon;
        }

        private static HashSet<int>[] BuildPlayerAreaQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, IEnumerable<BTUIQuest> playerQuests)
        {
            HashSet<int>[] playerAreaQuestIdsByPolygon = new HashSet<int>[zoneCache.Polygons.Length];

            if (playerQuests == null)
            {
                return playerAreaQuestIdsByPolygon;
            }

            foreach (BTUIQuest quest in playerQuests.Where(quest => quest.IsAreaQuest))
            {
                if (quest.Markers == null)
                {
                    continue;
                }

                foreach (BTUIMapMarker marker in quest.Markers)
                {
                    if (marker.zoneId != zoneCache.ZoneId)
                    {
                        continue;
                    }

                    int polygonIndex = FindPolygonIndex(zoneCache, marker.x, marker.y);
                    if (polygonIndex >= 0)
                    {
                        playerAreaQuestIdsByPolygon[polygonIndex] ??= new HashSet<int>();
                        playerAreaQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                    }
                }
            }

            return playerAreaQuestIdsByPolygon;
        }

        private static int GetQuestCount(ExplorationPolygonLevelCacheEntry levelCache, HashSet<int>[] playerQuestIdsByPolygon, HashSet<int> finishedQuestIds, int polygonIndex)
        {
            HashSet<int> playerQuestIds = playerQuestIdsByPolygon[polygonIndex];
            HashSet<int> availableQuestIds = levelCache.AvailableQuestIdsByPolygon[polygonIndex];
            int questCount = playerQuestIds?.Count ?? 0;

            if (availableQuestIds == null)
            {
                return questCount;
            }

            foreach (int questId in availableQuestIds)
            {
                if ((playerQuestIds?.Contains(questId) ?? false) || (finishedQuestIds?.Contains(questId) ?? false))
                {
                    continue;
                }

                questCount++;
            }

            return questCount;
        }

        private static int GetAreaQuestCount(ExplorationPolygonLevelCacheEntry levelCache, HashSet<int>[] playerAreaQuestIdsByPolygon, HashSet<int> finishedQuestIds, int polygonIndex)
        {
            HashSet<int> playerAreaQuestIds = playerAreaQuestIdsByPolygon[polygonIndex];
            HashSet<int> availableAreaQuestIds = levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex];
            int questCount = playerAreaQuestIds?.Count ?? 0;

            if (availableAreaQuestIds == null)
            {
                return questCount;
            }

            foreach (int questId in availableAreaQuestIds)
            {
                if ((playerAreaQuestIds?.Contains(questId) ?? false) || (finishedQuestIds?.Contains(questId) ?? false))
                {
                    continue;
                }

                questCount++;
            }

            return questCount;
        }

        private static HashSet<int>[] BuildFinishedAreaQuestIdsByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            BTPlayer player,
            byte playerLevel,
            IEnumerable<DQRewardQ> finishedRewardQuests)
        {
            HashSet<int>[] finishedAreaQuestIdsByPolygon = new HashSet<int>[zoneCache.Polygons.Length];

            if (player == null || finishedRewardQuests == null)
            {
                return finishedAreaQuestIdsByPolygon;
            }

            List<BTUIQuest> finishedAreaQuests = GetQuestsInLevelRange(finishedRewardQuests
                    .Select(quest => new BTUIQuest(quest, player))
                    .Where(quest => quest.IsAreaQuest),
                playerLevel);

            foreach (BTUIQuest quest in finishedAreaQuests)
            {
                if (quest.Markers == null)
                {
                    continue;
                }

                foreach (BTUIMapMarker marker in quest.Markers)
                {
                    if (marker.zoneId != zoneCache.ZoneId)
                    {
                        continue;
                    }

                    int polygonIndex = FindPolygonIndex(zoneCache, marker.x, marker.y);
                    if (polygonIndex >= 0)
                    {
                        finishedAreaQuestIdsByPolygon[polygonIndex] ??= new HashSet<int>();
                        finishedAreaQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                    }
                }
            }

            return finishedAreaQuestIdsByPolygon;
        }

        private static (int discovered, int total) GetAreaQuestProgress(
            ExplorationPolygonLevelCacheEntry levelCache,
            HashSet<int>[] playerAreaQuestIdsByPolygon,
            HashSet<int>[] finishedAreaQuestIdsByPolygon,
            HashSet<int> finishedQuestIds,
            int polygonIndex,
            bool areaQuestMarkersRevealed)
        {
            HashSet<int> availableAreaQuestIds = levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex];
            HashSet<int> playerAreaQuestIds = playerAreaQuestIdsByPolygon[polygonIndex];
            HashSet<int> finishedAreaQuestIds = finishedAreaQuestIdsByPolygon[polygonIndex];
            bool hasAvailableAreaQuests = availableAreaQuestIds?.Count > 0;
            bool hasPlayerAreaQuests = playerAreaQuestIds?.Count > 0;
            bool hasFinishedAreaQuests = finishedAreaQuestIds?.Count > 0;

            if (!hasAvailableAreaQuests && !hasPlayerAreaQuests && !hasFinishedAreaQuests)
            {
                return (0, 0);
            }

            var totalQuestIds = hasAvailableAreaQuests
                ? new HashSet<int>(availableAreaQuestIds)
                : new HashSet<int>();
            if (hasPlayerAreaQuests)
            {
                totalQuestIds.UnionWith(playerAreaQuestIds);
            }
            if (hasFinishedAreaQuests)
            {
                totalQuestIds.UnionWith(finishedAreaQuestIds);
            }

            int discoveredCount = 0;
            foreach (int questId in totalQuestIds)
            {
                bool discovered = (hasPlayerAreaQuests && playerAreaQuestIds.Contains(questId))
                    || (hasFinishedAreaQuests && finishedAreaQuestIds.Contains(questId))
                    || (areaQuestMarkersRevealed && hasAvailableAreaQuests && availableAreaQuestIds.Contains(questId))
                    || (finishedQuestIds?.Contains(questId) ?? false);

                if (discovered)
                    discoveredCount++;
            }

            return (discoveredCount, totalQuestIds.Count);
        }

        private static List<ExplorationProgressService.NamedRosterEntry>[] BuildNamedRosterByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            Zone zone,
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> namedRoster)
        {
            var namedByPolygon = new List<ExplorationProgressService.NamedRosterEntry>[zoneCache.Polygons.Length];

            if (zone == null || namedRoster == null)
            {
                return namedByPolygon;
            }

            foreach (ExplorationProgressService.NamedRosterEntry named in namedRoster)
            {
                int zoneX = named.X - zone.XOffset;
                int zoneY = named.Y - zone.YOffset;
                int polygonIndex = FindPolygonIndex(zoneCache, zoneX, zoneY);
                if (polygonIndex >= 0)
                {
                    namedByPolygon[polygonIndex] ??= new List<ExplorationProgressService.NamedRosterEntry>();
                    namedByPolygon[polygonIndex].Add(named);
                }
            }

            return namedByPolygon;
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "no auth" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            ExplorationPolygonsDto dto = JsonConvert.DeserializeObject<ExplorationPolygonsDto>(body);
            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "invalid request body" });
                return;
            }

            ushort zoneId = (ushort)dto.zoneId;
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "zone not found" });
                return;
            }

            ExplorationProgressService.NamedTomeStatus tomeStatus = ExplorationProgressService.GetNamedTomeStatus(player, zoneId);
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            if (zoneCache.Polygons.Length == 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = true, polygons = Array.Empty<object>(), tome = tomeStatus });
                return;
            }

            byte playerLevel = player != null ? (byte)player.Level : (byte)1;
            eRealm playerRealm = player?.Realm ?? eRealm.None;
            ExplorationPolygonLevelCacheEntry levelCache = GetOrBuildLevelCache(zoneCache, playerRealm, playerLevel);
            IEnumerable<BTUIQuest> playerQuests = player != null
                ? GetQuestsInLevelRange(GetQuests.GetPlayerQuests(player), playerLevel)
                : Array.Empty<BTUIQuest>();
            IReadOnlyList<DQRewardQ> finishedRewardQuests = player != null
                ? player.GetFinishedQuests()
                    .Where(quest => quest is DQRewardQ)
                    .Cast<DQRewardQ>()
                    .ToList()
                : Array.Empty<DQRewardQ>();
            HashSet<int>[] playerQuestIdsByPolygon = BuildPlayerQuestIdsByPolygon(zoneCache, playerQuests);
            HashSet<int>[] playerAreaQuestIdsByPolygon = BuildPlayerAreaQuestIdsByPolygon(zoneCache, playerQuests);
            HashSet<int>[] finishedAreaQuestIdsByPolygon = BuildFinishedAreaQuestIdsByPolygon(zoneCache, player, playerLevel, finishedRewardQuests);
            HashSet<int> finishedQuestIds = finishedRewardQuests.Count > 0
                ? finishedRewardQuests.Select(quest => quest.ID).ToHashSet()
                : null;
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> namedRosterForZone =
                zone != null
                    ? ExplorationProgressService.GetNamedRosterForZone(zone.ID)
                    : Array.Empty<ExplorationProgressService.NamedRosterEntry>();
            List<ExplorationProgressService.NamedRosterEntry>[] namedRosterByPolygon =
                BuildNamedRosterByPolygon(zoneCache, zone, namedRosterForZone);

            var polygons = new List<object>(zoneCache.Polygons.Length);
            for (int index = 0; index < zoneCache.Polygons.Length; index++)
            {
                ExplorationPolygonDefinition polygon = zoneCache.Polygons[index];
                bool discovered = player?.ExploreList?.Contains(polygon.NpcId) ?? false;
                int questCount = GetQuestCount(levelCache, playerQuestIdsByPolygon, finishedQuestIds, index);
                PolygonTooltipMonsterSummary cachedMonsterSummary = levelCache.MonsterSummaries[index];
                bool areaQuestMarkersRevealed = player == null
                    || discovered
                    || HasExaminedMonsterInPolygon(player, zoneCache, index);
                (int areaQuestDiscoveredCount, int areaQuestCount) = GetAreaQuestProgress(
                    levelCache,
                    playerAreaQuestIdsByPolygon,
                    finishedAreaQuestIdsByPolygon,
                    finishedQuestIds,
                    index,
                    areaQuestMarkersRevealed);
                int exploredThings = discovered ? 1 : 0;
                int totalThings = 1;
                int namedDiscoveredCount = 0;
                int namedCount = 0;
                List<object> missingThings = null;
                if (!discovered)
                {
                    missingThings ??= new List<object>();
                    missingThings.Add(new
                    {
                        type = "Area",
                        name = polygon.Name
                    });
                }
                if (zone != null)
                {
                    List<ExplorationProgressService.NamedRosterEntry> namedInPolygon = namedRosterByPolygon[index];
                    namedCount = namedInPolygon?.Count ?? 0;
                    totalThings += namedCount;
                    if (player != null && namedInPolygon != null)
                    {
                        foreach (ExplorationProgressService.NamedRosterEntry named in namedInPolygon)
                        {
                            if (ExplorationProgressService.HasKilledNamed(player, zone.ID, named.Name))
                            {
                                namedDiscoveredCount++;
                            }
                            else
                            {
                                missingThings ??= new List<object>();
                                missingThings.Add(new
                                {
                                    type = "Named",
                                    name = named.Name
                                });
                            }
                        }

                        exploredThings += namedDiscoveredCount;
                    }
                }

                polygons.Add(new
                {
                    npcId = polygon.NpcId,
                    name = polygon.Name,
                    discovered,
                    aggroRange = polygon.AggroRange,
                    cx = polygon.CenterX,
                    cy = polygon.CenterY,
                    tooltip = new PolygonTooltipSummary
                    {
                        quests = new PolygonTooltipQuestSummary
                        {
                            inRangeCount = questCount,
                            areaQuestCount = areaQuestCount,
                            areaQuestDiscoveredCount = areaQuestDiscoveredCount
                        },
                        monsters = new PolygonTooltipMonsterSummary
                        {
                            yellowCount = cachedMonsterSummary.yellowCount,
                            orangeCount = cachedMonsterSummary.orangeCount,
                            redCount = cachedMonsterSummary.redCount,
                            purpleCount = cachedMonsterSummary.purpleCount,
                            namedCount = namedCount,
                            namedDiscoveredCount = namedDiscoveredCount,
                        }
                    },
                    progress = new
                    {
                        current = exploredThings,
                        max = totalThings,
                        percent = totalThings <= 0 ? 100 : (int)Math.Round((double)exploredThings / totalThings * 100),
                        missing = missingThings != null ? missingThings : (IEnumerable<object>)Array.Empty<object>()
                    },
                    points = polygon.Points
                });
            }

            await c.Response.WriteAsJsonAsync(new { success = true, polygons, tome = tomeStatus });
        }
    }

    internal class ExplorationPolygonsDto
    {
        public int zoneId { get; set; }
    }
}
