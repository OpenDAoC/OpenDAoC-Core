using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        /// Uses SutherlandÃ¢â‚¬â€œHodgman half-plane clipping.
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
            // Keep the side closer to si: dist(p) = nÃ‚Â·(p - mid) <= 0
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

        private static readonly object CacheLock = new();
        private static Dictionary<ushort, ExplorationZonePolygonCacheEntry> _zonePolygonCacheByZone = new();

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

        private static void WarmZonePolygonCaches()
        {
            var zoneIds = ExplorationAreaControllerNPC.Areas
                .Where(npc => npc.CurrentZone != null && npc.Brain is NPCAreaBrain areaBrain && areaBrain.AggroRange >= 1000)
                .Select(npc => npc.CurrentZone.ID)
                .Distinct()
                .ToList();

            var zoneCaches = new Dictionary<ushort, ExplorationZonePolygonCacheEntry>();
            foreach (ushort zoneId in zoneIds)
            {
                zoneCaches[zoneId] = BuildZonePolygonCache(zoneId);
            }

            lock (CacheLock)
            {
                _zonePolygonCacheByZone = zoneCaches;
            }
        }

        private static ExplorationZonePolygonCacheEntry GetOrBuildZonePolygonCache(ushort zoneId)
        {
            lock (CacheLock)
            {
                if (_zonePolygonCacheByZone.TryGetValue(zoneId, out ExplorationZonePolygonCacheEntry cachedZone))
                {
                    return cachedZone;
                }

                ExplorationZonePolygonCacheEntry builtZone = BuildZonePolygonCache(zoneId);
                _zonePolygonCacheByZone[zoneId] = builtZone;
                return builtZone;
            }
        }

        private static ExplorationZonePolygonCacheEntry BuildZonePolygonCache(ushort zoneId)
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
                return BuildDungeonZonePolygonCache(zone);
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

            return new ExplorationZonePolygonCacheEntry
            {
                ZoneId = zoneId,
                Polygons = polygons.ToArray()
            };
        }

        private static ExplorationZonePolygonCacheEntry BuildDungeonZonePolygonCache(Zone zone)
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

            return new ExplorationZonePolygonCacheEntry
            {
                ZoneId = zone.ID,
                Polygons = new[] { polygon }
            };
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

            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                return Array.Empty<GameNPC>();
            }

            return zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 0, 0, 0, false)
                .Where(npc =>
                {
                    if (npc.CurrentZone?.ID != zone.ID || npc.Realm != eRealm.None)
                    {
                        return false;
                    }

                    int zoneX = npc.X - zone.XOffset;
                    int zoneY = npc.Y - zone.YOffset;
                    return FindPolygonIndex(zoneCache, zoneX, zoneY) == polygonIndex;
                })
                .ToList();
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
            var availableQuestIdsByPolygon = zoneCache.Polygons
                .Select(_ => new HashSet<int>())
                .ToArray();
            var availableAreaQuestIdsByPolygon = zoneCache.Polygons
                .Select(_ => new HashSet<int>())
                .ToArray();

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
                            availableQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                            if (quest.IsAreaQuest)
                            {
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
            var zone = WorldMgr.GetZone(zoneCache.ZoneId);
            var monsterSummaries = zoneCache.Polygons
                .Select(_ => new PolygonTooltipMonsterSummary())
                .ToArray();

            if (zone == null || zoneCache.Polygons.Length == 0)
            {
                return monsterSummaries;
            }

            List<GameNPC> zoneMobs = zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 0, 0, 0, false)
                .Where(npc => npc.CurrentZone?.ID == zone.ID)
                .ToList();

            foreach (GameNPC zoneMob in zoneMobs)
            {
                int zoneX = zoneMob.X - zone.XOffset;
                int zoneY = zoneMob.Y - zone.YOffset;
                int polygonIndex = FindPolygonIndex(zoneCache, zoneX, zoneY);
                if (polygonIndex < 0)
                {
                    continue;
                }

                PolygonTooltipMonsterSummary monsterSummary = monsterSummaries[polygonIndex];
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

            return monsterSummaries;
        }

        private static HashSet<int>[] BuildPlayerQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, BTPlayer player, byte playerLevel)
        {
            var playerQuestIdsByPolygon = zoneCache.Polygons
                .Select(_ => new HashSet<int>())
                .ToArray();

            if (player == null)
            {
                return playerQuestIdsByPolygon;
            }

            List<BTUIQuest> playerQuests = GetQuestsInLevelRange(GetQuests.GetPlayerQuests(player), playerLevel);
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
                        playerQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                    }
                }
            }

            return playerQuestIdsByPolygon;
        }

        private static HashSet<int>[] BuildPlayerAreaQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, BTPlayer player, byte playerLevel)
        {
            var playerAreaQuestIdsByPolygon = zoneCache.Polygons
                .Select(_ => new HashSet<int>())
                .ToArray();

            if (player == null)
            {
                return playerAreaQuestIdsByPolygon;
            }

            List<BTUIQuest> playerQuests = GetQuestsInLevelRange(GetQuests.GetPlayerQuests(player), playerLevel);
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
                        playerAreaQuestIdsByPolygon[polygonIndex].Add(quest.ID);
                    }
                }
            }

            return playerAreaQuestIdsByPolygon;
        }

        private static int GetQuestCount(ExplorationPolygonLevelCacheEntry levelCache, HashSet<int>[] playerQuestIdsByPolygon, HashSet<int> finishedQuestIds, int polygonIndex)
        {
            HashSet<int> playerQuestIds = playerQuestIdsByPolygon[polygonIndex];
            int questCount = playerQuestIds.Count;

            foreach (int questId in levelCache.AvailableQuestIdsByPolygon[polygonIndex])
            {
                if (playerQuestIds.Contains(questId) || finishedQuestIds.Contains(questId))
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
            int questCount = playerAreaQuestIds.Count;

            foreach (int questId in levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex])
            {
                if (playerAreaQuestIds.Contains(questId) || finishedQuestIds.Contains(questId))
                {
                    continue;
                }

                questCount++;
            }

            return questCount;
        }

        private static HashSet<int>[] BuildFinishedAreaQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, BTPlayer player, byte playerLevel)
        {
            var finishedAreaQuestIdsByPolygon = zoneCache.Polygons
                .Select(_ => new HashSet<int>())
                .ToArray();

            if (player == null)
            {
                return finishedAreaQuestIdsByPolygon;
            }

            List<BTUIQuest> finishedAreaQuests = GetQuestsInLevelRange(player.GetFinishedQuests()
                    .Where(quest => quest is DQRewardQ)
                    .Select(quest => new BTUIQuest(quest as DQRewardQ, player))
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
            var totalQuestIds = new HashSet<int>(levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex]);
            totalQuestIds.UnionWith(playerAreaQuestIdsByPolygon[polygonIndex]);
            totalQuestIds.UnionWith(finishedAreaQuestIdsByPolygon[polygonIndex]);

            var discoveredQuestIds = new HashSet<int>(playerAreaQuestIdsByPolygon[polygonIndex]);
            discoveredQuestIds.UnionWith(finishedAreaQuestIdsByPolygon[polygonIndex]);

            if (areaQuestMarkersRevealed)
            {
                discoveredQuestIds.UnionWith(levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex]);
            }

            foreach (int questId in finishedQuestIds)
            {
                if (totalQuestIds.Contains(questId))
                {
                    discoveredQuestIds.Add(questId);
                }
            }

            return (discoveredQuestIds.Count, totalQuestIds.Count);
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
            HashSet<int>[] playerQuestIdsByPolygon = BuildPlayerQuestIdsByPolygon(zoneCache, player, playerLevel);
            HashSet<int>[] playerAreaQuestIdsByPolygon = BuildPlayerAreaQuestIdsByPolygon(zoneCache, player, playerLevel);
            HashSet<int>[] finishedAreaQuestIdsByPolygon = BuildFinishedAreaQuestIdsByPolygon(zoneCache, player, playerLevel);
            HashSet<int> finishedQuestIds = player?.GetFinishedQuests()
                .Where(quest => quest is DQRewardQ)
                .Select(quest => (quest as DQRewardQ).ID)
                .ToHashSet() ?? new HashSet<int>();

            var polygons = new List<object>(zoneCache.Polygons.Length);
            foreach ((ExplorationPolygonDefinition polygon, int index) in zoneCache.Polygons.Select((polygon, index) => (polygon, index)))
            {
                bool discovered = player?.ExploreList?.Contains(polygon.NpcId) ?? false;
                int questCount = GetQuestCount(levelCache, playerQuestIdsByPolygon, finishedQuestIds, index);
                PolygonTooltipMonsterSummary cachedMonsterSummary = levelCache.MonsterSummaries[index];
                bool areaQuestMarkersRevealed = player == null
                    || discovered
                    || ExplorationProgressService.HasExaminedMonsterInPolygon(player, zoneCache.ZoneId, polygon.CenterX, polygon.CenterY);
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
                var missingThings = new List<object>();
                if (!discovered)
                {
                    missingThings.Add(new
                    {
                        type = "Area",
                        name = polygon.Name
                    });
                }
                if (zone != null)
                {
                    var namedInPolygon = zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 0, 0, 0, false)
                        .Where(npc =>
                        {
                            if (npc.CurrentZone?.ID != zone.ID || !npc.IsNamed || npc.Realm != eRealm.None)
                            {
                                return false;
                            }

                            int zoneX = npc.X - zone.XOffset;
                            int zoneY = npc.Y - zone.YOffset;
                            return FindPolygonIndex(zoneCache, zoneX, zoneY) == index;
                        })
                        .GroupBy(npc => npc.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(group => group.First())
                        .ToList();

                    namedCount = namedInPolygon.Count;
                    totalThings += namedCount;
                    if (player != null)
                    {
                        namedDiscoveredCount = namedInPolygon.Count(npc => player.HasPlayerKilledMob(npc.Name));
                        exploredThings += namedDiscoveredCount;
                        missingThings.AddRange(namedInPolygon
                            .Where(npc => !player.HasPlayerKilledMob(npc.Name))
                            .Select(npc => new
                            {
                                type = "Named",
                                name = npc.Name
                            }));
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
                        missing = missingThings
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
