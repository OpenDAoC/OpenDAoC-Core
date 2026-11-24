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

        internal sealed class Entry
        {
            public string name { get; init; }
            public HashSet<Habitat> habitats { get; } = new();
            public SortedSet<string> drops { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private static volatile Dictionary<ushort, Entry[]> zones = new();

        public static IReadOnlyList<Entry> ForZone(ushort zoneId) =>
            zones.TryGetValue(zoneId, out var entries) ? entries : Array.Empty<Entry>();

        /// <summary>Every zone this species lives in, with its entry there.</summary>
        public static IEnumerable<(ushort zoneId, Entry entry)> ForSpecies(string name)
        {
            foreach (var pair in zones)
                foreach (var entry in pair.Value)
                    if (string.Equals(entry.name, name, StringComparison.OrdinalIgnoreCase))
                        yield return (pair.Key, entry);
        }

        public static void Build(IEnumerable<ItemDatabaseItem> items)
        {
            var byZone = new Dictionary<ushort, SortedDictionary<string, Entry>>();
            foreach (GameNPC mob in NpcMgr.GetNPCs())
            {
                Zone zone = mob?.CurrentZone;
                if (zone == null || mob.IsNamed || mob.Realm != eRealm.None || string.IsNullOrWhiteSpace(mob.Name)
                    || mob is GameTrainingDummy || (mob.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.INVISIBLETOPLAYERS)) != 0)
                    continue;
                if (!byZone.TryGetValue(zone.ID, out var entries))
                    byZone.Add(zone.ID, entries = new(StringComparer.OrdinalIgnoreCase));
                if (!entries.TryGetValue(mob.Name, out var entry))
                    entries.Add(mob.Name, entry = new Entry { name = mob.Name });
                entry.habitats.Add(Habitat.From(mob.X - zone.XOffset, mob.Y - zone.YOffset, 8192));
            }
            foreach (var item in items)
                foreach (var source in item.MobsThatDrop)
                    if (byZone.TryGetValue(source.ZoneID, out var entries) && entries.TryGetValue(source.Name, out var entry))
                        entry.drops.Add(item.Name);
            zones = byZone.ToDictionary(pair => pair.Key, pair => pair.Value.Values.ToArray());
        }
    }
}
