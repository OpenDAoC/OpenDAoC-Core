using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using DOL.Database;
using DOL.Events;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Spawns, saves, restores and removes autonomous bot parties. Rows live in <see cref="DBAutoBot"/>
    /// and <see cref="DBAutoBotParty"/>; active parties come back into the world after a restart.
    /// </summary>
    public static class AutoBotManager
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>Most autonomous bots in the world at once: server property autobot_max.</summary>
        public static int MaxBots => ServerProperties.Properties.AUTOBOT_MAX;
        /// <summary>A party is one group: as big as the server lets groups be.</summary>
        public static int MaxPartySize => Math.Max(3, ServerProperties.Properties.GROUP_MAX_MEMBER);
        /// <summary>Every party is saved at least this often (and on level ups, activity changes, despawns).</summary>
        private const int SaveIntervalMilliseconds = 15 * 60_000;
        private static readonly ConcurrentQueue<string> _saveQueue = new();
        // Restoring loads full characters on the game loop; four parties a second keeps startup smooth.
        private const int RestoreIntervalMilliseconds = 250;

        private static readonly ConcurrentDictionary<string, BotParty> _parties = new(StringComparer.OrdinalIgnoreCase);
        // All roster writes go through RegisterParty/UnregisterParty to invalidate this snapshot.
        private static readonly object _partiesSnapshotLock = new();
        private static ICollection<BotParty> _partiesSnapshot;
        private static List<BotParty> _orderedPartiesSnapshot;
        private static readonly ConcurrentQueue<string> _restoreQueue = new();
        private static long _nextSave;
        private static long _nextRestore;

        public static IReadOnlyList<BotParty> Parties
        {
            get
            {
                List<BotParty> snapshot = Volatile.Read(ref _orderedPartiesSnapshot);
                if (snapshot != null)
                    return snapshot;

                lock (_partiesSnapshotLock)
                {
                    snapshot = _orderedPartiesSnapshot;
                    if (snapshot == null)
                    {
                        snapshot = new List<BotParty>(_parties.Values);
                        snapshot.Sort(static (left, right) => left.Row.CreatedAt.CompareTo(right.Row.CreatedAt));
                        Volatile.Write(ref _orderedPartiesSnapshot, snapshot);
                    }
                    return snapshot;
                }
            }
        }

        public static IEnumerable<BotPlayer> AllBots => LiveParties.SelectMany(party => party.Members);

        /// <summary>Every party, unordered: for the per-tick loop.</summary>
        internal static ICollection<BotParty> LiveParties
        {
            get
            {
                ICollection<BotParty> snapshot = Volatile.Read(ref _partiesSnapshot);
                if (snapshot != null)
                    return snapshot;

                lock (_partiesSnapshotLock)
                {
                    snapshot = _partiesSnapshot;
                    if (snapshot == null)
                    {
                        snapshot = _parties.Values;
                        Volatile.Write(ref _partiesSnapshot, snapshot);
                    }
                    return snapshot;
                }
            }
        }

        private static void RegisterParty(BotParty party)
        {
            lock (_partiesSnapshotLock)
            {
                _parties[party.Id] = party;
                Volatile.Write(ref _partiesSnapshot, null);
                Volatile.Write(ref _orderedPartiesSnapshot, null);
            }
        }

        private static void UnregisterParty(string partyId)
        {
            lock (_partiesSnapshotLock)
            {
                if (_parties.TryRemove(partyId, out _))
                {
                    Volatile.Write(ref _partiesSnapshot, null);
                    Volatile.Write(ref _orderedPartiesSnapshot, null);
                }
            }
        }

        /// <summary>The last reason a bot could not be built, for the GM who asked.</summary>
        public static string LastError { get; private set; } = string.Empty;

        public static int BotCount => LiveParties.Sum(party => party.Members.Count);

        /// <summary>A party by a member's name or the start of its id.</summary>
        public static BotParty Find(string nameOrId)
        {
            if (string.IsNullOrWhiteSpace(nameOrId))
                return null;
            return LiveParties.FirstOrDefault(party => party.Members.Any(member => member.Name.Equals(nameOrId, StringComparison.OrdinalIgnoreCase)))
                ?? LiveParties.FirstOrDefault(party => party.Id.StartsWith(nameOrId, StringComparison.OrdinalIgnoreCase));
        }

        public static BotPlayer FindBot(string name)
        {
            return AllBots.FirstOrDefault(bot => bot.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        #region Spawning

        /// <summary>
        /// Creates and spawns a new party of <paramref name="size"/> bots of <paramref name="realm"/> at
        /// <paramref name="where"/>'s position, which becomes their home town.
        /// </summary>
        /// <param name="kind">Wanderer for a lone bot that roams and joins groups; otherwise it follows the size.</param>
        public static bool TrySpawn(GamePlayer where, int size, eRealm realm, byte level, eCharacterClass? characterClass, out BotParty party, out string message,
            BotPartyKind? kind = null)
            => TrySpawnCore(where, size, realm, level, characterClass, out party, out message, kind, null, null);

        private static bool TrySpawnCore(GamePlayer where, int size, eRealm realm, byte level, eCharacterClass? characterClass, out BotParty party, out string message,
            BotPartyKind? kind, eCraftingSkill? profession, WorldPoint? location)
        {
            party = null;

            if (size < 1 || size > MaxPartySize)
            {
                message = $"A party has 1-{MaxPartySize} bots.";
                return false;
            }

            if (kind == BotPartyKind.Wanderer && size != 1)
            {
                message = "A wanderer sets out alone.";
                return false;
            }

            if (kind == BotPartyKind.Crafter && (size != 1 || !profession.HasValue || !BotEconomyPolicy.IsProfession(profession.Value)))
            {
                message = "A dedicated crafter is a solo bot with a valid profession.";
                return false;
            }

            if (realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia))
            {
                message = "Realm must be albion, midgard or hibernia.";
                return false;
            }

            if (level < 1 || level > 50)
            {
                message = "Level must be 1-50.";
                return false;
            }

            if (BotCount + size > MaxBots)
            {
                message = $"There are already {BotCount} autonomous bots; the limit is {MaxBots}.";
                return false;
            }

            eCharacterClass[] playable = BotRoles.Playable(realm);
            if (characterClass.HasValue && !playable.Contains(characterClass.Value))
            {
                message = $"{characterClass} is not a {realm} class. Try: {string.Join(", ", playable)}.";
                return false;
            }

            // Classes whose damage comes from pets bots can't run yet (shade, throwaway pets, turrets) are
            // only made when asked for by name.
            eCharacterClass[] picks = playable.Where(c => !BotComposition.NeedsUnsupportedPets(c)).ToArray();
            List<eCharacterClass> classes = characterClass.HasValue
                ? Enumerable.Repeat(characterClass.Value, 1)
                    .Concat(BotComposition.Compose(size - 1, picks, BotRoles.DefaultRole, n => Util.Random(0, n - 1))).ToList()
                : BotComposition.Compose(size, picks, BotRoles.DefaultRole, n => Util.Random(0, n - 1));
            classes = classes.Take(size).ToList();

            WorldPoint spawn = location ?? new WorldPoint(where.CurrentRegionID, new(where.X, where.Y, where.Z));
            ushort heading = where?.Heading ?? 0;
            DBAutoBotParty partyRow = new()
            {
                Kind = (kind ?? BotComposition.KindFor(size)).ToString(),
                CrafterProfession = profession.HasValue ? (int)profession.Value : 0,
                Realm = (int) realm,
                Active = true,
                TownRegion = spawn.Region,
                TownX = (int)spawn.Position.X,
                TownY = (int)spawn.Position.Y,
                TownZ = (int)spawn.Position.Z,
                TownHeading = heading,
                LevelAtLastTown = level,
                StartLevel = level,
                CreatedAt = DateTime.UtcNow
            };

            List<DBAutoBot> rows = new();
            HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
            for (int slot = 0; slot < classes.Count; slot++)
            {
                string name = GenerateName(realm, taken);
                taken.Add(name);
                rows.Add(new DBAutoBot
                {
                    PartyId = partyRow.PartyId,
                    PartySlot = slot,
                    Name = name,
                    ClassId = (int) classes[slot],
                    Realm = (int) realm,
                    Role = BotRoles.DefaultRole(classes[slot]).ToString(),
                    Level = level,
                    GearLevel = level,
                    Region = spawn.Region,
                    X = (int)spawn.Position.X + slot * 40,
                    Y = (int)spawn.Position.Y,
                    Z = (int)spawn.Position.Z,
                    Heading = heading,
                    Money = kind == BotPartyKind.Crafter ? Money.GetMoney(0, 100, 0, 0, 0) : 0,
                    CreatedAt = DateTime.UtcNow
                });
            }

            GameServer.Database.AddObject(partyRow);
            foreach (DBAutoBot row in rows)
                GameServer.Database.AddObject(row);

            party = Spawn(partyRow, rows, newBots: true);
            if (party == null)
            {
                message = $"The bots could not be created ({LastError}); see the server log.";
                return false;
            }

            message = $"Spawned {party.Kind.ToString().ToLowerInvariant()} {party.Id[..6]}: "
                + string.Join(", ", party.Members.Select(bot => $"{bot.Name} ({bot.CharacterClass.Name} {bot.Level})"));
            return true;
        }

        public static bool TrySpawnCrafter(GamePlayer where, eRealm realm, eCraftingSkill profession, out BotParty party, out string message)
        {
            party = null;
            if (realm is not (eRealm.Albion or eRealm.Midgard or eRealm.Hibernia) || !BotEconomyPolicy.IsProfession(profession))
            { message = "Choose a player realm and a crafting profession."; return false; }
            int mask = BotWorkshopSites.StationMask(profession);
            WorldPoint? site = where == null ? null : BotWorkshopSites.Find(where.CurrentRegion,
                new(where.X, where.Y, where.Z), mask, realm, GameLoop.GameLoopTime);
            ushort mainland = realm switch { eRealm.Albion => (ushort)ERegion.AlbionMainland,
                eRealm.Midgard => (ushort)ERegion.MidgardMainland, _ => (ushort)ERegion.HiberniaMainland };
            site ??= BotWorkshopSites.Find(WorldMgr.GetRegion(mainland), Vector3.Zero, mask, realm, GameLoop.GameLoopTime);
            if (!site.HasValue) { message = "No loaded workshop with the required station and a friendly merchant was found."; return false; }
            eCharacterClass characterClass = realm switch { eRealm.Albion => eCharacterClass.Armsman,
                eRealm.Midgard => eCharacterClass.Warrior, _ => eCharacterClass.Hero };
            if (!TrySpawnCore(where, 1, realm, 5, characterClass, out party, out message, BotPartyKind.Crafter, profession, site)) return false;
            message = $"Spawned dedicated crafter {party.Leader.Name}: {profession}, 100 platinum, region {site.Value.Region} ({site.Value.Position.X:0},{site.Value.Position.Y:0}).";
            return true;
        }

        /// <summary>
        /// <paramref name="count"/> wanderers at <paramref name="where"/>'s position, each a bot of its own
        /// that roams the realm's home region, hunts as a soloer does and joins a group it comes across.
        /// </summary>
        public static bool TrySpawnWanderers(GamePlayer where, int count, eRealm realm, byte level, eCharacterClass? characterClass, out List<BotParty> wanderers, out string message)
        {
            wanderers = new List<BotParty>();
            if (count < 1)
            {
                message = "Spawn at least one wanderer.";
                return false;
            }

            if (BotCount + count > MaxBots)
            {
                message = $"There are already {BotCount} autonomous bots; the limit is {MaxBots}.";
                return false;
            }

            for (int n = 0; n < count; n++)
            {
                if (!TrySpawn(where, 1, realm, level, characterClass, out BotParty wanderer, out message, BotPartyKind.Wanderer))
                {
                    if (wanderers.Count == 0)
                        return false;
                    break;
                }
                wanderers.Add(wanderer);
            }

            message = $"Spawned {wanderers.Count} wanderer{(wanderers.Count == 1 ? string.Empty : "s")}: "
                + string.Join(", ", wanderers.Select(wanderer => $"{wanderer.Members[0].Name} ({wanderer.Members[0].CharacterClass.Name} {wanderer.Members[0].Level})"));
            return true;
        }

        private static BotParty Spawn(DBAutoBotParty partyRow, List<DBAutoBot> rows, bool newBots)
        {
            BotParty party = new(partyRow);
            Region townRegion = WorldMgr.GetRegion((ushort) partyRow.TownRegion);
            if (townRegion == null)
            {
                log.Warn($"Autonomous party {partyRow.PartyId} has a town in unknown region {partyRow.TownRegion}; not spawning it.");
                return null;
            }

            Zone townZone = townRegion.GetZone(partyRow.TownX, partyRow.TownY);
            Vector3 townPosition = new(partyRow.TownX, partyRow.TownY, partyRow.TownZ);
            if (townZone != null && ClientZoneBoundaries.TryClassifyPlayablePosition(townZone, townPosition, out bool townInside) && !townInside
                && (ClientZoneBoundaries.TryRepairInitialPosition(townZone, PathfindingProvider.Instance, townPosition, out Vector3 validTown)
                    || TryFindInitialTownSpawn(townRegion, townZone, (eRealm) partyRow.Realm, townPosition, out validTown)))
            {
                partyRow.TownX = (int) validTown.X;
                partyRow.TownY = (int) validTown.Y;
                partyRow.TownZ = (int) validTown.Z;
                BotWrites.Enqueue(() => Persist(partyRow));
                log.Warn($"Corrected initial autobot town outside client zone walls: {partyRow.PartyId}, {townPosition} -> {validTown}");
            }

            List<DBAutoBot> failedRows = new();
            foreach (DBAutoBot row in rows.OrderBy(row => row.PartySlot))
            {
                try
                {
                    party.Add(Build(party, partyRow, row, newBots));
                }
                catch (Exception e)
                {
                    LastError = $"{row.Name}: {e.GetType().Name}: {e.Message}";
                    log.Error($"Failed to build autonomous bot {row.Name}", e);
                    failedRows.Add(row);
                }
            }

            if (newBots)
            {
                foreach (DBAutoBot row in failedRows)
                {
                    BotWrites.Enqueue(() =>
                    {
                        DeleteRecords(row.AutoBotId);
                        GameServer.Database.DeleteObject(row);
                    });
                }
            }

            if (party.Members.Count == 0)
            {
                // A new party that could not build any member must not leave its rows behind
                // to be restored later. Restore failures keep their saved rows for a retry.
                if (newBots)
                    BotWrites.Enqueue(() => GameServer.Database.DeleteObject(partyRow));

                return null;
            }

            if (party.IsDedicatedCrafter) party.ConfigureDedicatedCrafter();

            RegisterParty(party);
            foreach (BotPlayer bot in party.Members)
                ClientService.Instance.FakeClientsToAddToWorld.Add(bot.Client);
            return party;
        }

        /// <summary>A cold restore fallback for a corrupt exterior town save, using actual friendly town NPCs.</summary>
        private static bool TryFindInitialTownSpawn(Region region, Zone zone, eRealm realm, Vector3 source, out Vector3 spawn)
        {
            spawn = default;
            IPathfindingMgr pathing = PathfindingProvider.Instance;
            if (!pathing.IsAvailable || !pathing.HasNavmesh(zone))
                return false;
            float best = float.MaxValue;
            bool found = false;
            foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(region.ID))
            {
                if (npc is not (GameTrainer or GameTeleporter) || !npc.IsAlive || npc.ObjectState != GameObject.eObjectState.Active
                    || (npc.Realm != realm && npc.Realm != eRealm.None) || npc.CurrentZone != zone)
                    continue;
                Vector3 position = new(npc.X, npc.Y, npc.Z);
                float distance = Vector3.DistanceSquared(source, position);
                if (distance >= best)
                    continue;
                Vector3? floor = pathing.GetClosestPoint(zone, position, 64, 64, 128, pathing.DefaultFilters);
                if (!floor.HasValue || !ClientZoneBoundaries.TryClassifyPlayablePosition(zone, floor.Value, out bool inside) || !inside)
                    continue;
                best = distance;
                spawn = floor.Value;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// The bot's player object from its own character and account rows, as a player logging in is
        /// built: level, experience, money, stats, specs, inventory and position all come from there.
        /// A bot without rows yet (new, or saved before bots had them) gets them now, seeded from its
        /// autobot row so nothing it had is lost.
        /// </summary>
        private static BotPlayer Build(BotParty party, DBAutoBotParty partyRow, DBAutoBot row, bool newBot)
        {
            DBBotProfile profile = new()
            {
                BotProfileId = row.AutoBotId,
                Name = row.Name,
                ClassId = row.ClassId,
                Role = row.Role,
                Active = true,
                CreatedAt = row.CreatedAt
            };

            // Looked up by column: an account found by key could miss its row, and treating a saved bot as
            // new then inserted its character a second time.
            DbCoreCharacter character = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(row.AutoBotId));
            DbAccount account = character == null ? null : DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(character.AccountName));
            bool newBody = character == null;
            bool restoredPosition = false;

            if (character != null && account == null)
            {
                // The character survived its account: give it a new one rather than start over.
                account = BotManager.NewRecords(profile, new BotManager.BotSpawn((eRealm) character.Realm, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0)).Account;
                account.Name = character.AccountName;
                GameServer.Database.AddObject(account);
            }

            if (newBody)
            {
                Region savedRegion = WorldMgr.GetRegion((ushort) row.Region);
                bool atTown = savedRegion == null || savedRegion.IsInstance || savedRegion.GetZone(row.X, row.Y) == null;
                BotManager.BotSpawn spawn = new(
                    (eRealm) row.Realm,
                    (ushort) (atTown ? partyRow.TownRegion : row.Region),
                    atTown ? partyRow.TownX : row.X,
                    atTown ? partyRow.TownY : row.Y,
                    atTown ? partyRow.TownZ : row.Z,
                    (ushort) (atTown ? partyRow.TownHeading : row.Heading),
                    (byte) Math.Clamp(row.Level, 1, 50),
                    row.Experience,
                    (ushort) partyRow.TownRegion, partyRow.TownX, partyRow.TownY, partyRow.TownZ, (ushort) partyRow.TownHeading,
                    Money: row.Money,
                    PlayedSeconds: row.PlayedSeconds);

                (account, character) = BotManager.NewRecords(profile, spawn);
                DbAccount existingAccount = DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(account.Name));
                if (existingAccount != null)
                    account = existingAccount;
                else
                    GameServer.Database.AddObject(account);
                character.AccountName = account.Name;
                if (!GameServer.Database.AddObject(character))
                    throw new InvalidOperationException($"could not create the character for {row.Name}");
            }
            else
            {
                // Instances don't outlive a restart, and an off-map save cannot enter
                // the world. Check before player construction can fall back to an
                // equally invalid saved bind point.
                Region savedRegion = WorldMgr.GetRegion((ushort) character.Region);
                if (savedRegion == null || savedRegion.IsInstance || savedRegion.GetZone(character.Xpos, character.Ypos) == null)
                {
                    restoredPosition = true;
                    character.Region = partyRow.TownRegion;
                    character.Xpos = partyRow.TownX;
                    character.Ypos = partyRow.TownY;
                    character.Zpos = partyRow.TownZ;
                    character.Direction = partyRow.TownHeading;
                }
            }

            Region initialRegion = WorldMgr.GetRegion((ushort) character.Region);
            Zone initialZone = initialRegion?.GetZone(character.Xpos, character.Ypos);
            Vector3 initialPosition = new(character.Xpos, character.Ypos, character.Zpos);
            if (initialZone != null && ClientZoneBoundaries.TryClassifyPlayablePosition(initialZone, initialPosition, out bool inside) && !inside)
            {
                if (!ClientZoneBoundaries.TryRepairInitialPosition(initialZone, PathfindingProvider.Instance, initialPosition, out Vector3 validPosition))
                {
                    Region homeRegion = WorldMgr.GetRegion((ushort) partyRow.TownRegion);
                    Zone homeZone = homeRegion?.GetZone(partyRow.TownX, partyRow.TownY);
                    Vector3 home = new(partyRow.TownX, partyRow.TownY, partyRow.TownZ);
                    Vector3? floor = homeZone == null ? null : PathfindingProvider.Instance.GetClosestPoint(homeZone, home, 32, 32, 128, PathfindingProvider.Instance.DefaultFilters);
                    if (!floor.HasValue || !ClientZoneBoundaries.TryClassifyPlayablePosition(homeZone, floor.Value, out bool homeInside) || !homeInside)
                        throw new InvalidOperationException($"Saved position for {row.Name} is outside the client zone walls and has no validated recovery spawn.");
                    validPosition = floor.Value;
                    character.Region = homeRegion.ID;
                }
                character.Xpos = (int) validPosition.X;
                character.Ypos = (int) validPosition.Y;
                character.Zpos = (int) validPosition.Z;
                restoredPosition = true;
                log.Warn($"Corrected initial autobot position outside client zone walls: {row.Name}, zone {initialZone.ID}, {initialPosition} -> {validPosition}");
            }
            initialRegion = WorldMgr.GetRegion((ushort) character.Region);
            initialZone = initialRegion?.GetZone(character.Xpos, character.Ypos);
            initialPosition = new(character.Xpos, character.Ypos, character.Zpos);
            if (ClientZoneBoundaries.TryRepairInitialMeshPosition(initialZone, PathfindingProvider.Instance, initialPosition, out Vector3 meshPosition))
            {
                character.Xpos = (int) meshPosition.X;
                character.Ypos = (int) meshPosition.Y;
                character.Zpos = (int) meshPosition.Z;
                restoredPosition = true;
                log.Warn($"Corrected initial autobot position without a walkable surface: {row.Name}, {initialPosition} -> {meshPosition}");
            }
            Region bindRegion = WorldMgr.GetRegion((ushort) character.BindRegion);
            Zone bindZone = bindRegion?.GetZone(character.BindXpos, character.BindYpos);
            if (bindZone != null && ClientZoneBoundaries.TryClassifyPlayablePosition(bindZone, new(character.BindXpos, character.BindYpos, character.BindZpos), out bool bindInside) && !bindInside)
            {
                Region homeRegion = WorldMgr.GetRegion((ushort) partyRow.TownRegion);
                Zone homeZone = homeRegion?.GetZone(partyRow.TownX, partyRow.TownY);
                Vector3? homeFloor = homeZone == null ? null : PathfindingProvider.Instance.GetClosestPoint(homeZone,
                    new(partyRow.TownX, partyRow.TownY, partyRow.TownZ), 32, 32, 128, PathfindingProvider.Instance.DefaultFilters);
                if (homeFloor.HasValue && ClientZoneBoundaries.TryClassifyPlayablePosition(homeZone, homeFloor.Value, out bool homeInside) && homeInside)
                {
                    character.BindRegion = partyRow.TownRegion;
                    character.BindXpos = (int) homeFloor.Value.X;
                    character.BindYpos = (int) homeFloor.Value.Y;
                    character.BindZpos = (int) homeFloor.Value.Z;
                    character.BindHeading = partyRow.TownHeading;
                    restoredPosition = true;
                }
            }
            BotPlayer bot = null;
            try
            {
                bot = BotManager.Attach(profile, null, account, character, newBody);
                bot.AutoBot = row;
                // A real character keeps a real settings row, as players get at login.
                if (!bot.Settings.IsPersisted)
                    GameServer.Database.AddObject(bot.Settings);
                bot.NeedsFirstSave = newBody || restoredPosition;

                if (newBody)
                {
                    // Keep the look it was first given; ChangeClass picks a random race.
                    if (row.Model != 0)
                    {
                        bot.Race = (short) row.Race;
                        bot.Model = (ushort) row.Model;
                    }
                    else
                    {
                        row.Race = bot.Race;
                        row.Model = bot.Model;
                    }

                    // The player Model setter only saves for GMs; write the look to the character directly.
                    character.Race = bot.Race;
                    character.CurrentModel = bot.Model;
                    character.CreationModel = bot.Model;
                }

                if (newBot)
                {
                    row.Experience = bot.GetExperienceNeededForLevel(bot.Level);
                    bot.Experience = row.Experience;
                }
                return bot;
            }
            catch
            {
                if (bot != null)
                {
                    try
                    {
                        BotManager.RemoveFromWorld(bot);
                    }
                    catch (Exception cleanupError)
                    {
                        log.Error($"Cleaning up failed autonomous bot {row.Name} failed", cleanupError);
                    }
                }

                throw;
            }
        }

        private static string GenerateName(eRealm realm, HashSet<string> taken)
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                string name = BotNames.Generate(realm, n => Util.Random(0, n - 1));
                if (!taken.Contains(name) && IsNameFree(name))
                    return name;
            }
            return "Wanderer" + Util.Random(1000, 9999);
        }

        private static bool IsNameFree(string name)
        {
            return ClientService.Instance.GetPlayerByExactName(name) == null
                && GameServer.Database.SelectObjects<DBAutoBot>(DB.Column(nameof(DBAutoBot.Name)).IsEqualTo(name)).Count == 0
                && GameServer.Database.SelectObjects<DBBotProfile>(DB.Column(nameof(DBBotProfile.Name)).IsEqualTo(name)).Count == 0
                && GameServer.Database.SelectObjects<DbCoreCharacter>(DB.Column(nameof(DbCoreCharacter.Name)).IsEqualTo(name)).Count == 0;
        }

        #endregion

        /// <summary>The last server-wide bot announcement.</summary>
        public static string LastAnnouncement { get; private set; } = string.Empty;

        /// <summary>Tells every real player on the server, in their system window.</summary>
        public static void Announce(string text)
        {
            LastAnnouncement = text;
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player is not Commands.FakePlayer && player.ObjectState == GameObject.eObjectState.Active)
                    player.Out.SendMessage(text, PacketHandler.eChatType.CT_Important, PacketHandler.eChatLoc.CL_SystemWindow);
            }
        }

        #region Saving and removing

        /// <summary>
        /// Saves a changed row. The database only writes rows marked dirty, and these tables use plain
        /// properties that don't mark themselves.
        /// </summary>
        public static bool Persist(DataObject row)
        {
            row.Dirty = true;
            return GameServer.Database.SaveObject(row);
        }

        /// <summary>Writes each member's level, experience, money and position, and the party's state.</summary>
        /// <param name="characters">Also the full player save of each member; off for the frequent small saves.</param>
        public static void Save(BotParty party, bool characters = true)
        {
            if (party == null)
                return;

            try
            {
                foreach (BotPlayer bot in party.Members)
                {
                    DBAutoBot row = bot.AutoBot;
                    if (row == null)
                        continue;

                    if (characters || bot.NeedsFirstSave)
                        SaveCharacter(bot);

                    UpdateRow(bot, row);
                    BotWrites.EnqueueLatest($"autobot:{row.AutoBotId}", () => Persist(row));
                }
                SaveParty(party);
            }
            catch (Exception e)
            {
                log.Error($"Saving autonomous party {party.Id} failed", e);
            }
        }

        /// <summary>Just the party's own row (activity, town, trials): the small frequent save.</summary>
        public static void SaveParty(BotParty party)
        {
            DBAutoBotParty row = party.Row;
            BotWrites.EnqueueLatest($"autobotparty:{row.PartyId}", () => Persist(row));
        }

        /// <summary>One bot's character and autobot row, e.g. after it levels.</summary>
        public static void SaveBot(BotPlayer bot)
        {
            SaveCharacter(bot);
            if (bot.AutoBot is DBAutoBot row)
            {
                UpdateRow(bot, row);
                BotWrites.EnqueueLatest($"autobot:{row.AutoBotId}", () => Persist(row));
            }
        }

        /// <summary>Copies what /autobot shows and older code reads into the autobot row.</summary>
        private static void UpdateRow(BotPlayer bot, DBAutoBot row)
        {
            row.Level = bot.Level;
            row.Experience = bot.Experience;
            row.Money = bot.GetCurrentMoney();
            row.PlayedSeconds = bot.PlayedTime;
            // Instances don't outlive a restart; keep the last real place instead.
            if (bot.CurrentRegion != null && !bot.CurrentRegion.IsInstance && bot.ObjectState == GameObject.eObjectState.Active)
            {
                row.Region = bot.CurrentRegionID;
                row.X = bot.X;
                row.Y = bot.Y;
                row.Z = bot.Z;
                row.Heading = bot.Heading;
            }
        }

        /// <summary>The bot's character, inventory and the rest, through the normal player save.</summary>
        internal static void SaveCharacter(BotPlayer bot)
        {
            // Off the game loop, as the server's own periodic player save is.
            bot.NeedsFirstSave = false;
            string key = $"character:{bot.AutoBot?.AutoBotId ?? bot.InternalID}";
            string name = bot.Name;
            WeakReference<BotPlayer> weakBot = new(bot);
            BotWrites.EnqueueLatest(key, () =>
            {
                if (!weakBot.TryGetTarget(out BotPlayer current)
                    || current.ObjectState == GameObject.eObjectState.Deleted
                    || current.AutoBot == null)
                    return;
                try
                {
                    current.SaveIntoDatabase();
                }
                catch (Exception e)
                {
                    log.Error($"Saving autonomous bot {name}'s character failed", e);
                }
            });
        }

        /// <summary>Preserves the last queued character save before an autonomous bot is disposed.</summary>
        internal static void FlushCharacterSave(BotPlayer bot)
        {
            if (bot?.IsAutonomous != true)
                return;
            BotWrites.RunLatest($"character:{bot.AutoBot?.AutoBotId ?? bot.InternalID}");
        }

        /// <summary>Takes a party out of the world. Deactivated parties stay saved but don't return at startup.</summary>
        public static void Despawn(BotParty party, bool deactivate)
        {
            if (party == null)
                return;

            Save(party);
            foreach (BotPlayer bot in party.Members.ToList())
            {
                try
                {
                    BotManager.RemoveFromWorld(bot);
                }
                catch (Exception e)
                {
                    log.Error($"Removing autonomous bot {bot.Name} failed", e);
                }
            }
            party.ReleaseAfterDespawn();
            UnregisterParty(party.Id);
            if (_parties.IsEmpty)
                HuntingSpots.ClearCaches();

            if (deactivate)
            {
                party.Row.Active = false;
                BotWrites.EnqueueLatest($"autobotparty:{party.Row.PartyId}", () => Persist(party.Row));
            }
        }

        /// <summary>Removes a party for good, rows and all.</summary>
        public static void Delete(BotParty party)
        {
            // RemoveFromWorld detaches each bot from its database row so a removed bot
            // cannot keep the party/database graph alive. Capture the rows first because
            // they are still needed for the permanent delete below.
            List<DBAutoBot> rows = party?.Members
                .Select(bot => bot.AutoBot)
                .OfType<DBAutoBot>()
                .ToList() ?? new List<DBAutoBot>();
            Despawn(party, deactivate: false);
            // After the despawn's saves, on the same writer, so nothing is written back afterwards.
            foreach (DBAutoBot row in rows)
            {
                BotWrites.Enqueue(() =>
                {
                    DeleteRecords(row.AutoBotId);
                    GameServer.Database.DeleteObject(row);
                });
            }
            DBAutoBotParty partyRow = party.Row;
            BotWrites.Enqueue(() => GameServer.Database.DeleteObject(partyRow));
        }

        // Parties deleted while waiting to be restored: never restored.
        private static readonly ConcurrentDictionary<string, bool> _deletedIds = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Deletes every party, in the world or only saved, that was spawned above <paramref name="level"/>.
        /// Parties with no recorded start level (0) are left alone. Returns how many were deleted.
        /// </summary>
        public static int DeleteStartedAbove(int level)
        {
            int count = 0;
            HashSet<string> live = new(StringComparer.OrdinalIgnoreCase);
            foreach (BotParty party in LiveParties)
            {
                live.Add(party.Id);
                if (party.Row.StartLevel > level)
                {
                    Delete(party);
                    count++;
                }
            }

            // Saved parties not in the world (despawned, or still waiting to be restored after a restart).
            foreach (DBAutoBotParty row in GameServer.Database.SelectObjects<DBAutoBotParty>(DB.Column(nameof(DBAutoBotParty.StartLevel)).IsGreaterThan(level)))
            {
                if (live.Contains(row.PartyId))
                    continue;
                _deletedIds[row.PartyId] = true;
                List<DBAutoBot> bots = GameServer.Database.SelectObjects<DBAutoBot>(DB.Column(nameof(DBAutoBot.PartyId)).IsEqualTo(row.PartyId)).ToList();
                BotWrites.Enqueue(() =>
                {
                    try
                    {
                        foreach (DBAutoBot bot in bots)
                        {
                            DeleteRecords(bot.AutoBotId);
                            GameServer.Database.DeleteObject(bot);
                        }
                        GameServer.Database.DeleteObject(row);
                    }
                    finally
                    {
                        // A failed database delete must not leave the party permanently marked as
                        // deleted; otherwise a queued restore can retain its id forever.
                        _deletedIds.TryRemove(row.PartyId, out _);
                    }
                });
                count++;
            }
            return count;
        }

        /// <summary>A bot's character, account, items and account money.</summary>
        private static void DeleteRecords(string characterId)
        {
            try
            {
                // First-kill progress is stored separately from the bot character row.
                // Remove it with the rest of the bot's records so repeated test runs do
                // not leave one Redis list behind per deleted bot.
                GamePlayer.DeleteFirstTimeMobKills(characterId);

                var items = GameServer.Database.SelectObjects<DbInventoryItem>(DB.Column("OwnerID").IsEqualTo(characterId));
                if (items.Count > 0)
                    GameServer.Database.DeleteObject(items);

                DbCoreCharacter character = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(characterId));
                if (character == null)
                    return;

                string accountName = character.AccountName;
                GameServer.Database.DeleteObject(character);
                // Loaded after the character is gone: an account loaded before carries it as a relation and
                // deleting the account then tries to delete the character a second time ("keyvalue changed?").
                DbAccount account = DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(accountName));
                if (account != null && account.Name.StartsWith("bot_", StringComparison.Ordinal))
                {
                    var money = GameServer.Database.SelectObjects<DbAccountXMoney>(DB.Column("AccountID").IsEqualTo(account.ObjectId));
                    if (money.Count > 0)
                        GameServer.Database.DeleteObject(money);
                    GameServer.Database.DeleteObject(account);
                }
            }
            catch (Exception e)
            {
                log.Error($"Deleting autonomous bot {characterId}'s records failed", e);
            }
        }

        /// <summary>Cancels startup/bulk restores and takes every live party out of the world.</summary>
        public static int DespawnAll()
        {
            // No queued party move can remain valid once every live party is being removed.
            _moves.Clear();

            while (_restoreQueue.TryDequeue(out string partyId))
            {
                DBAutoBotParty row = GameServer.Database.FindObjectByKey<DBAutoBotParty>(partyId);
                if (row == null || !row.Active)
                    continue;

                row.Active = false;
                BotWrites.EnqueueLatest($"autobotparty:{partyId}", () => Persist(row));
            }

            int count = 0;
            foreach (BotParty party in Parties)
            {
                Despawn(party, deactivate: true);
                count++;
            }

            _moves.Clear();

            return count;
        }

        /// <summary>Queues saved parties at the startup restore rate without duplicating pending work.</summary>
        public static int QueueRestoreAll()
        {
            HashSet<string> queued = new(_restoreQueue, StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (DBAutoBotParty row in GameServer.Database.SelectAllObjects<DBAutoBotParty>())
            {
                if (_parties.ContainsKey(row.PartyId) || _deletedIds.ContainsKey(row.PartyId) || !queued.Add(row.PartyId))
                    continue;

                _restoreQueue.Enqueue(row.PartyId);
                count++;
            }

            return count;
        }

        /// <summary>Brings back a saved, inactive party by a member's name.</summary>
        public static bool TryRestore(string name, out string message)
        {
            DBAutoBot row = GameServer.Database.SelectObjects<DBAutoBot>(DB.Column(nameof(DBAutoBot.Name)).IsEqualTo(name)).FirstOrDefault();
            if (row == null)
            {
                message = $"No saved autonomous bot named {name}.";
                return false;
            }

            if (_parties.ContainsKey(row.PartyId))
            {
                message = $"{row.Name}'s party is already in the world.";
                return false;
            }

            if (!Restore(row.PartyId, out BotParty party))
            {
                message = $"{row.Name}'s party could not be restored.";
                return false;
            }

            party.Row.Active = true;
            BotWrites.EnqueueLatest($"autobotparty:{party.Row.PartyId}", () => Persist(party.Row));
            message = $"Restored {party.Describe()}.";
            return true;
        }

        private static bool Restore(string partyId, out BotParty party)
        {
            party = null;
            if (_deletedIds.ContainsKey(partyId))
                return false;
            DBAutoBotParty partyRow = GameServer.Database.FindObjectByKey<DBAutoBotParty>(partyId);
            if (partyRow == null)
                return false;

            List<DBAutoBot> rows = GameServer.Database.SelectObjects<DBAutoBot>(DB.Column(nameof(DBAutoBot.PartyId)).IsEqualTo(partyId)).ToList();
            if (rows.Count == 0 || BotCount + rows.Count > MaxBots)
                return false;

            party = Spawn(partyRow, rows, newBots: false);
            return party != null;
        }

        #endregion

        #region Wanderers joining and leaving

        // Brains think in parallel per party, so a bot only changes party here, on the game loop, between thinks.
        // Keep only the latest request: a wanderer can ask for the same move repeatedly while it is
        // waiting for the next game-loop tick. Storing every duplicate retains whole party graphs.
        private readonly record struct PendingMove(BotParty From, BotParty To, BotPlayer Bot);
        private static readonly ConcurrentDictionary<BotPlayer, PendingMove> _moves = new();

        /// <summary>A wanderer has walked up to <paramref name="group"/> and asks to join it.</summary>
        internal static void RequestJoin(BotParty wanderer, BotParty group)
        {
            if (wanderer.Members.Count == 1)
            {
                BotPlayer bot = wanderer.Members[0];
                _moves[bot] = new PendingMove(wanderer, group, bot);
            }
        }

        /// <summary>A wanderer in <paramref name="group"/> has drifted out of its levels and goes off alone again.</summary>
        internal static void RequestLeave(BotParty group, BotPlayer bot)
        {
            _moves[bot] = new PendingMove(group, null, bot);
        }

        /// <summary>Removes a queued party move when a wanderer is despawned before the game-loop applies it.</summary>
        internal static void ForgetMove(BotPlayer bot)
        {
            if (bot != null)
                _moves.TryRemove(bot, out _);
        }

        private static void ApplyMoves()
        {
            ICollection<KeyValuePair<BotPlayer, PendingMove>> pendingMoves = _moves;
            foreach (KeyValuePair<BotPlayer, PendingMove> entry in _moves)
            {
                // Remove only the value that was observed. If another thread replaced it, leave
                // the newer request for the next pass instead of applying an obsolete move.
                if (!pendingMoves.Remove(entry))
                    continue;

                PendingMove move = entry.Value;
                try
                {
                    if (move.Bot?.ObjectState != GameObject.eObjectState.Active ||
                        move.From == null || !_parties.ContainsKey(move.From.Id))
                        continue;

                    if (move.To != null)
                        Join(move.From, move.To);
                    else
                        Leave(move.From, move.Bot);
                }
                catch (Exception e)
                {
                    log.Error($"Moving autonomous bot {move.Bot?.Name} between parties failed", e);
                }
            }
        }

        /// <summary>Moves a lone wanderer into <paramref name="group"/>; its own party row goes.</summary>
        internal static bool Join(BotParty wanderer, BotParty group)
        {
            if (wanderer.IsDedicatedCrafter || group.IsDedicatedCrafter || wanderer == group || !_parties.ContainsKey(wanderer.Id) || !_parties.ContainsKey(group.Id) || wanderer.Members.Count != 1)
                return false;

            BotPlayer bot = wanderer.Members[0];
            if (!bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active || !group.InWorld
                || !BotParty.CanJoin(bot.Level, group.Members.Select(member => (int) member.Level).ToList(), MaxPartySize))
                return false;

            UnregisterParty(wanderer.Id);
            wanderer.Remove(bot);
            group.Join(bot);

            DBAutoBot row = bot.AutoBot;
            DBAutoBotParty oldRow = wanderer.Row;
            if (row != null)
            {
                row.PartyId = group.Id;
                row.Wanderer = true;
                UpdateRow(bot, row);
                BotWrites.EnqueueLatest($"autobot:{row.AutoBotId}", () => Persist(row));
            }
            BotWrites.Enqueue(() => GameServer.Database.DeleteObject(oldRow));
            SaveParty(group);
            return true;
        }

        /// <summary>Takes a wanderer out of <paramref name="group"/> into a party of its own again.</summary>
        internal static bool Leave(BotParty group, BotPlayer bot)
        {
            if (!_parties.ContainsKey(group.Id) || !group.Members.Contains(bot) || group.Members.Count < 2)
                return false;

            group.Leave(bot);
            DBAutoBotParty partyRow = new()
            {
                Kind = BotPartyKind.Wanderer.ToString(),
                Realm = group.Row.Realm,
                Active = true,
                TownRegion = group.Row.TownRegion,
                TownX = group.Row.TownX,
                TownY = group.Row.TownY,
                TownZ = group.Row.TownZ,
                TownHeading = group.Row.TownHeading,
                LevelAtLastTown = bot.Level,
                StartLevel = group.Row.StartLevel,
                CreatedAt = DateTime.UtcNow
            };

            DBAutoBot row = bot.AutoBot;
            if (row != null)
            {
                row.PartyId = partyRow.PartyId;
                row.PartySlot = 0;
                row.Wanderer = false;
                UpdateRow(bot, row);
            }

            BotParty wanderer = new(partyRow);
            wanderer.Add(bot);
            RegisterParty(wanderer);
            BotWrites.Enqueue(() => GameServer.Database.AddObject(partyRow));
            if (row != null)
                BotWrites.EnqueueLatest($"autobot:{row.AutoBotId}", () => Persist(row));
            SaveParty(group);
            return true;
        }

        #endregion

        #region Ticking and server lifetime

        /// <summary>Called from <see cref="BotService"/> every game loop tick.</summary>
        /// <summary>Set by /autobot stopall: every autonomous bot stays in the world but stops thinking.</summary>
        public static volatile bool AllFrozen;

        internal static void Tick()
        {
            long now = GameLoop.GameLoopTime;

            ApplyMoves();
            BotLearning.Tick(now);
            BotEvolution.Tick(now, LiveParties);
            BotReport.Tick(now);
            AutoBotGuilds.Tick(now);

            if (now >= _nextRestore && _restoreQueue.TryDequeue(out string partyId))
            {
                _nextRestore = now + RestoreIntervalMilliseconds;
                try
                {
                    if (!_parties.ContainsKey(partyId))
                    {
                        if (Restore(partyId, out BotParty restored))
                        {
                            restored.Row.Active = true;
                            BotWrites.EnqueueLatest($"autobotparty:{restored.Id}", () => Persist(restored.Row));
                        }
                        else
                            log.Warn($"Autonomous party {partyId} could not be restored.");
                    }
                }
                catch (Exception e)
                {
                    log.Error($"Restoring autonomous party {partyId} failed", e);
                }
            }

            // Each party is saved once per interval, a few every second, so thousands of bots never all
            // write at once.
            if (now >= _nextSave)
            {
                _nextSave = now + 1000;
                if (_saveQueue.IsEmpty)
                {
                    foreach (string id in _parties.Keys)
                        _saveQueue.Enqueue(id);
                }
                int perSecond = Math.Max(1, (int) Math.Ceiling(_parties.Count / (SaveIntervalMilliseconds / 1000.0)));
                for (int n = 0; n < perSecond && _saveQueue.TryDequeue(out string saveId); n++)
                {
                    // Character saves are spread with the party schedule; the global world-save loop skips
                    // autonomous bots so 10k bots do not all write at one timer boundary.
                    if (_parties.TryGetValue(saveId, out BotParty party))
                        Save(party, characters: true);
                }
            }
        }

        /// <summary>A member could not get into the world: take the whole party out, keeping it saved.</summary>
        internal static void OnEntryFailed(BotPlayer bot)
        {
            if (bot.Party != null)
                Despawn(bot.Party, deactivate: false);
        }

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            try
            {
                // Spawned a party per second by Tick, so a large roster doesn't stall startup.
                foreach (DBAutoBotParty row in GameServer.Database.SelectObjects<DBAutoBotParty>(DB.Column(nameof(DBAutoBotParty.Active)).IsEqualTo(true)))
                    _restoreQueue.Enqueue(row.PartyId);
            }
            catch (Exception ex)
            {
                log.Error("Loading autonomous bot parties failed", ex);
            }
        }

        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            // Finish what is queued, then save everyone at once on this thread.
            BotWrites.Shutdown();
            foreach (BotParty party in LiveParties)
                Save(party);
        }

        #endregion
    }
}
