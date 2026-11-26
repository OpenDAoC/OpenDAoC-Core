using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS.Services
{
    /// <summary>
    /// An account's discovered monster species, shared by all its characters: one bit per species in
    /// DbAccountBestiary (bit DbBestiarySpecies.Id - 1). A species is discovered by digging through a
    /// monster's remains (right-clicking its body, see MonsterCorpse, or /dig with the body targeted).
    /// Until then, every monster of that species leaves a body for the account's characters when it dies.
    /// Discoveries used to be per character (DbCoreCharacter.Bestiary): an account's first load merges
    /// all its characters' old bits.
    /// </summary>
    public static class Bestiary
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, DbBestiarySpecies> Species = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, DbAccountBestiary> Books = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object CatalogLock = new();
        private static readonly object BookLoadLock = new();

        [ScriptLoadedEvent]
        public static void Load(DOLEvent e, object sender, EventArgs args)
        {
            foreach (var entry in GameServer.Database.SelectAllObjects<DbBestiarySpecies>())
                Species[entry.Name] = entry;

            GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, OnGameEntered);
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnQuit);
        }

        [ScriptUnloadedEvent]
        public static void Unload(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(GamePlayerEvent.GameEntered, OnGameEntered);
            GameEventMgr.RemoveHandler(GamePlayerEvent.Quit, OnQuit);
        }

        // Load at login so the first body check does not pay for it; forget at logout (every write is saved).
        private static void OnGameEntered(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player && CanDiscover(player))
                GetBook(player);
        }

        private static void OnQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player && !string.IsNullOrEmpty(player.DBCharacter?.AccountName))
                Books.TryRemove(player.DBCharacter.AccountName, out _);
        }

        /// <summary>Whether this NPC is a monster the bestiary records (and that leaves a body).</summary>
        public static bool IsEligible(GameNPC npc) =>
            npc != null && npc.Realm == eRealm.None && npc.Level > 0 && npc.Brain is not IControlledBrain &&
            !string.IsNullOrWhiteSpace(npc.Name) &&
            (npc.Flags & (GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET)) == 0;

        /// <summary>
        /// Whether this player can discover species: real characters, and autonomous bots (/autobot),
        /// which keep a saved character and dig bodies as players do (see BotParty corpse digging).
        /// Each bot has an account of its own.
        /// </summary>
        public static bool CanDiscover(GamePlayer player) =>
            player is not null && player.DBCharacter != null && !string.IsNullOrEmpty(player.DBCharacter.AccountName) &&
            (player is not FakePlayer || player is Bots.BotPlayer { IsAutonomous: true, AutoBot: not null });

        /// <summary>Whether the player's account has discovered this species. Never creates a catalog entry.</summary>
        public static bool HasDiscovered(GamePlayer player, string speciesName)
        {
            if (!CanDiscover(player) || string.IsNullOrWhiteSpace(speciesName))
                return false;

            return Species.TryGetValue(speciesName.Trim(), out var entry) &&
                Contains(GetBook(player)?.Bits, entry.Id - 1);
        }

        /// <summary>
        /// Adds this species to the player's account bestiary. False when it was already there.
        /// </summary>
        public static bool Discover(GamePlayer player, string speciesName)
        {
            if (!CanDiscover(player) || string.IsNullOrWhiteSpace(speciesName))
                return false;

            var entry = GetOrAddSpecies(speciesName.Trim());
            var book = entry == null ? null : GetBook(player);
            // The caller tells the player (see BestiaryDiscoveryFeedback).
            if (book == null || !Discover(book, entry.Id))
                return false;

            try
            {
                GameServer.Database.SaveObject(book);
            }
            catch (Exception e)
            {
                log.Warn($"Could not save the bestiary of account {book.AccountName}", e);
            }
            RecordDiscoveryDate(player.DBCharacter, entry.Id);
            return true;
        }

        /// <summary>The account's bestiary row, loaded (or made from its characters' old bits) on first use.</summary>
        private static DbAccountBestiary GetBook(GamePlayer player)
        {
            string account = player.DBCharacter?.AccountName;
            if (string.IsNullOrEmpty(account))
                return null;
            if (Books.TryGetValue(account, out var book))
                return book;

            lock (BookLoadLock)
            {
                if (Books.TryGetValue(account, out book))
                    return book;
                try
                {
                    book = LoadBook(account, player.DBCharacter);
                }
                catch (Exception e)
                {
                    log.Warn($"Could not load the bestiary of account {account}", e);
                    return null;
                }
                if (book != null)
                    Books[account] = book;
                return book;
            }
        }

        private static DbAccountBestiary LoadBook(string account, DbCoreCharacter current)
        {
            var book = GameServer.Database.SelectObject<DbAccountBestiary>(DB.Column(nameof(DbAccountBestiary.AccountName)).IsEqualTo(account));
            if (book != null)
                return book;

            // First load since the bestiary became account wide: keep every character's discoveries.
            // The playing character's in-memory copy may be newer than its saved row.
            var characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.AccountName)).IsEqualTo(account));
            var old = new List<byte[]> { current?.Bestiary };
            if (characters != null)
                foreach (var character in characters)
                    old.Add(character.Bestiary);

            book = new DbAccountBestiary { AccountName = account, Bits = Merge(old) };
            if (!GameServer.Database.AddObject(book))
                book = GameServer.Database.SelectObject<DbAccountBestiary>(DB.Column(nameof(DbAccountBestiary.AccountName)).IsEqualTo(account));
            return book;
        }

        /// <summary>The union of several bestiary bit sets (null when none has a bit).</summary>
        internal static byte[] Merge(IEnumerable<byte[]> sets)
        {
            byte[] merged = null;
            foreach (var bits in sets)
            {
                if (bits == null || bits.Length == 0)
                    continue;
                if (merged == null || merged.Length < bits.Length)
                {
                    var grown = new byte[bits.Length];
                    merged?.CopyTo(grown, 0);
                    merged = grown;
                }
                for (int i = 0; i < bits.Length; i++)
                    merged[i] |= bits[i];
            }
            return merged;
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
        /// When any of this account's characters first dug up each species, by species name (UTC). Species
        /// discovered before dates were recorded, or only by a deleted character, are missing. Reads the
        /// database: call it off the game loop.
        /// </summary>
        public static Dictionary<string, DateTime> GetDiscoveryDates(string accountName)
        {
            var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(accountName))
                return dates;

            var characters = GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.AccountName)).IsEqualTo(accountName));
            if (characters == null || characters.Count == 0)
                return dates;

            var rows = GameServer.Database.SelectObjects<DbBestiaryDiscovery>(
                DB.Column(nameof(DbBestiaryDiscovery.CharacterId)).IsIn(characters.Select(c => c.ObjectId).ToList()));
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

        internal static bool Discover(DbAccountBestiary book, int speciesId)
        {
            int bit = speciesId - 1;
            lock (book)
            {
                byte[] previous = book.Bits;
                if (Contains(previous, bit))
                    return false;

                // Publish a new array so an in-flight save retains a consistent snapshot.
                byte[] updated = new byte[Math.Max(previous?.Length ?? 0, bit / 8 + 1)];
                previous?.CopyTo(updated, 0);
                updated[bit / 8] |= (byte)(1 << (bit % 8));
                book.Bits = updated;
                return true;
            }
        }

        private static bool Contains(byte[] bits, int bit) =>
            bits != null && bit >= 0 && bit / 8 < bits.Length && (bits[bit / 8] & (1 << (bit % 8))) != 0;

        /// <summary>The species the player's account has discovered, sorted by name.</summary>
        public static List<string> GetDiscoveries(GamePlayer player)
        {
            var names = new List<string>();
            var bits = CanDiscover(player) ? GetBook(player)?.Bits : null;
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
