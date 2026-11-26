using System;
using System.Collections.Generic;

namespace DOL.GS.Services
{
    /// <summary>
    /// What the BTUI Bestiary window shows for one character: every species its account dug up (in every zone they
    /// live in), every species of a zone whose Tome it holds, and per zone how many species there are and
    /// how many it found. Species of a zone that are neither dug up nor revealed by a tome are only counted,
    /// never named.
    /// </summary>
    internal static class BestiaryBook
    {
        public sealed record ZoneInfo(ushort Id, string Name, int Realm, int Width, int Height, bool IsDungeon);

        public sealed class Input
        {
            /// <summary>Species names the character dug up.</summary>
            public IReadOnlyCollection<string> Discovered { get; init; } = Array.Empty<string>();
            public IReadOnlyDictionary<string, DateTime> DiscoveredAt { get; init; } = new Dictionary<string, DateTime>();
            /// <summary>Zones whose Tome the account redeemed.</summary>
            public IReadOnlySet<ushort> TomeZones { get; init; } = new HashSet<ushort>();
            /// <summary>The zone the character stands in, listed even before anything is found there.</summary>
            public ushort? CurrentZoneId { get; init; }
            internal Func<ushort, IReadOnlyList<ZoneBestiary.Entry>> ForZone { get; init; } = ZoneBestiary.ForZone;
            internal Func<string, IReadOnlyList<(ushort zoneId, ZoneBestiary.Entry entry)>> ForSpecies { get; init; } = ZoneBestiary.ForSpecies;
            public Func<ushort, ZoneInfo> Zone { get; init; } = DescribeZone;
        }

        public sealed class Book
        {
            public ushort? currentZoneId { get; init; }
            public int discovered { get; init; }
            public List<ZoneDto> zones { get; init; } = new();
            public List<SpeciesDto> species { get; init; } = new();
        }

        public sealed class ZoneDto
        {
            public ushort id { get; init; }
            public string name { get; init; }
            public int realm { get; init; }
            public int width { get; init; }
            public int height { get; init; }
            public bool dungeon { get; init; }
            /// <summary>The account holds this zone's Tome: every species here is named.</summary>
            public bool tome { get; init; }
            public int total { get; set; }
            /// <summary>Species of this zone the character dug up.</summary>
            public int discovered { get; set; }
            /// <summary>Species of this zone that are named (dug up, or revealed by the tome).</summary>
            public int known { get; set; }
        }

