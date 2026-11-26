using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    /// <summary>
    /// A character's discovered monster species, one bit per species in DbCoreCharacter.Bestiary.
    /// A species is discovered by digging through a monster's remains (right-clicking its body, see
    /// MonsterCorpse, or /dig with the body targeted). Until then, every monster of that species
    /// leaves a body for the character when it dies.
    /// </summary>
    public static class Bestiary
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, DbBestiarySpecies> Species = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object CatalogLock = new();

        [ScriptLoadedEvent]
        public static void Load(DOLEvent e, object sender, EventArgs args)
        {
            foreach (var entry in GameServer.Database.SelectAllObjects<DbBestiarySpecies>())
                Species[entry.Name] = entry;
        }

        /// <summary>Whether this NPC is a monster the bestiary records (and that leaves a body).</summary>
        public static bool IsEligible(GameNPC npc) =>
            npc != null && npc.Realm == eRealm.None && npc.Level > 0 && npc.Brain is not IControlledBrain &&
            !string.IsNullOrWhiteSpace(npc.Name) &&
            (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) == 0;

        /// <summary>
        /// Whether this player can discover species: real characters, and autonomous bots (/autobot),
        /// which keep a saved character and dig bodies as players do (see BotParty corpse digging).
        /// </summary>
        public static bool CanDiscover(GamePlayer player) =>
            player is not null && player.DBCharacter != null &&
            (player is not FakePlayer || player is Bots.BotPlayer { IsAutonomous: true, AutoBot: not null });

        /// <summary>Whether the player has discovered this species. Never creates a catalog entry.</summary>
        public static bool HasDiscovered(GamePlayer player, string speciesName)
        {
            if (!CanDiscover(player) || string.IsNullOrWhiteSpace(speciesName))
                return false;

            return Species.TryGetValue(speciesName.Trim(), out var entry) &&
                Contains(player.DBCharacter.Bestiary, entry.Id - 1);
        }

        /// <summary>
        /// Adds this species to the player's bestiary. False when it was already there.
        /// </summary>
        public static bool Discover(GamePlayer player, string speciesName)
        {
            if (!CanDiscover(player) || string.IsNullOrWhiteSpace(speciesName))
                return false;

            var entry = GetOrAddSpecies(speciesName.Trim());
            // The caller tells the player (see BestiaryDiscoveryFeedback).
            if (entry == null || !Discover(player.DBCharacter, entry.Id))
                return false;

            RecordDiscoveryDate(player.DBCharacter, entry.Id);
            return true;
        }

        /// <summary>One row per discovery so the bestiary window can say when (see DbBestiaryDiscovery).</summary>
        private static void RecordDiscoveryDate(DbCoreCharacter character, int speciesId)
        {
            if (string.IsNullOrEmpty(character.ObjectId))
                return;
            try
            {
                GameServer.Database.AddObject(new DbBestiaryDiscovery
                {
                    CharacterId = character.ObjectId,
                    SpeciesId = speciesId,
                    DiscoveredAt = DateTime.UtcNow,
                });
            }
            catch (Exception e)
            {
                log.Warn($"Could not record when {character.Name} discovered bestiary species {speciesId}", e);
            }
        }

        /// <summary>
        /// When this character dug up each species, by species name (UTC). Species discovered before dates
        /// were recorded are missing. Reads the database: call it off the game loop.
        /// </summary>
        public static Dictionary<string, DateTime> GetDiscoveryDates(string characterId)
        {
            var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(characterId))
                return dates;

            var rows = GameServer.Database.SelectObjects<DbBestiaryDiscovery>(DB.Column(nameof(DbBestiaryDiscovery.CharacterId)).IsEqualTo(characterId));
            if (rows == null || rows.Count == 0)
                return dates;

            var names = new Dictionary<int, string>();
            foreach (var pair in Species)
                names[pair.Value.Id] = pair.Value.Name;

            foreach (var row in rows)
                if (names.TryGetValue(row.SpeciesId, out var name) &&
                    (!dates.TryGetValue(name, out var known) || row.DiscoveredAt < known))
                    dates[name] = DateTime.SpecifyKind(row.DiscoveredAt, DateTimeKind.Utc);
            return dates;
        }

        private static DbBestiarySpecies GetOrAddSpecies(string name)
        {
            if (Species.TryGetValue(name, out var entry))
                return entry;

            lock (CatalogLock)
            {
                if (Species.TryGetValue(name, out entry))
                    return entry;

                entry = new DbBestiarySpecies { Name = name };
                if (!GameServer.Database.AddObject(entry))
                {
                    entry = GameServer.Database.SelectObject<DbBestiarySpecies>(DB.Column(nameof(entry.Name)).IsEqualTo(name));
                    if (entry == null)
                        return null;
                }
                Species[name] = entry;
                return entry;
            }
        }

        internal static bool Discover(DbCoreCharacter character, int speciesId)
        {
            int bit = speciesId - 1;
            lock (character)
            {
                byte[] previous = character.Bestiary;
                if (Contains(previous, bit))
                    return false;

                // Publish a new array so an in-flight character save retains a consistent snapshot.
                byte[] updated = new byte[Math.Max(previous?.Length ?? 0, bit / 8 + 1)];
                previous?.CopyTo(updated, 0);
                updated[bit / 8] |= (byte)(1 << (bit % 8));
                character.Bestiary = updated;
                return true;
            }
        }

        private static bool Contains(byte[] bits, int bit) =>
            bits != null && bit >= 0 && bit / 8 < bits.Length && (bits[bit / 8] & (1 << (bit % 8))) != 0;

        public static List<string> GetDiscoveries(DbCoreCharacter character)
        {
            var names = new List<string>();
            var bits = character.Bestiary;
            if (bits == null)
                return names;

            var seen = new HashSet<int>();
            foreach (var pair in Species)
                if (Contains(bits, pair.Value.Id - 1) && seen.Add(pair.Value.Id))
                    names.Add(pair.Value.Name);

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }
}
