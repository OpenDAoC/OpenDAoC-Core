using System;
using System.Collections.Generic;
using System.Linq;


namespace DOL.GS
{
    internal static class ZoneBestiary
    {
        internal readonly record struct Habitat(int x, int y)
        {
            internal static Habitat From(int x, int y, int width) =>
                new(x / width * width + width / 2, y / width * width + width / 2);
        }

        /// <summary>A habitat cell centre and how many of the species spawn in it (drives the map heatmap).</summary>
        internal sealed record Spot(int x, int y, int count);

        /// <summary>Habitat cell size in zone units: 16 x 16 cells per zone, coarse enough not to pinpoint spawns.</summary>
        internal const int HabitatCell = 4096;

        internal sealed class Entry
        {
            public string name { get; init; }
            public List<Spot> habitats { get; set; } = new();
            internal readonly Dictionary<Habitat, int> spawns = new();
            public SortedSet<string> drops { get; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>Level range of this species' spawns in the zone.</summary>
            public int minLevel { get; set; }
            public int maxLevel { get; set; }
            /// <summary>How many of this species spawn in the zone.</summary>
            public int spawnCount { get; set; }

            internal void AddSpawn(int level)
            {
                if (spawnCount == 0 || level < minLevel)
                    minLevel = level;
                if (level > maxLevel)
                    maxLevel = level;
                spawnCount++;
            }

            /// <summary>
            /// False on the copy shown for a species the character has not dug up (a zone Tome only names it):
            /// where it lives is learned by digging one up, so that copy has no habitats.
            /// </summary>
            public bool located { get; init; } = true;

            private Entry unlocated;

            /// <summary>This entry without its habitats, made once (a race only builds an identical copy twice).</summary>
            internal Entry Unlocated
            {
                get
                {
                    if (!located)
                        return this;
                    Entry copy = unlocated;
                    if (copy != null)
                        return copy;
                    copy = new Entry
                    {
                        name = name,
                        habitats = new List<Spot>(),
                        minLevel = minLevel,
                        maxLevel = maxLevel,
                        spawnCount = spawnCount,
                        located = false,
                    };
                    foreach (string drop in drops)
                        copy.drops.Add(drop);
                    unlocated = copy;
                    return copy;
                }
            }
        }

        private sealed record Snapshot(Dictionary<ushort, Entry[]> Zones, Dictionary<string, (ushort zoneId, Entry entry)[]> Species);

        private static volatile Snapshot snapshot = new(new(), new(StringComparer.OrdinalIgnoreCase));

        public static IReadOnlyList<Entry> ForZone(ushort zoneId) =>
            snapshot.Zones.TryGetValue(zoneId, out var entries) ? entries : Array.Empty<Entry>();

        /// <summary>Every zone this species lives in, with its entry there.</summary>
        public static IReadOnlyList<(ushort zoneId, Entry entry)> ForSpecies(string name) =>
            name != null && snapshot.Species.TryGetValue(name.Trim(), out var homes) ? homes : Array.Empty<(ushort, Entry)>();

        /// <summary>
        /// The zone's bestiary as one character sees it: the species it dug up, with where they live, and with
        /// the zone's Tome every other species too, without where they live.
        /// </summary>
        internal static List<Entry> ForPlayer(ushort zoneId, bool tomeUnlocked, Func<string, bool> dug)
        {
            IReadOnlyList<Entry> entries = ForZone(zoneId);
            var visible = new List<Entry>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                if (dug(entry.name))
                    visible.Add(entry);
                else if (tomeUnlocked)
                    visible.Add(entry.Unlocated);
            }
            return visible;
        }

        /// <summary>Replaces the whole bestiary (Build, and tests).</summary>
        internal static void Publish(Dictionary<ushort, Entry[]> byZone)
        {
            var species = new Dictionary<string, List<(ushort, Entry)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in byZone)
                foreach (var entry in pair.Value)
                {
                    if (!species.TryGetValue(entry.name, out var homes))
                        species.Add(entry.name, homes = new List<(ushort, Entry)>());
                    homes.Add((pair.Key, entry));
                }
            var index = new Dictionary<string, (ushort zoneId, Entry entry)[]>(species.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var pair in species)
                index.Add(pair.Key, pair.Value.ToArray());
            snapshot = new Snapshot(byZone, index);
        }

        public static void Build(IEnumerable<ItemDatabaseItem> items)
        {
            var byZone = new Dictionary<ushort, SortedDictionary<string, Entry>>();
            // Named monsters are listed and counted too: they leave bodies and are dug like any species.
            foreach (GameNPC mob in NpcMgr.GetNPCs())
            {
                Zone zone = mob?.CurrentZone;
                if (zone == null || mob.Realm != eRealm.None || string.IsNullOrWhiteSpace(mob.Name)
                    || mob is GameTrainingDummy || (mob.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS)) != 0)
                    continue;
                if (!byZone.TryGetValue(zone.ID, out var entries))
                    byZone.Add(zone.ID, entries = new(StringComparer.OrdinalIgnoreCase));
                if (!entries.TryGetValue(mob.Name, out var entry))
                    entries.Add(mob.Name, entry = new Entry { name = mob.Name });
                Habitat cell = Habitat.From(mob.X - zone.XOffset, mob.Y - zone.YOffset, HabitatCell);
                entry.spawns[cell] = entry.spawns.GetValueOrDefault(cell) + 1;
                entry.AddSpawn(mob.Level);
            }
            foreach (var entries in byZone.Values)
                foreach (var entry in entries.Values)
                {
                    entry.habitats = entry.spawns.Select(pair => new Spot(pair.Key.x, pair.Key.y, pair.Value))
                        .OrderBy(spot => spot.y).ThenBy(spot => spot.x).ToList();
                    entry.spawns.Clear();
                }
            foreach (var item in items)
                foreach (var source in item.MobsThatDrop)
                    if (byZone.TryGetValue(source.ZoneID, out var entries) && entries.TryGetValue(source.Name, out var entry))
                        entry.drops.Add(item.Name);
            Publish(byZone.ToDictionary(pair => pair.Key, pair => pair.Value.Values.ToArray()));
        }
    }
}
