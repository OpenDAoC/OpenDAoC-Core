using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// The static BT Map fog regions: 25-30 hand-shaped-looking regions per overworld zone, made once by
    /// tools/map-regions/generate_map_regions.py from terrain, water, towns, buildings and mob camps and
    /// embedded in the server as map_regions.json. Entering a region reveals all of it. Regions have no
    /// link to exploration points.
    /// </summary>
    public static class MapRegions
    {
        /// <summary>Lookup raster resolution per zone (512 units per cell on a normal zone).</summary>
        public const int LookupSize = 128;

        /// <summary>Regions are stored as a bit mask per zone.</summary>
        public const int MaxRegionsPerZone = 64;

        private const string ResourceName = "map_regions.json";
        private const int ZoneUnits = 65536;

        public sealed class Region
        {
            [JsonProperty("id")] public int Id { get; set; }
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("kind")] public string Kind { get; set; }
            [JsonProperty("x")] public int X { get; set; }
            [JsonProperty("y")] public int Y { get; set; }
            /// <summary>Outer ring first, then holes. Points are [x, y] in zone units (0..65536).</summary>
            [JsonProperty("rings")] public int[][][] Rings { get; set; }
        }

        public sealed class ZoneRegions
        {
            public ushort ZoneId { get; init; }
            public Region[] Regions { get; init; }
            /// <summary>Region id per lookup cell (0 = none).</summary>
            internal byte[] Lookup { get; init; }
            /// <summary>Region JSON for the launcher, serialised once.</summary>
            public string RegionsJson { get; init; }
            public ulong AllMask { get; init; }
        }

        private sealed class FileDto
        {
            [JsonProperty("version")] public int Version { get; set; }
            [JsonProperty("zones")] public Dictionary<string, ZoneDto> Zones { get; set; }
        }

        private sealed class ZoneDto
        {
            [JsonProperty("name")] public string Name { get; set; }
            [JsonProperty("regions")] public Region[] Regions { get; set; }
        }

        private static readonly Lazy<Dictionary<ushort, ZoneRegions>> Zones = new(Load);
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(typeof(MapRegions));

        /// <summary>Regions of a zone, or null when the zone has none (dungeons, cities, housing).</summary>
        public static ZoneRegions Get(ushort zoneId)
        {
            return Zones.Value.TryGetValue(zoneId, out ZoneRegions zone) ? zone : null;
        }

        public static IEnumerable<ushort> ZoneIds => Zones.Value.Keys;

        /// <summary>The region id at a zone relative point, 0 when the zone has no regions.</summary>
        public static int RegionAt(ushort zoneId, int zoneX, int zoneY, int zoneWidth = ZoneUnits, int zoneHeight = ZoneUnits)
        {
            ZoneRegions zone = Get(zoneId);
            if (zone == null)
            {
                return 0;
            }

            int cell = CellIndex(zoneX, zoneY, zoneWidth, zoneHeight);
            return cell < 0 ? 0 : zone.Lookup[cell];
        }

        /// <summary>Lookup cell of a zone relative point, or -1 outside the zone.</summary>
        public static int CellIndex(int zoneX, int zoneY, int zoneWidth, int zoneHeight)
        {
            if (zoneWidth <= 0) zoneWidth = ZoneUnits;
            if (zoneHeight <= 0) zoneHeight = ZoneUnits;
            if (zoneX < 0 || zoneY < 0 || zoneX >= zoneWidth || zoneY >= zoneHeight)
            {
                return -1;
            }

            int cx = (int)((long)zoneX * LookupSize / zoneWidth);
            int cy = (int)((long)zoneY * LookupSize / zoneHeight);
            return cy * LookupSize + cx;
        }

        private static Dictionary<ushort, ZoneRegions> Load()
        {
            var result = new Dictionary<ushort, ZoneRegions>();
            try
            {
                using Stream stream = OpenResource();
                if (stream == null)
                {
                    Log.Error($"{ResourceName} is not embedded; BT Map fog is off");
                    return result;
                }

                using var reader = new StreamReader(stream);
                FileDto file = JsonConvert.DeserializeObject<FileDto>(reader.ReadToEnd());
                foreach ((string key, ZoneDto dto) in file?.Zones ?? new Dictionary<string, ZoneDto>())
                {
                    if (!ushort.TryParse(key, out ushort zoneId) || dto?.Regions == null || dto.Regions.Length == 0)
                    {
                        continue;
                    }

                    result[zoneId] = Build(zoneId, dto.Regions);
                }

                Log.Info($"BT Map fog: {result.Values.Sum(z => z.Regions.Length)} regions in {result.Count} zones");
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to load {ResourceName}", ex);
            }

            return result;
        }

        private static Stream OpenResource()
        {
            Assembly assembly = typeof(MapRegions).Assembly;
            string name = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(ResourceName, StringComparison.OrdinalIgnoreCase));
            return name == null ? null : assembly.GetManifestResourceStream(name);
        }

        internal static ZoneRegions Build(ushort zoneId, Region[] regions)
        {
            regions = regions
                .Where(r => r != null && r.Id >= 1 && r.Id <= MaxRegionsPerZone && r.Rings is { Length: > 0 })
                .ToArray();
            var lookup = new byte[LookupSize * LookupSize];
            double cell = (double)ZoneUnits / LookupSize;
            foreach (Region region in regions)
            {
                int[][] outer = region.Rings[0];
                int minX = outer.Min(p => p[0]), maxX = outer.Max(p => p[0]);
                int minY = outer.Min(p => p[1]), maxY = outer.Max(p => p[1]);
                int cx0 = Math.Max(0, (int)(minX / cell)), cx1 = Math.Min(LookupSize - 1, (int)(maxX / cell));
                int cy0 = Math.Max(0, (int)(minY / cell)), cy1 = Math.Min(LookupSize - 1, (int)(maxY / cell));
                for (int cy = cy0; cy <= cy1; cy++)
                {
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        double x = (cx + 0.5) * cell, y = (cy + 0.5) * cell;
                        if (lookup[cy * LookupSize + cx] == 0 && Contains(region, x, y))
                        {
                            lookup[cy * LookupSize + cx] = (byte)region.Id;
                        }
                    }
                }
            }

            FillGaps(lookup);
            ulong all = 0;
            foreach (Region region in regions)
            {
                all |= Bit(region.Id);
            }

            return new ZoneRegions
            {
                ZoneId = zoneId,
                Regions = regions,
                Lookup = lookup,
                AllMask = all,
                RegionsJson = JsonConvert.SerializeObject(regions)
            };
        }

        public static ulong Bit(int regionId) => regionId is >= 1 and <= MaxRegionsPerZone ? 1UL << (regionId - 1) : 0;

        /// <summary>Even-odd test over all rings, so holes are excluded.</summary>
        public static bool Contains(Region region, double x, double y)
        {
            bool inside = false;
            foreach (int[][] ring in region.Rings)
            {
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                {
                    double xi = ring[i][0], yi = ring[i][1], xj = ring[j][0], yj = ring[j][1];
                    if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                    {
                        inside = !inside;
                    }
                }
            }

            return inside;
        }

        /// <summary>Cells on a seam between two simplified outlines take a neighbour's region.</summary>
        private static void FillGaps(byte[] lookup)
        {
            var queue = new Queue<int>();
            for (int i = 0; i < lookup.Length; i++)
            {
                if (lookup[i] != 0)
                {
                    queue.Enqueue(i);
                }
            }

            if (queue.Count == 0)
            {
                return;
            }

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % LookupSize, y = i / LookupSize;
                Span<int> next = stackalloc int[] { x > 0 ? i - 1 : -1, x < LookupSize - 1 ? i + 1 : -1, y > 0 ? i - LookupSize : -1, y < LookupSize - 1 ? i + LookupSize : -1 };
                foreach (int n in next)
                {
                    if (n >= 0 && lookup[n] == 0)
                    {
                        lookup[n] = lookup[i];
                        queue.Enqueue(n);
                    }
                }
            }
        }
    }
}