        public sealed class SpeciesDto
        {
            public string name { get; init; }
            /// <summary>Dug up by this character (otherwise only revealed by a tome).</summary>
            public bool discovered { get; init; }
            /// <summary>ISO 8601 UTC, when it was dug up; null for older discoveries.</summary>
            public string discoveredAt { get; init; }
            public int minLevel { get; set; }
            public int maxLevel { get; set; }
            public List<HomeDto> homes { get; } = new();
            public SortedSet<string> drops { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        public sealed class HomeDto
        {
            public ushort zoneId { get; init; }
            public int minLevel { get; init; }
            public int maxLevel { get; init; }
            public int spawns { get; init; }
        }

        /// <summary>Where a species spawns in one zone (GET /bestiary/habitats).</summary>
        public sealed record HabitatsDto(ushort zoneId, IReadOnlyList<ZoneBestiary.Spot> habitats);

        /// <summary>
        /// Where a species lives, zone by zone: only for a species the character dug up (a tome names a species
        /// but never shows where it lives). Null when it was not dug up. Kept apart from the book, which every
        /// open and every dig reloads, because the cells are most of the bytes and only the picked species needs them.
        /// </summary>
        public static List<HabitatsDto> Habitats(string name, bool dug,
            Func<string, IReadOnlyList<(ushort zoneId, ZoneBestiary.Entry entry)>> forSpecies = null)
        {
            if (!dug || string.IsNullOrWhiteSpace(name))
                return null;
            IReadOnlyList<(ushort zoneId, ZoneBestiary.Entry entry)> homes = (forSpecies ?? ZoneBestiary.ForSpecies)(name.Trim());
            var result = new List<HabitatsDto>(homes.Count);
            for (int i = 0; i < homes.Count; i++)
                result.Add(new HabitatsDto(homes[i].zoneId, homes[i].entry.habitats));
            return result;
        }

        public static ZoneInfo DescribeZone(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            return zone == null ? null : new ZoneInfo(zone.ID, zone.Description, (int) zone.Realm, zone.Width, zone.Height, zone.IsDungeon);
        }

        public static Book Build(Input input)
        {
            var dug = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in input.Discovered)
                if (!string.IsNullOrWhiteSpace(name))
                    dug.Add(name.Trim());

            var zones = new Dictionary<ushort, ZoneDto>();
            var species = new Dictionary<string, SpeciesDto>(StringComparer.OrdinalIgnoreCase);

            ZoneDto AddZone(ushort zoneId)
            {
                if (zones.TryGetValue(zoneId, out var dto))
                    return dto;
                ZoneInfo info = input.Zone(zoneId);
                if (info == null)
                    return null;
                dto = new ZoneDto
                {
                    id = zoneId,
                    name = info.Name,
                    realm = info.Realm,
                    width = info.Width,
                    height = info.Height,
                    dungeon = info.IsDungeon,
                    tome = input.TomeZones.Contains(zoneId),
                };
                zones.Add(zoneId, dto);
                return dto;
            }

            SpeciesDto AddSpecies(string name, bool discovered)
            {
                if (species.TryGetValue(name, out var dto))
                    return dto;
                dto = new SpeciesDto
                {
                    name = name,
                    discovered = discovered,
                    discoveredAt = discovered && input.DiscoveredAt.TryGetValue(name, out var at)
                        ? DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("o")
                        : null,
                };
                species.Add(name, dto);
                return dto;
            }

            void AddHome(SpeciesDto dto, ushort zoneId, ZoneBestiary.Entry entry)
            {
                if (entry.spawnCount > 0)
                {
                    if (dto.maxLevel == 0 || entry.minLevel < dto.minLevel)
                        dto.minLevel = entry.minLevel;
                    dto.maxLevel = Math.Max(dto.maxLevel, entry.maxLevel);
                }
                dto.homes.Add(new HomeDto
                {
                    zoneId = zoneId,
                    minLevel = entry.minLevel,
                    maxLevel = entry.maxLevel,
                    spawns = entry.spawnCount,
                });
                foreach (string drop in entry.drops)
                    dto.drops.Add(drop);
            }

            // Dug-up species: named everywhere they live.
            foreach (string name in dug)
            {
                var dto = AddSpecies(name, discovered: true);
                foreach (var (zoneId, entry) in input.ForSpecies(name))
                    if (AddZone(zoneId) != null)
                        AddHome(dto, zoneId, entry);
            }

            foreach (ushort zoneId in input.TomeZones)
                AddZone(zoneId);
            if (input.CurrentZoneId is ushort current && input.ForZone(current).Count > 0)
                AddZone(current);

            // Every listed zone: counts, and the species a tome reveals there.
            foreach (var zone in zones.Values)
            {
                foreach (var entry in input.ForZone(zone.id))
                {
                    zone.total++;
                    bool isDug = dug.Contains(entry.name);
                    if (isDug)
                        zone.discovered++;
                    if (isDug || zone.tome)
                        zone.known++;
                    if (!isDug && zone.tome)
                        AddHome(AddSpecies(entry.name, discovered: false), zone.id, entry);
                }
            }

            var book = new Book
            {
                currentZoneId = input.CurrentZoneId,
                discovered = dug.Count,
            };
            book.zones.AddRange(zones.Values);
            book.zones.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            book.species.AddRange(species.Values);
            book.species.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            foreach (var dto in book.species)
                dto.homes.Sort((a, b) => string.Compare(zones[a.zoneId].name, zones[b.zoneId].name, StringComparison.OrdinalIgnoreCase));
            return book;
        }
    }
}
