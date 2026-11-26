using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS;

namespace DOL.GS.MapFog
{
    /// <summary>
    /// What BT Map shows when you hover a territory: the places (exploration areas) and nameds in
    /// it, and its monster threat by con colour, the same rules the old exploration-cell tooltip used.
    /// What lies where is built once per zone (and again when the named roster changes); the per
    /// player numbers are a few set lookups.
    /// </summary>
    public static class MapTerritoryInfo
    {
        public sealed class TerritoryDto
        {
            public int id { get; set; }
            public int[] places { get; set; }
            public int[] nameds { get; set; }
            /// <summary>Monsters by con colour for the player: grey, green, blue, yellow, orange, red, purple.</summary>
            public int[] threat { get; set; }
        }

        private sealed class ZoneLayout
        {
            public long RosterVersion;
            public string[][] PlacesByTerritory;
            public ExplorationProgressService.NamedRosterEntry[][] NamedsByTerritory;
            public GameNPC[][] MonstersByTerritory;
            /// <summary>Game loop time the monster lists were taken (they go stale as mobs die, spawn and despawn).</summary>
            public long MonstersTakenAt;
        }

        /// <summary>How long a zone's monster lists are reused before the NPCs are scanned again.</summary>
        private const long MonsterRefreshMs = 60_000;

        private static readonly Dictionary<ushort, ZoneLayout> Layouts = new();
        private static readonly object LayoutLock = new();

        /// <summary>A hostile monster of the zone, as the threat and the zone level count them.</summary>
        public static bool IsZoneMonster(GameNPC npc, ushort zoneId)
        {
            return npc != null && npc.CurrentZone?.ID == zoneId && npc.Realm == eRealm.None && npc.Level > 0
                && npc is not ExplorationAreaControllerNPC && npc is not GameTrainingDummy
                && !npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS) && !npc.Flags.HasFlag(GameNPC.eFlags.PEACE);
        }

        public static List<TerritoryDto> For(BTPlayer player, Zone zone, MapRegions.ZoneRegions regions)
        {
            ZoneLayout layout = GetLayout(zone, regions);
            IReadOnlySet<string> explored = player.ExploreList ?? (IReadOnlySet<string>)new HashSet<string>();
            byte level = player.Level;
            var result = new List<TerritoryDto>(regions.Regions.Length);
            for (int i = 0; i < regions.Regions.Length; i++)
            {
                string[] places = layout.PlacesByTerritory[i];
                ExplorationProgressService.NamedRosterEntry[] nameds = layout.NamedsByTerritory[i];
                var threat = new int[7];
                foreach (GameNPC mob in layout.MonstersByTerritory[i])
                {
                    // Taken up to a minute ago: skip mobs since killed, despawned or moved out.
                    if (mob.ObjectState != GameObject.eObjectState.Active || !mob.IsAlive || mob.CurrentZone?.ID != zone.ID)
                    {
                        continue;
                    }

                    int con = (int)GameObject.GetConLevel(level, mob.LevelToUse) + 3; // -3 grey .. +3 purple
                    threat[Math.Clamp(con, 0, 6)]++;
                }

                result.Add(new TerritoryDto
                {
                    id = regions.Regions[i].Id,
                    places = new[] { places.Count(explored.Contains), places.Length },
                    nameds = new[] { nameds.Count(n => ExplorationProgressService.HasKilledNamed(player, n)), nameds.Length },
                    threat = threat,
                });
            }

            return result;
        }

        private static ZoneLayout GetLayout(Zone zone, MapRegions.ZoneRegions regions)
        {
            long version = ExplorationProgressService.NamedRosterVersion;
            lock (LayoutLock)
            {
                if (Layouts.TryGetValue(zone.ID, out ZoneLayout cached) && cached.RosterVersion == version)
                {
                    if (GameLoop.GameLoopTime - cached.MonstersTakenAt < MonsterRefreshMs)
                    {
                        return cached;
                    }
                }
            }

            ZoneLayout layout = Build(zone, regions, version);
            lock (LayoutLock)
            {
                Layouts[zone.ID] = layout;
            }

            return layout;
        }

        private static ZoneLayout Build(Zone zone, MapRegions.ZoneRegions regions, long version)
        {
            int count = regions.Regions.Length;
            var index = new Dictionary<int, int>(count);
            for (int i = 0; i < count; i++)
            {
                index[regions.Regions[i].Id] = i;
            }

            int TerritoryOf(int x, int y) =>
                index.TryGetValue(MapRegions.RegionAt(zone.ID, x - zone.XOffset, y - zone.YOffset, zone.Width, zone.Height), out int i) ? i : -1;

            var places = Enumerable.Range(0, count).Select(_ => new List<string>()).ToArray();
            // The zone's exploration total, the same places the Exploration tab counts.
            foreach (ExplorationAreaControllerNPC area in ExplorationAreaControllerNPC.GetAreasForZone(zone.ID))
            {
                if (area == null || string.IsNullOrEmpty(area.InternalID))
                {
                    continue;
                }

                int i = TerritoryOf(area.X, area.Y);
                if (i >= 0) places[i].Add(area.InternalID);
            }

            var nameds = Enumerable.Range(0, count).Select(_ => new List<ExplorationProgressService.NamedRosterEntry>()).ToArray();
            foreach (ExplorationProgressService.NamedRosterEntry named in ExplorationProgressService.GetNamedRosterForZone(zone.ID) ?? Array.Empty<ExplorationProgressService.NamedRosterEntry>())
            {
                int i = TerritoryOf(named.X, named.Y);
                if (i >= 0) nameds[i].Add(named);
            }

            var monsters = Enumerable.Range(0, count).Select(_ => new List<GameNPC>()).ToArray();
            foreach (GameNPC npc in WorldMgr.GetAllNPCs())
            {
                if (!IsZoneMonster(npc, zone.ID))
                {
                    continue;
                }

                int i = TerritoryOf(npc.X, npc.Y);
                if (i >= 0) monsters[i].Add(npc);
            }

            return new ZoneLayout
            {
                RosterVersion = version,
                PlacesByTerritory = places.Select(p => p.ToArray()).ToArray(),
                NamedsByTerritory = nameds.Select(n => n.ToArray()).ToArray(),
                MonstersByTerritory = monsters.Select(m => m.ToArray()).ToArray(),
                MonstersTakenAt = GameLoop.GameLoopTime,
            };
        }
    }
}
