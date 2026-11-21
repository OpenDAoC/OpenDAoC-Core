using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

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
        public int greyCount { get; set; }
        public int greenCount { get; set; }
        public int blueCount { get; set; }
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

    internal sealed class ExplorationPolygonsErrorResponse
    {
        public bool success { get; set; }
        public string error { get; set; }
    }

    internal sealed class ExplorationPolygonsResponse
    {
        public bool success { get; set; }
        public List<ExplorationPolygonDto> polygons { get; set; }
        public ExplorationProgressService.NamedTomeStatus tome { get; set; }
    }

    internal sealed class ExplorationPolygonDto
    {
        public string npcId { get; set; }
        public string name { get; set; }
        public bool discovered { get; set; }
        public int aggroRange { get; set; }
        public int cx { get; set; }
        public int cy { get; set; }
        public PolygonTooltipSummary tooltip { get; set; }
        public ExplorationPolygonProgressDto progress { get; set; }
        public PolygonPointDto[] points { get; set; }
    }

    internal sealed class ExplorationPolygonProgressDto
    {
        public int current { get; set; }
        public int max { get; set; }
        public int percent { get; set; }
        public List<ExplorationPolygonMissingThingDto> missing { get; set; }
    }

    internal sealed class ExplorationPolygonMissingThingDto
    {
        public string type { get; set; }
        public string name { get; set; }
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
        public string[][] MobExaminedKeysByPolygon { get; set; } = Array.Empty<string[]>();
        public string[][] DiscoverableAreaIdsByPolygon { get; set; } = Array.Empty<string[]>();
    }

    internal sealed class ExplorationPolygonLevelCacheEntry
    {
        public int[][] AvailableQuestIdsByPolygon { get; set; } = Array.Empty<int[]>();
        public int[][] AvailableAreaQuestIdsByPolygon { get; set; } = Array.Empty<int[]>();
        public PolygonTooltipMonsterSummary[] MonsterSummaries { get; set; } = Array.Empty<PolygonTooltipMonsterSummary>();
    }

    internal sealed class ExplorationPolygonPlayerResponseCacheEntry
    {
        public ushort ZoneId { get; set; }
        public long QuestStateVersion { get; set; }
        public long ExplorationStateVersion { get; set; }
        public long AvailableQuestCatalogVersion { get; set; }
        public long NamedRosterVersion { get; set; }
        public byte PlayerLevel { get; set; }
        public eRealm Realm { get; set; }
        public List<ExplorationPolygonDto> Polygons { get; set; } = new();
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
        // Keep only the most recently requested zone response on a player. The zone ID is part of
        // the value and is validated below, so a key per visited zone only retained old responses.
        private const string PlayerResponseCacheKey = "EXPLORE_POLYGON_RESPONSE";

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

            var zoneCaches = new Dictionary<ushort, ExplorationZonePolygonCacheEntry>();
            foreach (ushort zoneId in zoneIds)
            {
                zoneCaches[zoneId] = BuildZonePolygonCache(zoneId, worldNpcsByZone);
            }

            lock (CacheLock)
            {
                _zonePolygonCacheByZone = zoneCaches;
            }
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
            zoneCache.MobExaminedKeysByPolygon = BuildMobExaminedKeysByPolygon(zoneCache.MonstersByPolygon);
            zoneCache.DiscoverableAreaIdsByPolygon = BuildDiscoverableAreaIdsByPolygon(zoneCache, zone);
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
                NpcId = ExplorationProgressService.GetZoneTomeKey(zoneId: zone.ID),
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
            zoneCache.MobExaminedKeysByPolygon = BuildMobExaminedKeysByPolygon(zoneCache.MonstersByPolygon);
            zoneCache.DiscoverableAreaIdsByPolygon = BuildDiscoverableAreaIdsByPolygon(zoneCache, zone);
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

        private static string[][] BuildMobExaminedKeysByPolygon(GameNPC[][] monstersByPolygon)
        {
            if (monstersByPolygon == null || monstersByPolygon.Length == 0)
            {
                return Array.Empty<string[]>();
            }

            var keysByPolygon = new string[monstersByPolygon.Length][];
            for (int polygonIndex = 0; polygonIndex < monstersByPolygon.Length; polygonIndex++)
            {
                GameNPC[] monsters = monstersByPolygon[polygonIndex];
                if (monsters == null || monsters.Length == 0)
                {
                    keysByPolygon[polygonIndex] = Array.Empty<string>();
                    continue;
                }

                var keys = new List<string>(monsters.Length);
                for (int monsterIndex = 0; monsterIndex < monsters.Length; monsterIndex++)
                {
                    string key = ExplorationProgressService.GetMobExaminedKey(monsters[monsterIndex]);
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        keys.Add(key);
                    }
                }

                keysByPolygon[polygonIndex] = keys.Count == 0 ? Array.Empty<string>() : keys.ToArray();
            }

            return keysByPolygon;
        }

        private static string[][] BuildDiscoverableAreaIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, Zone zone)
        {
            var areaIdsByPolygon = new List<string>[zoneCache.Polygons.Length];
            for (int i = 0; i < areaIdsByPolygon.Length; i++)
                areaIdsByPolygon[i] = new List<string>();

            if (zone != null)
            {
                foreach (ExplorationAreaControllerNPC npc in ExplorationAreaControllerNPC.Areas)
                {
                    if (npc?.CurrentZone?.ID != zone.ID || npc.Brain is not NPCAreaBrain)
                        continue;

                    int zoneX = npc.X - zone.XOffset;
                    int zoneY = npc.Y - zone.YOffset;
                    int polygonIndex = FindPolygonIndex(zoneCache, zoneX, zoneY);
                    if (polygonIndex >= 0)
                        areaIdsByPolygon[polygonIndex].Add(npc.InternalID);
                }
            }

            var compact = new string[areaIdsByPolygon.Length][];
            for (int i = 0; i < areaIdsByPolygon.Length; i++)
                compact[i] = areaIdsByPolygon[i].Count > 0 ? areaIdsByPolygon[i].ToArray() : Array.Empty<string>();
            return compact;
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

        private static IReadOnlyList<string> GetCachedMobExaminedKeysForPolygon(ExplorationZonePolygonCacheEntry zoneCache, int polygonIndex)
        {
            if (zoneCache.MobExaminedKeysByPolygon == null
                || polygonIndex < 0
                || polygonIndex >= zoneCache.MobExaminedKeysByPolygon.Length
                || zoneCache.MobExaminedKeysByPolygon[polygonIndex] == null)
            {
                return Array.Empty<string>();
            }

            return zoneCache.MobExaminedKeysByPolygon[polygonIndex];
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

        internal static int FindPolygonIndex(ushort zoneId, int x, int y)
        {
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            return FindPolygonIndex(zoneCache, x, y);
        }

        /// <summary>
        /// Map fog cells (see MapFog.MapFogGrid) covered by the polygons this player had discovered under
        /// the old polygon fog, per overworld zone. Used once to carry the old reveal over to the grid.
        /// </summary>
        internal static List<(ushort ZoneId, List<int> Cells)> GetDiscoveredPolygonFogCells(IReadOnlySet<string> explored)
        {
            var result = new List<(ushort, List<int>)>();
            if (explored == null || explored.Count == 0)
            {
                return result;
            }

            var zoneIds = new HashSet<ushort>();
            foreach (ExplorationAreaControllerNPC area in ExplorationAreaControllerNPC.Areas.ToArray())
            {
                if (area?.CurrentZone != null && explored.Contains(area.InternalID))
                {
                    zoneIds.Add(area.CurrentZone.ID);
                }
            }

            ExplorationZonePolygonCacheEntry[] zoneCaches = zoneIds.Select(GetOrBuildZonePolygonCache).ToArray();
            int grid = MapFog.MapFogGrid.GridSize;
            foreach (ExplorationZonePolygonCacheEntry zoneCache in zoneCaches)
            {
                Zone zone = WorldMgr.GetZone(zoneCache.ZoneId);
                if (zone == null || zone.IsDungeon || zone.Width <= 0 || zone.Height <= 0)
                {
                    continue;
                }

                double cellW = zone.Width / (double)grid;
                double cellH = zone.Height / (double)grid;
                List<int> cells = null;
                foreach (ExplorationPolygonDefinition polygon in zoneCache.Polygons)
                {
                    if (!explored.Contains(polygon.NpcId))
                    {
                        continue;
                    }

                    int cx0 = Math.Max(0, (int)(polygon.MinX / cellW));
                    int cx1 = Math.Min(grid - 1, (int)(polygon.MaxX / cellW));
                    int cy0 = Math.Max(0, (int)(polygon.MinY / cellH));
                    int cy1 = Math.Min(grid - 1, (int)(polygon.MaxY / cellH));
                    for (int cy = cy0; cy <= cy1; cy++)
                    {
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int x = (int)((cx + 0.5) * cellW);
                            int y = (int)((cy + 0.5) * cellH);
                            if (ContainsPoint(polygon, x, y))
                            {
                                (cells ??= new List<int>()).Add(cy * grid + cx);
                            }
                        }
                    }
                }

                if (cells != null)
                {
                    result.Add((zoneCache.ZoneId, cells));
                }
            }

            return result;
        }

        /// <summary>The polygon containing a zone relative point, or null when the point falls in none.</summary>
        internal static ExplorationPolygonDefinition FindPolygon(ushort zoneId, int x, int y)
        {
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            int polygonIndex = FindPolygonIndex(zoneCache, x, y);
            return polygonIndex < 0 ? null : zoneCache.Polygons[polygonIndex];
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

        internal static IReadOnlyList<string> GetHostileMobExaminedKeysInPolygon(ushort zoneId, int x, int y)
        {
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            int polygonIndex = FindPolygonIndex(zoneCache, x, y);
            if (polygonIndex < 0)
            {
                return Array.Empty<string>();
            }

            return GetCachedMobExaminedKeysForPolygon(zoneCache, polygonIndex);
        }

        internal static IReadOnlyList<string> GetHostileMobExaminedKeysForPolygon(ushort zoneId, int polygonIndex)
        {
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            return GetCachedMobExaminedKeysForPolygon(zoneCache, polygonIndex);
        }

        private static bool HasExaminedMonsterInPolygon(BTPlayer player, ExplorationZonePolygonCacheEntry zoneCache, int polygonIndex)
        {
            if (player == null)
            {
                return false;
            }

            return ExplorationProgressService.HasAnyExplored(player, GetCachedMobExaminedKeysForPolygon(zoneCache, polygonIndex));
        }

        private static bool IsQuestInLevelRange(int recommendedLevel, byte playerLevel)
        {
            int minimumRecommendedLevel = Math.Max(0, playerLevel - 1);
            int maximumRecommendedLevel = playerLevel + 5;

            return recommendedLevel >= minimumRecommendedLevel && recommendedLevel <= maximumRecommendedLevel;
        }

        private static ExplorationPolygonLevelCacheEntry GetOrBuildLevelCache(ExplorationZonePolygonCacheEntry zoneCache, eRealm realm, byte playerLevel)
        {
            long questCatalogVersion = GetQuests.AvailableQuestCatalogVersion;
            string cacheKey = $"EXPLORE_POLYGON_ZONE_{zoneCache.ZoneId}_REALM_{(int)realm}_LEVEL_{playerLevel}_QUESTS_{questCatalogVersion}";
            return BTCache.GetOrUpdate(cacheKey, () => BuildLevelCache(zoneCache, realm, playerLevel), LevelCacheSeconds);
        }

        private static ExplorationPolygonLevelCacheEntry BuildLevelCache(ExplorationZonePolygonCacheEntry zoneCache, eRealm realm, byte playerLevel)
        {
            List<int>[] availableQuestIdsByPolygon = CreateQuestIdBuckets(zoneCache.Polygons.Length);
            List<int>[] availableAreaQuestIdsByPolygon = CreateQuestIdBuckets(zoneCache.Polygons.Length);

            if (realm != eRealm.None)
            {
                foreach (GetQuests.QuestMapMarkerSummary marker in GetQuests.GetAvailableQuestMarkerSummaries(realm, playerLevel))
                {
                    if (marker.ZoneId != zoneCache.ZoneId || !IsQuestInLevelRange(marker.RecommendedLevel, playerLevel))
                    {
                        continue;
                    }

                    int polygonIndex = FindPolygonIndex(zoneCache, marker.X, marker.Y);
                    if (polygonIndex >= 0)
                    {
                        AddUniqueQuestId(availableQuestIdsByPolygon, polygonIndex, marker.QuestId);
                        if (marker.IsAreaQuest)
                        {
                            AddUniqueQuestId(availableAreaQuestIdsByPolygon, polygonIndex, marker.QuestId);
                        }
                    }
                }
            }

            PolygonTooltipMonsterSummary[] monsterSummaries = BuildMonsterSummaries(zoneCache, playerLevel);
            return new ExplorationPolygonLevelCacheEntry
            {
                AvailableQuestIdsByPolygon = CompactQuestIdBuckets(availableQuestIdsByPolygon),
                AvailableAreaQuestIdsByPolygon = CompactQuestIdBuckets(availableAreaQuestIdsByPolygon),
                MonsterSummaries = monsterSummaries
            };
        }

        private static List<int>[] CreateQuestIdBuckets(int count)
        {
            return new List<int>[count];
        }

        private static void AddUniqueQuestId(List<int>[] questIdsByPolygon, int polygonIndex, int questId)
        {
            List<int> questIds = questIdsByPolygon[polygonIndex];
            if (questIds == null)
            {
                questIdsByPolygon[polygonIndex] = new List<int> { questId };
                return;
            }

            if (!questIds.Contains(questId))
            {
                questIds.Add(questId);
            }
        }

        private static int[][] CompactQuestIdBuckets(List<int>[] questIdsByPolygon)
        {
            var compact = new int[questIdsByPolygon.Length][];
            for (int i = 0; i < questIdsByPolygon.Length; i++)
            {
                List<int> questIds = questIdsByPolygon[i];
                if (questIds == null || questIds.Count == 0)
                {
                    compact[i] = Array.Empty<int>();
                    continue;
                }

                questIds.Sort();
                compact[i] = questIds.ToArray();
            }

            return compact;
        }

        private static bool ContainsQuestId(IReadOnlyList<int> questIds, int questId)
        {
            if (questIds == null)
            {
                return false;
            }

            for (int i = 0; i < questIds.Count; i++)
            {
                if (questIds[i] == questId)
                {
                    return true;
                }
            }

            return false;
        }

        private static PolygonTooltipMonsterSummary[] BuildMonsterSummaries(ExplorationZonePolygonCacheEntry zoneCache, byte playerLevel)
        {
            var monsterSummaries = new PolygonTooltipMonsterSummary[zoneCache.Polygons.Length];
            for (int i = 0; i < monsterSummaries.Length; i++)
            {
                monsterSummaries[i] = new PolygonTooltipMonsterSummary();
            }

            if (zoneCache.Polygons.Length == 0)
            {
                return monsterSummaries;
            }

            for (int polygonIndex = 0; polygonIndex < zoneCache.Polygons.Length; polygonIndex++)
            {
                PolygonTooltipMonsterSummary monsterSummary = monsterSummaries[polygonIndex];
                foreach (GameNPC zoneMob in GetCachedMonstersForPolygon(zoneCache, polygonIndex))
                {
                    if (zoneMob.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS) || zoneMob.Flags.HasFlag(GameNPC.eFlags.PEACE) || zoneMob is GameTrainingDummy)
                        continue;

                    ConColor conColor = (ConColor)GameObject.GetConLevel(playerLevel, zoneMob.LevelToUse);
                    switch (conColor)
                    {
                        case ConColor.Grey:
                            monsterSummary.greyCount++;
                            break;
                        case ConColor.Green:
                            monsterSummary.greenCount++;
                            break;
                        case ConColor.Blue:
                            monsterSummary.blueCount++;
                            break;
                        case ConColor.Yellow:
                            monsterSummary.yellowCount++;
                            break;
                        case ConColor.Orange:
                            monsterSummary.orangeCount++;
                            break;
                        case ConColor.Red:
                            monsterSummary.redCount++;
                            break;
                        case ConColor.Purple:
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

        private static int[][] BuildPlayerQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, IEnumerable<PlayerRewardQuestProgress> playerQuests)
        {
            List<int>[] playerQuestIdsByPolygon = CreateQuestIdBuckets(zoneCache.Polygons.Length);

            if (playerQuests == null)
            {
                return CompactQuestIdBuckets(playerQuestIdsByPolygon);
            }

            foreach (PlayerRewardQuestProgress quest in playerQuests)
            {
                if (quest == null || string.Equals(quest.Category, "ingameonly", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                AddQuestMarkersByPolygon(zoneCache, playerQuestIdsByPolygon, quest, includeOnlyAreaQuests: false);
            }

            return CompactQuestIdBuckets(playerQuestIdsByPolygon);
        }

        private static int[][] BuildPlayerAreaQuestIdsByPolygon(ExplorationZonePolygonCacheEntry zoneCache, IEnumerable<PlayerRewardQuestProgress> playerQuests)
        {
            List<int>[] playerAreaQuestIdsByPolygon = CreateQuestIdBuckets(zoneCache.Polygons.Length);

            if (playerQuests == null)
            {
                return CompactQuestIdBuckets(playerAreaQuestIdsByPolygon);
            }

            foreach (PlayerRewardQuestProgress quest in playerQuests)
            {
                if (quest == null || !GetQuests.IsAreaQuest(quest))
                {
                    continue;
                }

                AddQuestMarkersByPolygon(zoneCache, playerAreaQuestIdsByPolygon, quest, includeOnlyAreaQuests: true);
            }

            return CompactQuestIdBuckets(playerAreaQuestIdsByPolygon);
        }

        private static void AddQuestMarkersByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            List<int>[] questIdsByPolygon,
            PlayerRewardQuestProgress quest,
            bool includeOnlyAreaQuests)
        {
            if (includeOnlyAreaQuests && !GetQuests.IsAreaQuest(quest))
            {
                return;
            }

            foreach (BTUIMapMarker marker in EnumerateQuestMarkersForPolygonSummary(quest))
            {
                if (marker == null || marker.zoneId != zoneCache.ZoneId)
                {
                    continue;
                }

                int polygonIndex = FindPolygonIndex(zoneCache, marker.x, marker.y);
                if (polygonIndex >= 0)
                {
                    AddUniqueQuestId(questIdsByPolygon, polygonIndex, quest.ID);
                }
            }
        }

        private static IEnumerable<BTUIMapMarker> EnumerateQuestMarkersForPolygonSummary(PlayerRewardQuestProgress quest)
        {
            if (quest == null)
            {
                yield break;
            }

            RewardQuestTemplate template = quest.QuestTemplate;
            if (template == null)
            {
                yield break;
            }

            foreach (BTUIMapMarker marker in template.MarkersForRead)
            {
                yield return marker;
            }

            bool addedActiveMarkers = false;
            if (quest.Goals != null)
            {
                foreach (DQRQuestGoal progressGoal in quest.Goals)
                {
                    if (!IsGoalActiveForPolygonSummary(quest, progressGoal))
                    {
                        continue;
                    }

                    DQRQuestGoal templateGoal = template.GetGoalById(progressGoal.ID);
                    if (templateGoal?.MapMarkers == null || templateGoal.MapMarkers.Count == 0)
                    {
                        continue;
                    }

                    foreach (BTUIMapMarker marker in templateGoal.MapMarkers)
                    {
                        yield return marker;
                    }

                    addedActiveMarkers = true;
                }
            }

            if (!addedActiveMarkers && quest.CurrentGoal != null)
            {
                DQRQuestGoal templateGoal = template.GetGoalById(quest.CurrentGoal.ID);
                if (templateGoal?.MapMarkers == null)
                {
                    yield break;
                }

                foreach (BTUIMapMarker marker in templateGoal.MapMarkers)
                {
                    yield return marker;
                }
            }
        }

        private static bool IsGoalActiveForPolygonSummary(PlayerRewardQuestProgress quest, DQRQuestGoal goal)
        {
            if (quest == null || goal == null)
            {
                return false;
            }

            if (quest is AreaQuest areaQuest && !areaQuest.IsAreaActive)
            {
                return false;
            }

            if (quest.IsInFieldQuest)
            {
                return !goal.IsAchieved && goal.Type != DQRQuestGoal.GoalType.InteractFinish;
            }

            DQRQuestGoal currentGoal = quest.CurrentGoal;
            return currentGoal != null && currentGoal.ID == goal.ID && currentGoal.Current < currentGoal.Target;
        }

        private static int GetQuestCount(ExplorationPolygonLevelCacheEntry levelCache, int[][] playerQuestIdsByPolygon, HashSet<int> finishedQuestIds, int polygonIndex)
        {
            int[] playerQuestIds = playerQuestIdsByPolygon[polygonIndex];
            int[] availableQuestIds = levelCache.AvailableQuestIdsByPolygon[polygonIndex];
            int questCount = playerQuestIds.Length;

            foreach (int questId in availableQuestIds)
            {
                if (ContainsQuestId(playerQuestIds, questId) || (finishedQuestIds?.Contains(questId) ?? false))
                {
                    continue;
                }

                questCount++;
            }

            return questCount;
        }

        private static int[][] BuildFinishedAreaQuestIdsByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            byte playerLevel,
            IEnumerable<PlayerRewardQuestProgress> finishedRewardQuests)
        {
            List<int>[] finishedAreaQuestIdsByPolygon = CreateQuestIdBuckets(zoneCache.Polygons.Length);

            if (finishedRewardQuests == null)
            {
                return CompactQuestIdBuckets(finishedAreaQuestIdsByPolygon);
            }

            foreach (PlayerRewardQuestProgress finishedRewardQuest in finishedRewardQuests)
            {
                if (finishedRewardQuest == null
                    || !GetQuests.IsAreaQuest(finishedRewardQuest)
                    || !IsQuestInLevelRange(finishedRewardQuest.DBDataQuest?.RecommendedLevel ?? 0, playerLevel))
                {
                    continue;
                }

                AddQuestMarkersByPolygon(zoneCache, finishedAreaQuestIdsByPolygon, finishedRewardQuest, includeOnlyAreaQuests: true);
            }

            return CompactQuestIdBuckets(finishedAreaQuestIdsByPolygon);
        }

        private static (int discovered, int total) GetAreaQuestProgress(
            ExplorationPolygonLevelCacheEntry levelCache,
            int[][] playerAreaQuestIdsByPolygon,
            int[][] finishedAreaQuestIdsByPolygon,
            HashSet<int> finishedQuestIds,
            int polygonIndex,
            bool areaQuestMarkersRevealed)
        {
            int[] availableAreaQuestIds = levelCache.AvailableAreaQuestIdsByPolygon[polygonIndex];
            int[] playerAreaQuestIds = playerAreaQuestIdsByPolygon[polygonIndex];
            int[] finishedAreaQuestIds = finishedAreaQuestIdsByPolygon[polygonIndex];
            int totalCount = 0;
            int discoveredCount = 0;

            void VisitQuestId(int questId)
            {
                totalCount++;
                bool discovered = ContainsQuestId(playerAreaQuestIds, questId)
                    || ContainsQuestId(finishedAreaQuestIds, questId)
                    || (areaQuestMarkersRevealed && ContainsQuestId(availableAreaQuestIds, questId))
                    || (finishedQuestIds?.Contains(questId) ?? false);
                if (discovered)
                {
                    discoveredCount++;
                }
            }

            foreach (int questId in availableAreaQuestIds)
            {
                VisitQuestId(questId);
            }

            foreach (int questId in playerAreaQuestIds)
            {
                if (!ContainsQuestId(availableAreaQuestIds, questId))
                {
                    VisitQuestId(questId);
                }
            }

            foreach (int questId in finishedAreaQuestIds)
            {
                if (!ContainsQuestId(availableAreaQuestIds, questId) && !ContainsQuestId(playerAreaQuestIds, questId))
                {
                    VisitQuestId(questId);
                }
            }

            return (discoveredCount, totalCount);
        }

        private static ExplorationProgressService.NamedRosterEntry[][] GetOrBuildNamedRosterByPolygon(ExplorationZonePolygonCacheEntry zoneCache, Zone zone)
        {
            if (zone == null)
            {
                return Array.Empty<ExplorationProgressService.NamedRosterEntry[]>();
            }

            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> namedRoster = ExplorationProgressService.GetNamedRosterForZone(zone.ID);
            long namedRosterVersion = ExplorationProgressService.NamedRosterVersion;
            string cacheKey = $"EXPLORE_POLYGON_NAMED_ZONE_{zone.ID}_ROSTER_{namedRosterVersion}";
            return BTCache.GetOrUpdate(
                cacheKey,
                () => BuildNamedRosterByPolygon(zoneCache, zone, namedRoster),
                LevelCacheSeconds);
        }

        private static ExplorationProgressService.NamedRosterEntry[][] BuildNamedRosterByPolygon(
            ExplorationZonePolygonCacheEntry zoneCache,
            Zone zone,
            IReadOnlyList<ExplorationProgressService.NamedRosterEntry> namedRoster)
        {
            var namedByPolygon = new List<ExplorationProgressService.NamedRosterEntry>[zoneCache.Polygons.Length];

            if (zone == null || namedRoster == null)
            {
                return CompactNamedRosterBuckets(namedByPolygon);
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

            return CompactNamedRosterBuckets(namedByPolygon);
        }

        private static ExplorationProgressService.NamedRosterEntry[][] CompactNamedRosterBuckets(List<ExplorationProgressService.NamedRosterEntry>[] namedByPolygon)
        {
            var compact = new ExplorationProgressService.NamedRosterEntry[namedByPolygon.Length][];
            for (int i = 0; i < namedByPolygon.Length; i++)
            {
                compact[i] = namedByPolygon[i]?.ToArray() ?? Array.Empty<ExplorationProgressService.NamedRosterEntry>();
            }

            return compact;
        }

        private static ExplorationPolygonPlayerResponseCacheEntry GetOrBuildPlayerResponseCache(
            BTPlayer player,
            Zone zone,
            ExplorationZonePolygonCacheEntry zoneCache,
            eRealm playerRealm,
            byte playerLevel)
        {
            long questStateVersion = player?.QuestStateVersion ?? 0;
            long explorationStateVersion = player?.ExplorationStateVersion ?? 0;
            long availableQuestCatalogVersion = GetQuests.AvailableQuestCatalogVersion;
            long namedRosterVersion = 0;
            string cacheKey = PlayerResponseCacheKey;

            ExplorationPolygonPlayerResponseCacheEntry cached = player?.TempProperties.GetProperty<ExplorationPolygonPlayerResponseCacheEntry>(cacheKey);
            if (cached != null
                && cached.ZoneId == zoneCache.ZoneId
                && cached.QuestStateVersion == questStateVersion
                && cached.ExplorationStateVersion == explorationStateVersion
                && cached.AvailableQuestCatalogVersion == availableQuestCatalogVersion
                && cached.NamedRosterVersion == namedRosterVersion
                && cached.PlayerLevel == playerLevel
                && cached.Realm == playerRealm)
            {
                return cached;
            }

            ExplorationPolygonPlayerResponseCacheEntry built = BuildPlayerResponseCache(
                player,
                zone,
                zoneCache,
                playerRealm,
                playerLevel,
                questStateVersion,
                explorationStateVersion,
                availableQuestCatalogVersion,
                namedRosterVersion);

            if (player != null
                && built.QuestStateVersion == player.QuestStateVersion
                && built.ExplorationStateVersion == player.ExplorationStateVersion)
            {
                player.TempProperties.SetProperty(cacheKey, built);
            }

            return built;
        }

        private static ExplorationPolygonPlayerResponseCacheEntry BuildPlayerResponseCache(
            BTPlayer player,
            Zone zone,
            ExplorationZonePolygonCacheEntry zoneCache,
            eRealm playerRealm,
            byte playerLevel,
            long questStateVersion,
            long explorationStateVersion,
            long availableQuestCatalogVersion,
            long namedRosterVersion)
        {
            ExplorationPolygonLevelCacheEntry levelCache = GetOrBuildLevelCache(zoneCache, playerRealm, playerLevel);
            List<PlayerRewardQuestProgress> playerQuests = new List<PlayerRewardQuestProgress>();
            List<PlayerRewardQuestProgress> finishedRewardQuests = new List<PlayerRewardQuestProgress>();

            if (player != null)
            {
                foreach (AbstractQuest quest in player.QuestList.Keys)
                {
                    if (quest is PlayerRewardQuestProgress rewardQuest && IsQuestInLevelRange(rewardQuest.DBDataQuest?.RecommendedLevel ?? 0, playerLevel))
                    {
                        playerQuests.Add(rewardQuest);
                    }
                }

                foreach (AbstractQuest finishedQuest in player.GetFinishedQuests())
                {
                    if (finishedQuest is PlayerRewardQuestProgress rewardQuest)
                    {
                        finishedRewardQuests.Add(rewardQuest);
                    }
                }
            }

            int[][] playerQuestIdsByPolygon = BuildPlayerQuestIdsByPolygon(zoneCache, playerQuests);
            int[][] playerAreaQuestIdsByPolygon = BuildPlayerAreaQuestIdsByPolygon(zoneCache, playerQuests);
            int[][] finishedAreaQuestIdsByPolygon = BuildFinishedAreaQuestIdsByPolygon(zoneCache, playerLevel, finishedRewardQuests);
            HashSet<int> finishedQuestIds = null;
            if (finishedRewardQuests.Count > 0)
            {
                finishedQuestIds = new HashSet<int>();
                foreach (PlayerRewardQuestProgress finishedRewardQuest in finishedRewardQuests)
                {
                    finishedQuestIds.Add(finishedRewardQuest.ID);
                }
            }

            ExplorationProgressService.NamedRosterEntry[][] namedRosterByPolygon = GetOrBuildNamedRosterByPolygon(zoneCache, zone);
            bool isDungeon = zone?.IsDungeon == true;
            bool isMissingDungeonTome = isDungeon
                && player != null
                && !ExplorationProgressService.HasZoneTome(player: player, zoneId: zone.ID);
            var polygons = new List<ExplorationPolygonDto>(zoneCache.Polygons.Length);
            for (int index = 0; index < zoneCache.Polygons.Length; index++)
            {
                ExplorationPolygonDefinition polygon = zoneCache.Polygons[index];
                bool discovered = isDungeon || (player?.ExploreList?.Contains(polygon.NpcId) ?? false);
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
                string[] discoverableAreaIds = index < zoneCache.DiscoverableAreaIdsByPolygon.Length
                    ? zoneCache.DiscoverableAreaIdsByPolygon[index]
                    : Array.Empty<string>();
                int totalThings = discoverableAreaIds.Length;
                int exploredThings = 0;
                if (player?.ExploreList != null)
                {
                    foreach (string areaId in discoverableAreaIds)
                    {
                        if (player.ExploreList.Contains(areaId))
                            exploredThings++;
                    }
                }
                int namedDiscoveredCount = 0;
                ExplorationProgressService.NamedRosterEntry[] namedInPolygon =
                    index < namedRosterByPolygon.Length ? namedRosterByPolygon[index] : Array.Empty<ExplorationProgressService.NamedRosterEntry>();
                int namedCount = namedInPolygon.Length;
                List<ExplorationPolygonMissingThingDto> missingThings = null;

                if (!discovered)
                {
                    missingThings = new List<ExplorationPolygonMissingThingDto>
                    {
                        new ExplorationPolygonMissingThingDto
                        {
                            type = "Area",
                            name = polygon.Name
                        }
                    };
                }
                else if (isMissingDungeonTome)
                {
                    missingThings = new List<ExplorationPolygonMissingThingDto>
                    {
                        new ExplorationPolygonMissingThingDto
                        {
                            type = "Tome",
                            name = $"Tome of {zone.Description}"
                        }
                    };
                }

                if (player != null)
                {
                    foreach (ExplorationProgressService.NamedRosterEntry named in namedInPolygon)
                    {
                        if (ExplorationProgressService.HasKilledNamed(player, named))
                        {
                            namedDiscoveredCount++;
                        }
                        else
                        {
                            missingThings ??= new List<ExplorationPolygonMissingThingDto>();
                            missingThings.Add(new ExplorationPolygonMissingThingDto
                            {
                                type = "Named",
                                name = named.Name
                            });
                        }
                    }

                }

                polygons.Add(new ExplorationPolygonDto
                {
                    npcId = polygon.NpcId,
                    name = polygon.Name,
                    discovered = discovered,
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
                            greyCount = cachedMonsterSummary.greyCount,
                            greenCount = cachedMonsterSummary.greenCount,
                            blueCount = cachedMonsterSummary.blueCount,
                            yellowCount = cachedMonsterSummary.yellowCount,
                            orangeCount = cachedMonsterSummary.orangeCount,
                            redCount = cachedMonsterSummary.redCount,
                            purpleCount = cachedMonsterSummary.purpleCount,
                            namedCount = namedCount,
                            namedDiscoveredCount = namedDiscoveredCount,
                        }
                    },
                    progress = new ExplorationPolygonProgressDto
                    {
                        current = exploredThings,
                        max = totalThings,
                        percent = totalThings <= 0 ? 100 : (int)Math.Round((double)exploredThings / totalThings * 100),
                        missing = missingThings ?? new List<ExplorationPolygonMissingThingDto>()
                    },
                    points = polygon.Points
                });
            }

            return new ExplorationPolygonPlayerResponseCacheEntry
            {
                ZoneId = zoneCache.ZoneId,
                QuestStateVersion = questStateVersion,
                ExplorationStateVersion = explorationStateVersion,
                AvailableQuestCatalogVersion = availableQuestCatalogVersion,
                NamedRosterVersion = namedRosterVersion,
                PlayerLevel = playerLevel,
                Realm = playerRealm,
                Polygons = polygons
            };
        }

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            // Resolve the player through the base handler, which writes its own failure response when the
            // token is valid but the character is not in the world yet. This route used to resolve the token
            // itself and never null check the result, so the launcher's first request on login was answered
            // with a null player: every zone reported 0 named killed, no polygon discovered, and the tome
            // redeemer was picked for a realmless level 1 character.
            await base.HandleRequest(c, taskCompletionSource);

            BTPlayer player = Player;
            if (player == null)
            {
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            string body = await reader.ReadToEndAsync();
            ExplorationPolygonsDto dto = JsonConvert.DeserializeObject<ExplorationPolygonsDto>(body);
            if (dto == null)
            {
                await c.Response.WriteAsJsonAsync(new ExplorationPolygonsErrorResponse { success = false, error = "invalid request body" });
                return;
            }

            ushort zoneId = (ushort)dto.zoneId;
            var zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                await c.Response.WriteAsJsonAsync(new ExplorationPolygonsErrorResponse { success = false, error = "zone not found" });
                return;
            }

            ExplorationProgressService.NamedTomeStatus tomeStatus = ExplorationProgressService.GetNamedTomeStatus(player, zoneId);
            ExplorationZonePolygonCacheEntry zoneCache = GetOrBuildZonePolygonCache(zoneId);
            if (zoneCache.Polygons.Length == 0)
            {
                await c.Response.WriteAsJsonAsync(new ExplorationPolygonsResponse
                {
                    success = true,
                    polygons = new List<ExplorationPolygonDto>(),
                    tome = tomeStatus
                });
                return;
            }

            byte playerLevel = player.Level;
            eRealm playerRealm = player.Realm;
            ExplorationPolygonPlayerResponseCacheEntry polygonCache = GetOrBuildPlayerResponseCache(
                player,
                zone,
                zoneCache,
                playerRealm,
                playerLevel);

            await c.Response.WriteAsJsonAsync(new ExplorationPolygonsResponse
            {
                success = true,
                polygons = polygonCache.Polygons,
                tome = tomeStatus
            });
        }
    }

    internal class ExplorationPolygonsDto
    {
        public int zoneId { get; set; }
    }
}
