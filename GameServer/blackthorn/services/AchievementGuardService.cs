using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GS
{
    // Runs the leaderboards for all Achievement Guard NPC types.
    // LWRP: guild.CurrentWeekRps is maintained live by GamePlayer — GuildMgr.GetGuilds() is the source of truth.
    // Solo: per-player kill counts are cached in _playerSoloMap; a dirty flag drives the 10-min tick.
    // Against the Odds: successful victories are cached in a rolling seven-day window and hydrated from GroupFight on startup.
    // Weekly reset fires every Monday via RolloverSchedulerService.
    public sealed class AchievementGuardService
    {
        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public sealed record RealmSnapshot(
            IReadOnlyList<(string Name, long Score)>  LwrpTop,
            IReadOnlyList<(string Name, int Kills)>   SoloTop,
            IReadOnlyList<(string Name, int Victories)> FairFightTop
        );

        public static AchievementGuardService Instance { get; } = new();

        // Per-realm dirty flag for solo kills — set to 1 on kill, cleared by the timer.
        private readonly int[] _requiresSoloCheck  = new int[4]; // indexed by (int)eRealm

        // Per-realm dirty flag for Against the Odds victories — set when a leader may have changed.
        private readonly int[] _requiresFairFightCheck = new int[4]; // indexed by (int)eRealm

        // Interact window data — rebuilt in background every 10 min, swapped in atomically.
        private readonly RealmSnapshot[] _cachedSnapshots = new RealmSnapshot[4]; // indexed by (int)eRealm

        private volatile System.Threading.Timer _leaderCheckTimer;
        private Task _startupHydration = Task.CompletedTask;
        private const int LEADER_CHECK_MS = 10 * 60 * 1000; // 10 minutes
        private const int SNAPSHOT_LIMIT = 10;
        private const int FAIR_FIGHT_WINDOW_DAYS = 7;
        public const int MinimumTrackedLevel = 36;
        private static readonly eRealm[] PlayableRealms =
        {
            eRealm.Albion,
            eRealm.Midgard,
            eRealm.Hibernia,
        };

        private readonly record struct SoloKillEntry(eRealm Realm, string Name, int Kills);

        private sealed class SoloTrackingState
        {
            // per-player solo kill totals this week, keyed by InternalID
            internal readonly ConcurrentDictionary<string, SoloKillEntry> PlayerSoloMap = new();

            // cached kill count and appearance for the current solo leader, per realm
            internal readonly int[] LeaderKills = new int[4]; // indexed by (int)eRealm
            internal readonly LeaderAppearance[] Leaders = new LeaderAppearance[4]; // indexed by (int)eRealm
        }

        private SoloTrackingState _soloTracking = new();

        private readonly record struct FairFightPlayerKey(eRealm Realm, string Name);

        private readonly record struct FairFightVictoryEvent(
            FairFightPlayerEntry Player,
            DateTimeOffset ExpiresAt
        );

        private sealed class FairFightPlayerKeyComparer : IEqualityComparer<FairFightPlayerKey>
        {
            internal static readonly FairFightPlayerKeyComparer Instance = new();

            public bool Equals(FairFightPlayerKey left, FairFightPlayerKey right)
                => left.Realm == right.Realm
                   && StringComparer.OrdinalIgnoreCase.Equals(left.Name, right.Name);

            public int GetHashCode(FairFightPlayerKey key)
                => HashCode.Combine(key.Realm, StringComparer.OrdinalIgnoreCase.GetHashCode(key.Name ?? string.Empty));
        }

        private sealed class FairFightPlayerEntry
        {
            internal readonly eRealm Realm;
            internal readonly string Name;
            internal int Victories;

            internal FairFightPlayerEntry(eRealm realm, string name)
            {
                Realm = realm;
                Name = name;
            }
        }

        private sealed record FairFightLeader(
            string Name,
            int Victories,
            LeaderAppearance Appearance
        );

        private sealed class FairFightTrackingState
        {
            internal readonly object SyncRoot = new();
            internal readonly Dictionary<FairFightPlayerKey, FairFightPlayerEntry> PlayerMap =
                new(FairFightPlayerKeyComparer.Instance);
            internal PriorityQueue<FairFightVictoryEvent, long> Expirations = new();
            internal readonly FairFightLeader[] Leaders = new FairFightLeader[4];
        }

        private readonly FairFightTrackingState _fairFightTracking = new();

        // cached NPC refs so we don't scan all world objects on every leader check
        private readonly Lock _npcListLock = new();
        private readonly List<AchievementGuardLWRP> _lwrpNpcs = new(6);
        private readonly List<AchievementGuardSolo> _soloNpcs = new(6);
        private readonly List<AchievementGuardFairFight> _fairFightNpcs = new(6);

        // Bumped on every weekly reset so timer tasks mid-scan can detect stale data and bail.
        private int _generation;
        private int _weeklyResetSubscribed;

        private AchievementGuardService() { }

        private static readonly eInventorySlot[] AppearanceSlots =
        {
            eInventorySlot.HeadArmor,
            eInventorySlot.TorsoArmor,
            eInventorySlot.LegsArmor,
            eInventorySlot.ArmsArmor,
            eInventorySlot.HandsArmor,
            eInventorySlot.FeetArmor,
            eInventorySlot.Cloak,
            eInventorySlot.RightHandWeapon,
            eInventorySlot.LeftHandWeapon,
            eInventorySlot.TwoHandWeapon,
            eInventorySlot.DistanceWeapon,
        };

        private static readonly int[] AppearanceSlotInts =
        {
            (int)eInventorySlot.HeadArmor,
            (int)eInventorySlot.TorsoArmor,
            (int)eInventorySlot.LegsArmor,
            (int)eInventorySlot.ArmsArmor,
            (int)eInventorySlot.HandsArmor,
            (int)eInventorySlot.FeetArmor,
            (int)eInventorySlot.Cloak,
            (int)eInventorySlot.RightHandWeapon,
            (int)eInventorySlot.LeftHandWeapon,
            (int)eInventorySlot.TwoHandWeapon,
            (int)eInventorySlot.DistanceWeapon,
        };

        internal sealed record EquipPiece(eInventorySlot Slot, int Model, int Color, int Effect, int Extension, int Emblem);

        private sealed record LeaderAppearance(
            string Name,
            ushort Model,
            IReadOnlyList<EquipPiece> Equipment
        );

        private static ushort NpcModelForRace(int race, bool female)
            => (ushort)((eRace)race switch
            {
                eRace.Briton      => female ? eLivingModel.BritonFemale      : eLivingModel.BritonMale,
                eRace.Highlander  => female ? eLivingModel.HighlanderFemale  : eLivingModel.HighlanderMale,
                eRace.Saracen     => female ? eLivingModel.SaracenFemale     : eLivingModel.SaracenMale,
                eRace.Avalonian   => female ? eLivingModel.AvalonianFemale   : eLivingModel.AvalonianMale,
                eRace.Inconnu     => female ? eLivingModel.InconnuFemale     : eLivingModel.InconnuMale,
                eRace.HalfOgre    => female ? eLivingModel.HalfOgreFemale    : eLivingModel.HalfOgreMale,
                eRace.Korazh      => eLivingModel.MinotaurMaleAlb,
                eRace.Troll       => female ? eLivingModel.TrollFemale       : eLivingModel.TrollMale,
                eRace.Norseman    => female ? eLivingModel.NorseFemale       : eLivingModel.NorseMale,
                eRace.Kobold      => female ? eLivingModel.KoboldFemale      : eLivingModel.KoboldMale,
                eRace.Dwarf       => female ? eLivingModel.DwarfFemale       : eLivingModel.DwarfMale,
                eRace.Valkyn      => female ? eLivingModel.ValkynFemale      : eLivingModel.ValkynMale,
                eRace.Frostalf    => female ? eLivingModel.FrostalfFemale    : eLivingModel.FrostalfMale,
                eRace.Deifrang    => eLivingModel.MinotaurMaleMid,
                eRace.Firbolg     => female ? eLivingModel.FirbolgFemale     : eLivingModel.FirbolgMale,
                eRace.Celt        => female ? eLivingModel.CeltFemale        : eLivingModel.CeltMale,
                eRace.Lurikeen    => female ? eLivingModel.LurikeenFemale    : eLivingModel.LurikeenMale,
                eRace.Elf         => female ? eLivingModel.ElfFemale         : eLivingModel.ElfMale,
                eRace.Shar        => female ? eLivingModel.SharFemale        : eLivingModel.SharMale,
                eRace.Sylvan      => female ? eLivingModel.SylvanFemale      : eLivingModel.SylvanMale,
                eRace.Graoch      => eLivingModel.MinotaurMaleHib,
                _                 => eLivingModel.BritonMale,
            });

        private static LeaderAppearance CaptureAppearance(GamePlayer player)
        {
            // player model IDs don't work on NPCs, map the race to its NPC model instead
            bool female = player.Gender == eGender.Female;
            ushort npcModel = NpcModelForRace(player.Race, female);

            var pieces = new List<EquipPiece>(AppearanceSlots.Length);
            foreach (var slot in AppearanceSlots)
            {
                var item = player.Inventory.GetItem(slot);
                if (item != null)
                    pieces.Add(new EquipPiece(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem));
            }
            return new LeaderAppearance(player.Name, npcModel, pieces);
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            WaitForStartupHydration();
            // Every 10 minutes: drain dirty flags and push leader changes to NPCs.
            var timer = new System.Threading.Timer(
                static _ => Instance.ScheduleLeaderCheck(),
                null, LEADER_CHECK_MS, 0);
            var previousTimer = Interlocked.Exchange(ref Instance._leaderCheckTimer, timer);
            previousTimer?.Dispose();

            // Reset weekly RPS/kill stats every Monday via RolloverSchedulerService.
            if (Interlocked.Exchange(ref Instance._weeklyResetSubscribed, 1) == 0)
            {
                RolloverSchedulerService.Instance.Subscribe(
                    RolloverSchedulerService.IntervalKey.Weekly,
                    ResetWeeklyRps);
            }

            // Populate leaderboards while independent startup handlers/caches load.
            // GameServer joins this task before opening logins, preventing live
            // kill updates from racing the initial reconstruction.
            Volatile.Write(ref Instance._startupHydration, Task.Run(HydrateFromDatabase));
        }

        public static void WaitForStartupHydration()
            => Volatile.Read(ref Instance._startupHydration).GetAwaiter().GetResult();

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            WaitForStartupHydration();
            var t = Interlocked.Exchange(ref Instance._leaderCheckTimer, null);
            t?.Dispose();
        }

        private static void HydrateFromDatabase()
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                // Load every character with weekly solo kills so a restart cannot truncate a
                // realm leaderboard based on a global cross-realm LIMIT.
                var soloChars = DOLDB<DbCoreCharacter>.SelectObjects(
                    DB.Column("CurrentWeekSoloKills").IsGreaterThan(0)
                      .And(DB.Column("Level").IsGreaterOrEqualTo(MinimumTrackedLevel)));

                // Build _playerSoloMap and find the #1 per realm from the DB results.
                var leaderByRealm = new Dictionary<eRealm, DbCoreCharacter>();
                SoloTrackingState tracking = Volatile.Read(ref Instance._soloTracking);
                foreach (var c in soloChars)
                {
                    eRealm realm = (eRealm)c.Realm;
                    if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) continue;

                    int kills = c.CurrentWeekSoloKills;
                    tracking.PlayerSoloMap[c.ObjectId] = new SoloKillEntry(realm, c.Name, kills);

                    int currentLeaderKills = Volatile.Read(ref tracking.LeaderKills[(int)realm]);
                    if (kills > currentLeaderKills ||
                        (kills == currentLeaderKills && ShouldReplaceLeader(leaderByRealm, realm, c)))
                    {
                        Volatile.Write(ref tracking.LeaderKills[(int)realm], kills);
                        leaderByRealm[realm] = c;
                    }
                }

                // Reconstruct _soloLeader from the leader's persisted inventory so that
                // ApplySoloLeaderAppearance can run immediately — this handles the restart
                // case where the 10-minute timer had not yet fired before shutdown.
                // Single query: all leader OwnerIDs + all appearance slots in one round-trip.
                if (leaderByRealm.Count > 0)
                {
                    var leaderIds          = leaderByRealm.Values.Select(c => c.ObjectId).ToList();

                    var allInvItems = DOLDB<DbInventoryItem>.SelectObjects(
                        DB.Column("OwnerID").IsIn(leaderIds)
                          .And(DB.Column("SlotPosition").IsIn(AppearanceSlotInts)));

                    // Group results by OwnerID in memory — no further DB calls.
                    var itemsByOwner = allInvItems.GroupBy(i => i.OwnerID)
                        .ToDictionary(g => g.Key, g => g.ToList());

                    foreach (var kv in leaderByRealm)
                    {
                        eRealm realm = kv.Key;
                        DbCoreCharacter c = kv.Value;
                        bool female = c.Gender != 0;
                        ushort model = NpcModelForRace(c.Race, female);

                        // Build a slot→item map for O(1) lookup per appearance slot.
                        var slotMap = new Dictionary<int, DbInventoryItem>();
                        if (itemsByOwner.TryGetValue(c.ObjectId, out var invItems))
                            foreach (var item in invItems)
                                slotMap[item.SlotPosition] = item;

                        var pieces = new List<EquipPiece>(AppearanceSlots.Length);
                        foreach (var slot in AppearanceSlots)
                        {
                            if (slotMap.TryGetValue((int)slot, out var item))
                                pieces.Add(new EquipPiece(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem));
                        }

                        Volatile.Write(ref tracking.Leaders[(int)realm], new LeaderAppearance(c.Name, model, pieces));
                    }
                }

                // LWRP: GuildMgr is already loaded — guild.CurrentWeekRps is live in memory.
                // No DB query needed here at all.

                // Push the current LWRP leader to the NPCs.
                foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    Instance.ApplyLwrpLeaderForRealm(realm);

                // Solo NPC: apply the reconstructed leader appearance (this also saves to DB so
                // subsequent restarts load cleanly without needing to reconstruct again).
                // For realms with no kills this week, restore default appearance instead.
                foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                {
                    if (Volatile.Read(ref tracking.LeaderKills[(int)realm]) == 0)
                    {
                        foreach (AchievementGuardSolo npc in Instance.GetSoloNpcs())
                            if (npc.Realm == realm) npc.RestoreDefaultAppearance();
                    }
                    else
                    {
                        Instance.ApplySoloLeaderAppearance(realm);
                    }
                }

                // Against the Odds victories use a rolling seven-day window rather than the weekly
                // reset used by LWRP and solo kills.
                HydrateFairFightFromDatabase();
                foreach (eRealm realm in PlayableRealms)
                    Instance.ApplyFairFightLeaderAppearance(realm);

                // Build initial snapshots so the interact window is populated from the first click.
                foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    Volatile.Write(ref Instance._cachedSnapshots[(int)realm], Instance.BuildSnapshot(realm));

                log.Info($"AchievementGuardService: DB hydration complete — {soloChars.Count} solo char(s) loaded.");
            }
            catch (Exception ex)
            {
                log.Error($"AchievementGuardService: DB hydration failed: {ex}");
            }
            finally
            {
                log.Info($"AchievementGuardService: startup hydration finished in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.");
            }
        }

        private static void HydrateFairFightFromDatabase()
        {
            try
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                DateTimeOffset cutoff = now.AddDays(-FAIR_FIGHT_WINDOW_DAYS);
                DateTime cutoffDate = cutoff.UtcDateTime.Date;

                // RecordedDate is indexed and narrows the query before the exact timestamp
                // check below enforces a true rolling seven-day window.
                // Use the date index rather than the legacy IsFairFight marker so
                // recently recorded 1vN and larger-mismatch victories that were
                // not eligible under the old rules can still hydrate correctly.
                var recentFightRecords = DOLDB<DbGroupFight>.SelectObjects(
                    DB.Column(nameof(DbGroupFight.RecordedDate)).IsGreaterOrEqualTo(cutoffDate));

                if (recentFightRecords == null || recentFightRecords.Count == 0)
                {
                    lock (Instance._fairFightTracking.SyncRoot)
                    {
                        Instance._fairFightTracking.PlayerMap.Clear();
                        Instance._fairFightTracking.Expirations = new();
                        Array.Clear(Instance._fairFightTracking.Leaders, 0, Instance._fairFightTracking.Leaders.Length);
                    }

                    log.Info("AchievementGuardService: no Against the Odds fights found in the rolling window.");
                    return;
                }

                var recentFights = new List<DbGroupFight>(recentFightRecords.Count);
                var fightGuids = new List<string>(recentFightRecords.Count);
                foreach (DbGroupFight fight in recentFightRecords)
                {
                    if (fight == null || string.IsNullOrEmpty(fight.FightGuid) || fight.FightEndTimestamp <= 0)
                        continue;

                    DateTimeOffset fightEnd;
                    try { fightEnd = DateTimeOffset.FromUnixTimeSeconds(fight.FightEndTimestamp); }
                    catch (ArgumentOutOfRangeException) { continue; }

                    if (fightEnd < cutoff || fightEnd > now)
                        continue;

                    recentFights.Add(fight);
                    fightGuids.Add(fight.FightGuid);
                }

                var participantsByFight = new Dictionary<string, List<FairFightSurvivor>>(StringComparer.Ordinal);
                if (fightGuids.Count > 0)
                {
                    // Only survivors affect the winning realm or earn victories.
                    // Avoid materializing combat metrics and large serialized spec/RA
                    // payloads for every historical participant during startup.
                    WhereClause where = DB.Column(nameof(DbGroupFightParticipant.FightGuid)).IsIn(fightGuids)
                        .And(DB.Column(nameof(DbGroupFightParticipant.Survived)).IsEqualTo(true));
                    GameServer.Database.ExecuteReader(
                        "SELECT FightGuid, PlayerName, Realm, Level FROM GroupFightParticipant " + where.ParameterizedText,
                        where.Parameters,
                        reader =>
                    {
                        while (reader.Read())
                        {
                            string fightGuid = reader.IsDBNull(0) ? null : reader.GetString(0);
                            if (string.IsNullOrEmpty(fightGuid))
                                continue;

                            if (!participantsByFight.TryGetValue(fightGuid, out var fightParticipants))
                            {
                                fightParticipants = new List<FairFightSurvivor>();
                                participantsByFight[fightGuid] = fightParticipants;
                            }

                            fightParticipants.Add(new FairFightSurvivor((eRealm)reader.GetInt32(2),
                                reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(3)));
                        }
                    });
                }

                FairFightTrackingState tracking = Instance._fairFightTracking;
                int victoryCount = 0;
                lock (tracking.SyncRoot)
                {
                    tracking.PlayerMap.Clear();
                    tracking.Expirations = new();
                    Array.Clear(tracking.Leaders, 0, tracking.Leaders.Length);

                    foreach (DbGroupFight fight in recentFights)
                    {
                        if (!participantsByFight.TryGetValue(fight.FightGuid, out var fightParticipants))
                            continue;

                        if (!TryGetWinningRealm(fight, fightParticipants, out eRealm winningRealm))
                            continue;

                        DateTimeOffset expiresAt = DateTimeOffset.FromUnixTimeSeconds(fight.FightEndTimestamp)
                            .AddDays(FAIR_FIGHT_WINDOW_DAYS);

                        foreach (FairFightSurvivor participant in fightParticipants)
                        {
                            if (participant.Realm != winningRealm)
                                continue;

                            if (participant.Level < MinimumTrackedLevel)
                                continue;

                            AddFairFightVictoryLocked(tracking, winningRealm, participant.PlayerName, expiresAt);
                            victoryCount++;
                        }
                    }

                    RebuildAllFairFightLeadersLocked(tracking);
                }

                LoadFairFightLeaderAppearances(PlayableRealms);

                log.Info($"AchievementGuardService: Against the Odds hydration complete — {recentFights.Count} fight(s), {victoryCount} victory(ies) loaded.");
            }
            catch (Exception ex)
            {
                log.Error($"AchievementGuardService: Against the Odds hydration failed: {ex}");
            }
        }

        internal readonly record struct FairFightSurvivor(eRealm Realm, string PlayerName, int Level);

        internal static bool TryGetWinningRealm(
            DbGroupFight fight,
            IReadOnlyList<FairFightSurvivor> participants,
            out eRealm winningRealm)
        {
            winningRealm = default;

            eRealm side1Realm = (eRealm)fight.Side1Realm;
            eRealm side2Realm = (eRealm)fight.Side2Realm;
            if (!IsPlayableRealm(side1Realm) || !IsPlayableRealm(side2Realm) || side1Realm == side2Realm)
                return false;

            int side1Survivors = 0;
            int side2Survivors = 0;
            for (int i = 0; i < participants.Count; i++)
            {
                FairFightSurvivor participant = participants[i];
                if (participant.Realm == side1Realm)
                    side1Survivors++;
                else if (participant.Realm == side2Realm)
                    side2Survivors++;
            }

            if (side1Survivors == 0 && side2Survivors > 0)
            {
                if (fight.Side2Count >= fight.Side1Count)
                    return false;

                winningRealm = side2Realm;
                return true;
            }

            if (side2Survivors == 0 && side1Survivors > 0)
            {
                if (fight.Side1Count >= fight.Side2Count)
                    return false;

                winningRealm = side1Realm;
                return true;
            }

            // Both sides still had survivors (timeout/draw), or neither side survived.
            return false;
        }

        private static bool IsPlayableRealm(eRealm realm)
            => realm == eRealm.Albion || realm == eRealm.Midgard || realm == eRealm.Hibernia;

        private static FairFightPlayerEntry AddFairFightVictoryLocked(
            FairFightTrackingState tracking,
            eRealm realm,
            string playerName,
            DateTimeOffset expiresAt)
        {
            if (!IsPlayableRealm(realm) || string.IsNullOrWhiteSpace(playerName))
                return null;

            var key = new FairFightPlayerKey(realm, playerName);
            if (!tracking.PlayerMap.TryGetValue(key, out FairFightPlayerEntry entry))
            {
                entry = new FairFightPlayerEntry(realm, playerName);
                tracking.PlayerMap[key] = entry;
            }

            entry.Victories++;
            tracking.Expirations.Enqueue(
                new FairFightVictoryEvent(entry, expiresAt),
                expiresAt.UtcDateTime.Ticks);
            return entry;
        }

        private static void RebuildAllFairFightLeadersLocked(FairFightTrackingState tracking)
        {
            foreach (eRealm realm in PlayableRealms)
                RebuildFairFightLeaderLocked(tracking, realm);
        }

        private static void RebuildFairFightLeaderLocked(FairFightTrackingState tracking, eRealm realm)
        {
            FairFightPlayerEntry best = null;
            foreach (FairFightPlayerEntry candidate in tracking.PlayerMap.Values)
            {
                if (candidate.Realm != realm || candidate.Victories <= 0)
                    continue;

                if (best == null || IsFairFightEntryBetter(candidate, best))
                    best = candidate;
            }

            FairFightLeader oldLeader = tracking.Leaders[(int)realm];
            LeaderAppearance appearance = oldLeader != null
                && string.Equals(oldLeader.Name, best?.Name, StringComparison.OrdinalIgnoreCase)
                ? oldLeader.Appearance
                : null;

            tracking.Leaders[(int)realm] = best == null
                ? null
                : new FairFightLeader(best.Name, best.Victories, appearance);
        }

        public RealmSnapshot GetSnapshot(eRealm realm)
        {
            return Volatile.Read(ref _cachedSnapshots[(int)realm])
                ?? new RealmSnapshot(
                    Array.Empty<(string, long)>(),
                    Array.Empty<(string, int)>(),
                    Array.Empty<(string, int)>());
        }

        // Computes the current leaderboard snapshot from live accumulators.
        // Must only be called from a thread-pool thread (Task.Run) — not the game loop.
        private RealmSnapshot BuildSnapshot(eRealm realm)
        {
            var guildList = new List<(string Name, long Rp)>();
            foreach (Guild g in GuildMgr.GetGuilds())
                if (g.Realm == realm && g.CurrentWeekRps > 0) guildList.Add((g.Name, g.CurrentWeekRps));

            SoloTrackingState tracking = Volatile.Read(ref _soloTracking);
            var soloTopEntries = new List<SoloKillEntry>(SNAPSHOT_LIMIT);
            foreach (SoloKillEntry entry in tracking.PlayerSoloMap.Values)
            {
                if (entry.Realm != realm || entry.Kills <= 0)
                    continue;

                InsertSoloTopEntry(soloTopEntries, entry, SNAPSHOT_LIMIT);
            }

            var lwrpTop = new List<(string Name, long Rp)>(guildList);
            lwrpTop.Sort(static (left, right) =>
            {
                int scoreCompare = right.Rp.CompareTo(left.Rp);
                if (scoreCompare != 0)
                    return scoreCompare;

                return StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            });

            if (lwrpTop.Count > SNAPSHOT_LIMIT)
                lwrpTop.RemoveRange(SNAPSHOT_LIMIT, lwrpTop.Count - SNAPSHOT_LIMIT);

            var soloTop = new List<(string Name, int Kills)>(soloTopEntries.Count);
            foreach (SoloKillEntry entry in soloTopEntries)
                soloTop.Add((entry.Name, entry.Kills));

            var fairFightTop = new List<(string Name, int Victories)>(SNAPSHOT_LIMIT);
            lock (_fairFightTracking.SyncRoot)
            {
                var fairFightTopEntries = new List<FairFightPlayerEntry>(SNAPSHOT_LIMIT);
                foreach (FairFightPlayerEntry entry in _fairFightTracking.PlayerMap.Values)
                {
                    if (entry.Realm != realm || entry.Victories <= 0)
                        continue;

                    InsertFairFightTopEntry(fairFightTopEntries, entry, SNAPSHOT_LIMIT);
                }

                // Copy values while holding the lock; expiration can mutate entry.Victories
                // immediately after the lock is released.
                foreach (FairFightPlayerEntry entry in fairFightTopEntries)
                    fairFightTop.Add((entry.Name, entry.Victories));
            }

            return new RealmSnapshot(lwrpTop, soloTop, fairFightTop);
        }

        private static bool ShouldReplaceLeader(
            Dictionary<eRealm, DbCoreCharacter> leaderByRealm,
            eRealm realm,
            DbCoreCharacter candidate)
        {
            if (!leaderByRealm.TryGetValue(realm, out DbCoreCharacter currentLeader))
                return true;

            int nameCompare = StringComparer.OrdinalIgnoreCase.Compare(candidate.Name, currentLeader.Name);
            if (nameCompare != 0)
                return nameCompare < 0;

            return string.CompareOrdinal(candidate.ObjectId, currentLeader.ObjectId) < 0;
        }

        private static int CompareSoloEntries(in SoloKillEntry left, in SoloKillEntry right)
        {
            int killCompare = right.Kills.CompareTo(left.Kills);
            if (killCompare != 0)
                return killCompare;

            int nameCompare = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
            if (nameCompare != 0)
                return nameCompare;

            return 0;
        }

        private static void InsertSoloTopEntry(List<SoloKillEntry> topEntries, SoloKillEntry candidate, int limit)
        {
            int insertIndex = topEntries.Count;
            for (int i = 0; i < topEntries.Count; i++)
            {
                if (CompareSoloEntries(candidate, topEntries[i]) < 0)
                {
                    insertIndex = i;
                    break;
                }
            }

            if (insertIndex >= limit && topEntries.Count >= limit)
                return;

            if (insertIndex < topEntries.Count)
                topEntries.Insert(insertIndex, candidate);
            else if (topEntries.Count < limit)
                topEntries.Add(candidate);

            if (topEntries.Count > limit)
                topEntries.RemoveAt(limit);
        }

        private static bool IsFairFightEntryBetter(FairFightPlayerEntry candidate, FairFightPlayerEntry current)
        {
            if (candidate.Victories != current.Victories)
                return candidate.Victories > current.Victories;

            return StringComparer.OrdinalIgnoreCase.Compare(candidate.Name, current.Name) < 0;
        }

        private static bool IsFairFightEntryBetter(FairFightPlayerEntry candidate, FairFightLeader current)
        {
            if (candidate.Victories != current.Victories)
                return candidate.Victories > current.Victories;

            return StringComparer.OrdinalIgnoreCase.Compare(candidate.Name, current.Name) < 0;
        }

        private static void InsertFairFightTopEntry(
            List<FairFightPlayerEntry> topEntries,
            FairFightPlayerEntry candidate,
            int limit)
        {
            int insertIndex = topEntries.Count;
            for (int i = 0; i < topEntries.Count; i++)
            {
                if (IsFairFightEntryBetter(candidate, topEntries[i]))
                {
                    insertIndex = i;
                    break;
                }
            }

            if (insertIndex >= limit && topEntries.Count >= limit)
                return;

            if (insertIndex < topEntries.Count)
                topEntries.Insert(insertIndex, candidate);
            else if (topEntries.Count < limit)
                topEntries.Add(candidate);

            if (topEntries.Count > limit)
                topEntries.RemoveAt(limit);
        }

        public void TrackSoloKill(GamePlayer killer)
        {
            if (killer == null) return;
            if (killer.Level < MinimumTrackedLevel) return;

            eRealm realm = killer.Realm;
            if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) return;

            string id    = killer.InternalID;
            string name  = killer.Name;
            int    kills = killer.CurrentWeekSoloKills;

            SoloTrackingState tracking = Volatile.Read(ref _soloTracking);
            tracking.PlayerSoloMap[id] = new SoloKillEntry(realm, name, kills);

            if (TryAdvanceSoloLeaderKills(tracking, realm, kills))
            {
                int realmIndex = (int)realm;
                LeaderAppearance currentLeader = Volatile.Read(ref tracking.Leaders[realmIndex]);
                if (!string.Equals(currentLeader?.Name, name, StringComparison.Ordinal))
                {
                    // Only capture appearance when a new player takes #1 — the NPC should show
                    // how the leader looked when they first claimed the top spot, not on every kill.
                    LeaderAppearance candidate = CaptureAppearance(killer);
                    if (ReferenceEquals(Volatile.Read(ref _soloTracking), tracking) &&
                        Volatile.Read(ref tracking.LeaderKills[realmIndex]) == kills)
                        Volatile.Write(ref tracking.Leaders[realmIndex], candidate);
                }
            }

            if (!ReferenceEquals(Volatile.Read(ref _soloTracking), tracking))
                return;

            // Signal the timer — NPC appearance update happens on the next 10-minute tick.
            // On restart, HydrateFromDatabase reconstructs _soloLeader from DbInventoryItem
            // and calls ApplySoloLeaderAppearance immediately, so no per-kill DB save is needed.
            Interlocked.Exchange(ref _requiresSoloCheck[(int)realm], 1);
        }

        // Called from the fight finalization path. Every surviving participant on the
        // winning side receives one victory. This method only updates counters; live
        // inventory access is queued onto the game loop when a new leader appears.
        public void TrackFairFightVictory(eRealm realm, string playerName)
        {
            if (!IsPlayableRealm(realm) || string.IsNullOrWhiteSpace(playerName))
                return;

            DateTimeOffset now = DateTimeOffset.UtcNow;
            FairFightTrackingState tracking = _fairFightTracking;
            bool leaderChanged = false;

            lock (tracking.SyncRoot)
            {
                FairFightPlayerEntry entry = AddFairFightVictoryLocked(
                    tracking, realm, playerName, now.AddDays(FAIR_FIGHT_WINDOW_DAYS));
                if (entry == null)
                    return;

                int realmIndex = (int)realm;
                FairFightLeader currentLeader = tracking.Leaders[realmIndex];
                if (currentLeader == null || IsFairFightEntryBetter(entry, currentLeader))
                {
                    tracking.Leaders[realmIndex] = new FairFightLeader(entry.Name, entry.Victories, null);
                    leaderChanged = true;
                }
                else if (string.Equals(currentLeader.Name, entry.Name, StringComparison.OrdinalIgnoreCase))
                {
                    // Keep the already captured appearance while updating the live count.
                    tracking.Leaders[realmIndex] = new FairFightLeader(
                        currentLeader.Name, entry.Victories, currentLeader.Appearance);
                }
            }

            if (!leaderChanged)
                return;

            // Never read a live player's inventory from the timer worker. The callback is
            // also guarded by the current leader name, so a quick succession of victories
            // cannot apply an older candidate's appearance over the newer leader.
            GameLoopService.Instance.Post(static state =>
            {
                var (service, leaderRealm, leaderName) = state;
                service.CaptureOnlineFairFightLeader(leaderRealm, leaderName);
            }, (service: this, leaderRealm: realm, leaderName: playerName));
        }

        // Records the rolling leaderboard victory and the player's cumulative
        // Against the Odds progress.
        public void TrackFairFightVictory(GamePlayer player)
        {
            if (player == null || !IsPlayableRealm(player.Realm))
                return;

            TrackFairFightVictory(player.Realm, player.Name);
            player.AgainstOddsWins++;
            player.Achieve(AchievementUtils.AchievementNames.Against_Odds_Wins);
        }

        private void CaptureOnlineFairFightLeader(eRealm realm, string name)
        {
            FairFightLeader leader;
            lock (_fairFightTracking.SyncRoot)
                leader = _fairFightTracking.Leaders[(int)realm];

            if (leader == null || !string.Equals(leader.Name, name, StringComparison.OrdinalIgnoreCase)
                || leader.Appearance != null)
                return;

            GamePlayer player = ClientService.Instance.GetPlayerByExactName(name);
            if (player == null || player.Realm != realm || player.Inventory == null)
            {
                Interlocked.Exchange(ref _requiresFairFightCheck[(int)realm], 1);
                return;
            }

            LeaderAppearance appearance = CaptureAppearance(player);
            bool applied = false;
            lock (_fairFightTracking.SyncRoot)
            {
                FairFightLeader current = _fairFightTracking.Leaders[(int)realm];
                if (current != null && string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase)
                    && current.Appearance == null)
                {
                    _fairFightTracking.Leaders[(int)realm] = new FairFightLeader(
                        current.Name, current.Victories, appearance);
                    applied = true;
                }
            }

            if (applied)
                ApplyFairFightLeaderAppearance(realm);
        }

        private static List<eRealm> ExpireFairFightVictories(DateTimeOffset now)
        {
            var changedRealms = new List<eRealm>(3);
            FairFightTrackingState tracking = Instance._fairFightTracking;

            lock (tracking.SyncRoot)
            {
                while (tracking.Expirations.TryPeek(out FairFightVictoryEvent victory, out long _)
                    && victory.ExpiresAt <= now)
                {
                    tracking.Expirations.Dequeue();

                    FairFightPlayerEntry entry = victory.Player;
                    var key = new FairFightPlayerKey(entry.Realm, entry.Name);
                    if (!tracking.PlayerMap.TryGetValue(key, out FairFightPlayerEntry current)
                        || !ReferenceEquals(current, entry))
                        continue;

                    entry.Victories--;
                    if (entry.Victories <= 0)
                        tracking.PlayerMap.Remove(key);

                    bool alreadyMarked = false;
                    for (int i = 0; i < changedRealms.Count; i++)
                    {
                        if (changedRealms[i] == entry.Realm)
                        {
                            alreadyMarked = true;
                            break;
                        }
                    }

                    if (!alreadyMarked)
                        changedRealms.Add(entry.Realm);
                }

                for (int i = 0; i < changedRealms.Count; i++)
                {
                    eRealm realm = changedRealms[i];
                    FairFightLeader oldLeader = tracking.Leaders[(int)realm];
                    RebuildFairFightLeaderLocked(tracking, realm);
                    FairFightLeader newLeader = tracking.Leaders[(int)realm];

                    if (!FairFightLeadersDiffer(oldLeader, newLeader))
                        changedRealms.RemoveAt(i--);
                }
            }

            return changedRealms;
        }

        private static bool FairFightLeadersDiffer(FairFightLeader oldLeader, FairFightLeader newLeader)
        {
            if (oldLeader == null || newLeader == null)
                return oldLeader != newLeader;

            if (!string.Equals(oldLeader.Name, newLeader.Name, StringComparison.OrdinalIgnoreCase))
                return true;

            // A victory-count change does not change the NPC appearance.
            return false;
        }

        // Database-only appearance hydration. Live player inventories must only be read by
        // CaptureOnlineFairFightLeader, which is dispatched on the game loop.
        private static void LoadFairFightLeaderAppearances(IReadOnlyList<eRealm> realms)
        {
            var requests = new List<(eRealm Realm, string Name)>(realms.Count);
            var names = new List<string>(realms.Count);

            FairFightTrackingState tracking = Instance._fairFightTracking;
            foreach (eRealm realm in realms)
            {
                if (!IsPlayableRealm(realm))
                    continue;

                FairFightLeader leader;
                lock (tracking.SyncRoot)
                    leader = tracking.Leaders[(int)realm];

                if (leader == null || leader.Appearance != null)
                    continue;

                requests.Add((realm, leader.Name));
                names.Add(leader.Name);
            }

            if (requests.Count == 0)
                return;

            var characters = DOLDB<DbCoreCharacter>.SelectObjects(
                DB.Column(nameof(DbCoreCharacter.Name)).IsIn(names));
            if (characters == null || characters.Count == 0)
                return;

            var charactersByKey = new Dictionary<FairFightPlayerKey, DbCoreCharacter>();
            var ownerIds = new List<string>(requests.Count);
            foreach (DbCoreCharacter character in characters)
            {
                eRealm realm = (eRealm)character.Realm;
                if (!IsPlayableRealm(realm))
                    continue;

                var key = new FairFightPlayerKey(realm, character.Name);
                charactersByKey[key] = character;
                ownerIds.Add(character.ObjectId);
            }

            if (ownerIds.Count == 0)
                return;

            var allInvItems = DOLDB<DbInventoryItem>.SelectObjects(
                DB.Column(nameof(DbInventoryItem.OwnerID)).IsIn(ownerIds)
                  .And(DB.Column(nameof(DbInventoryItem.SlotPosition)).IsIn(AppearanceSlotInts)));

            var itemsByOwner = new Dictionary<string, Dictionary<int, DbInventoryItem>>(StringComparer.Ordinal);
            if (allInvItems != null)
            {
                foreach (DbInventoryItem item in allInvItems)
                {
                    if (!itemsByOwner.TryGetValue(item.OwnerID, out var ownerItems))
                    {
                        ownerItems = new Dictionary<int, DbInventoryItem>(AppearanceSlots.Length);
                        itemsByOwner[item.OwnerID] = ownerItems;
                    }

                    ownerItems[item.SlotPosition] = item;
                }
            }

            foreach ((eRealm realm, string name) request in requests)
            {
                var key = new FairFightPlayerKey(request.realm, request.name);
                if (!charactersByKey.TryGetValue(key, out DbCoreCharacter character))
                    continue;

                var pieces = new List<EquipPiece>(AppearanceSlots.Length);
                foreach (eInventorySlot slot in AppearanceSlots)
                {
                    if (itemsByOwner.TryGetValue(character.ObjectId, out var slotMap)
                        && slotMap.TryGetValue((int)slot, out DbInventoryItem item))
                        pieces.Add(new EquipPiece(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem));
                }

                bool female = character.Gender != 0;
                LeaderAppearance appearance = new(
                    character.Name,
                    NpcModelForRace(character.Race, female),
                    pieces);
                SetFairFightLeaderAppearance(request.realm, request.name, appearance);
            }
        }

        private static void SetFairFightLeaderAppearance(
            eRealm realm,
            string name,
            LeaderAppearance appearance)
        {
            FairFightTrackingState tracking = Instance._fairFightTracking;
            lock (tracking.SyncRoot)
            {
                FairFightLeader currentLeader = tracking.Leaders[(int)realm];
                if (currentLeader != null &&
                    string.Equals(currentLeader.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    tracking.Leaders[(int)realm] = new FairFightLeader(
                        currentLeader.Name,
                        currentLeader.Victories,
                        appearance);
                }
            }
        }

        private static bool TryAdvanceSoloLeaderKills(SoloTrackingState tracking, eRealm realm, int kills)
        {
            ref int currentLeaderKills = ref tracking.LeaderKills[(int)realm];
            while (true)
            {
                int current = Volatile.Read(ref currentLeaderKills);
                if (kills <= current)
                    return false;

                if (Interlocked.CompareExchange(ref currentLeaderKills, kills, current) == current)
                    return true;
            }
        }

        public string GetDebugInfo()
        {
            SoloTrackingState tracking = Volatile.Read(ref _soloTracking);
            var soloCopy = tracking.PlayerSoloMap.Values.ToList();
            var fairFightCopy = new List<(eRealm Realm, string Name, int Victories)>();
            lock (_fairFightTracking.SyncRoot)
            {
                foreach (FairFightPlayerEntry entry in _fairFightTracking.PlayerMap.Values)
                    fairFightCopy.Add((entry.Realm, entry.Name, entry.Victories));
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== AchievementGuardService — live accumulators ===");

            sb.AppendLine("Solo kills:");
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var entries = soloCopy
                    .Where(p => p.Realm == realm)
                    .OrderByDescending(p => p.Kills)
                    .ToList();
                sb.AppendLine($"  {realm}: {entries.Count} player(s) tracked");
                foreach (var p in entries.Take(5))
                    sb.AppendLine($"    {p.Name} — {p.Kills} kills");
            }

            sb.AppendLine("Against the Odds victories (rolling seven days):");
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var entries = fairFightCopy
                    .Where(p => p.Realm == realm && p.Victories > 0)
                    .OrderByDescending(p => p.Victories)
                    .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .ToList();
                sb.AppendLine($"  {realm}: {entries.Count} player(s) in top-5");
                foreach (var p in entries)
                    sb.AppendLine($"    {p.Name} — {p.Victories} victories");
            }

            sb.AppendLine("Guild LWRP:");
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var entries = GuildMgr.GetGuilds()
                    .Where(g => g.Realm == realm && g.CurrentWeekRps > 0)
                    .OrderByDescending(g => g.CurrentWeekRps)
                    .Take(3)
                    .ToList();
                sb.AppendLine($"  {realm}: {entries.Count} guild(s) in top-3");
                foreach (var g in entries)
                    sb.AppendLine($"    {g.Name} — {g.CurrentWeekRps:N0} RP");
            }

            return sb.ToString();
        }

        // called by each NPC on AddToWorld/RemoveFromWorld
        internal void RegisterLwrpNpc(AchievementGuardLWRP npc)   { lock (_npcListLock) _lwrpNpcs.Add(npc);    }
        internal void UnregisterLwrpNpc(AchievementGuardLWRP npc)  { lock (_npcListLock) _lwrpNpcs.Remove(npc); }
        internal void RegisterSoloNpc(AchievementGuardSolo npc)    { lock (_npcListLock) _soloNpcs.Add(npc);    }
        internal void UnregisterSoloNpc(AchievementGuardSolo npc)  { lock (_npcListLock) _soloNpcs.Remove(npc); }
        internal void RegisterFairFightNpc(AchievementGuardFairFight npc)
        {
            lock (_npcListLock)
                _fairFightNpcs.Add(npc);

            // NPCs can be added after script hydration. Apply an already hydrated leader
            // immediately instead of waiting for the next ten-minute monitor tick.
            bool hasLeader;
            bool hasAppearance;
            lock (_fairFightTracking.SyncRoot)
            {
                FairFightLeader leader = _fairFightTracking.Leaders[(int)npc.Realm];
                hasLeader = leader != null;
                hasAppearance = leader?.Appearance != null;
            }

            if (!hasLeader)
                npc.RestoreDefaultAppearance();
            else if (hasAppearance)
                ApplyFairFightLeaderAppearance(npc.Realm);
        }
        internal void UnregisterFairFightNpc(AchievementGuardFairFight npc)  { lock (_npcListLock) _fairFightNpcs.Remove(npc); }

        private AchievementGuardLWRP[] GetLwrpNpcs() { lock (_npcListLock) return _lwrpNpcs.ToArray(); }
        private AchievementGuardSolo[] GetSoloNpcs() { lock (_npcListLock) return _soloNpcs.ToArray(); }
        private AchievementGuardFairFight[] GetFairFightNpcs() { lock (_npcListLock) return _fairFightNpcs.ToArray(); }

        public void CommitWeek()
        {
            log.Info("AchievementGuardService: resetting week...");

            // Bump first — any timer scan in flight will see this and discard its stale data.
            Interlocked.Increment(ref _generation);

            // Interlocked/Volatile because TrackSoloKill can be called from different threads.
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                Interlocked.Exchange(ref _requiresSoloCheck[(int)realm], 0);
                Volatile.Write(ref _cachedSnapshots[(int)realm], null);
            }

            Volatile.Write(ref _soloTracking, new SoloTrackingState());

            // Clear LWRP NPC tags and emblems, then save.
            foreach (AchievementGuardLWRP npc in GetLwrpNpcs())
            {
                npc.GuildName = string.Empty;
                if (npc.Inventory == null) continue;
                var cloak  = npc.Inventory.GetItem(eInventorySlot.Cloak);
                var shield = npc.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                if (cloak  != null) cloak.Emblem  = 0;
                if (shield != null) shield.Emblem = 0;
                npc.UpdateNPCEquipmentAppearance();

                string tplId = npc.EquipmentTemplateID;
                if (tplId != null)
                {
                    var inv = npc.Inventory;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { inv.SaveIntoDatabase(tplId); npc.SaveIntoDatabase(); }
                        catch (Exception ex) { log.Error($"AchievementGuardLWRP reset persist failed: {ex}"); }
                    });
                }
            }

            // Reset solo NPC appearances.
            foreach (AchievementGuardSolo soloNpc in GetSoloNpcs())
                soloNpc.RestoreDefaultAppearance();

            log.Info("AchievementGuardService: week reset.");
        }

        // Called every Monday by RolloverSchedulerService.
        // Resets in-memory state then rolls the weekly DB columns forward.
        internal static void ResetWeeklyRps()
        {
            log.Info("AchievementGuardService: starting weekly RPS reset...");

            // CommitWeek must run on the game loop — it touches live NPCs.
            Instance.CommitWeek();

            // Zero online players and guilds in memory before the bulk DB UPDATE fires.
            foreach (GamePlayer p in ClientService.Instance.GetPlayers())
            {
                if (p.DBCharacter == null) continue;
                p.LastWeekRps                      = p.CurrentWeekRps;
                p.DBCharacter.LastWeekDeathsPvP    = p.DBCharacter.CurrentWeekDeathsPvP;
                p.CurrentWeekRps                   = 0;
                p.DBCharacter.CurrentWeekDeathsPvP = 0;
                p.CurrentWeekSoloKills             = 0;
            }

            foreach (Guild g in GuildMgr.GetGuilds())
                g.CurrentWeekRps = 0;

            // Single bulk UPDATE for all offline rows — no per-row restart window.
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // DOLCharacters = [DataTable(TableName="DOLCharacters")] on DbCoreCharacter.
                    bool ok = GameServer.Database.ExecuteNonQuery(
                        "UPDATE `DOLCharacters` SET " +
                        "LastWeekRps=CurrentWeekRps, " +
                        "LastWeekDeathsPvP=CurrentWeekDeathsPvP, " +
                        "CurrentWeekRps=0, " +
                        "CurrentWeekDeathsPvP=0, " +
                        "CurrentWeekSoloKills=0");

                    if (ok)
                        log.Info("AchievementGuardService: weekly DB reset complete.");
                    else
                        log.Warn("AchievementGuardService: weekly DB reset — ExecuteNonQuery returned false.");
                }
                catch (Exception ex)
                {
                    log.Error("AchievementGuardService: weekly reset failed", ex);
                }
            });
        }

        // Fires every 10 minutes. Scans GuildMgr (in-memory) for LWRP leader; drains solo and
        // Against the Odds dirty flags, and expires victories outside the rolling window.
        // Posts NPC changes back to the game loop.
        private void ScheduleLeaderCheck()
        {
            var soloRealms = new List<eRealm>(3);
            foreach (eRealm realm in PlayableRealms)
                if (Interlocked.Exchange(ref _requiresSoloCheck[(int)realm], 0) == 1) soloRealms.Add(realm);

            var fairFightRealms = ExpireFairFightVictories(DateTimeOffset.UtcNow);
            foreach (eRealm realm in PlayableRealms)
            {
                if (Interlocked.Exchange(ref _requiresFairFightCheck[(int)realm], 0) != 1)
                    continue;

                bool alreadyIncluded = false;
                for (int i = 0; i < fairFightRealms.Count; i++)
                {
                    if (fairFightRealms[i] == realm)
                    {
                        alreadyIncluded = true;
                        break;
                    }
                }

                if (!alreadyIncluded)
                    fairFightRealms.Add(realm);
            }

            // Snapshot the generation before going async — if a reset fires mid-scan we'll bail.
            int gen = Volatile.Read(ref _generation);
            SoloTrackingState tracking = Volatile.Read(ref _soloTracking);

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // LWRP: scan GuildMgr — fully in-memory, no DB call.
                    var lwrpUpdates = new List<(eRealm Realm, string GuildName, int Emblem)>(3);
                    foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    {
                        Guild best = null;
                        long bestRp = 0;
                        foreach (Guild g in GuildMgr.GetGuilds())
                        {
                            if (g.Realm != realm) continue;
                            long rp = g.CurrentWeekRps;
                            if (rp > bestRp) { bestRp = rp; best = g; }
                        }
                        if (best != null)
                            lwrpUpdates.Add((realm, best.Name, best.Emblem));
                    }

                    // Solo: leader is already cached — confirm one exists per dirty realm.
                    var soloRealmsToApply = new List<eRealm>(3);
                    foreach (eRealm realm in soloRealms)
                    {
                        LeaderAppearance leader = Volatile.Read(ref tracking.Leaders[(int)realm]);
                        if (leader != null) soloRealmsToApply.Add(realm);
                    }

                    // Appearance data is loaded only when an Against the Odds leader changes or
                    // expires, never from the gameplay path that records the victory.
                    LoadFairFightLeaderAppearances(fairFightRealms);

                    // Abort if CommitWeek ran while we were scanning — our data is stale.
                    if (Volatile.Read(ref _generation) != gen)
                    {
                        log.Info("AchievementGuardService: generation changed during leader check — discarding stale update.");
                        return;
                    }

                    // Back on the game loop — final generation check before touching live NPCs.
                    GameLoopService.Instance.Post(static state =>
                    {
                        var (inst, lwrp, solo, fairFight, capturedGen) = state;
                        if (Volatile.Read(ref inst._generation) != capturedGen) return;
                        foreach (var (realm, guildName, emblem) in lwrp)
                            inst.ApplyLwrpUpdate(realm, guildName, emblem);
                        foreach (eRealm realm in solo)
                            inst.ApplySoloLeaderAppearance(realm);
                        foreach (eRealm realm in fairFight)
                            inst.ApplyFairFightLeaderAppearance(realm);
                    }, (inst: this, lwrp: lwrpUpdates, solo: soloRealmsToApply, fairFight: fairFightRealms, capturedGen: gen));

                    // Rebuild snapshots for all realms (LWRP always; solo only if dirty).
                    if (Volatile.Read(ref _generation) == gen)
                    {
                        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                            Volatile.Write(ref _cachedSnapshots[(int)realm], BuildSnapshot(realm));
                    }
                }
                catch (Exception ex)
                {
                    foreach (eRealm realm in fairFightRealms)
                        Interlocked.Exchange(ref _requiresFairFightCheck[(int)realm], 1);
                    log.Error("AchievementGuardService: leader check failed", ex);
                }
                finally
                {
                    try { _leaderCheckTimer?.Change(LEADER_CHECK_MS, 0); }
                    catch (ObjectDisposedException) { }
                }
            });
        }

        // Game loop only. saveToDb=false at startup — NPC already has the right data from DB.
        private void ApplyLwrpUpdate(eRealm realm, string guildName, int emblem, bool saveToDb = true)
        {
            foreach (AchievementGuardLWRP npc in GetLwrpNpcs())
            {
                if (npc.Realm != realm || npc.Inventory == null) continue;

                npc.GuildName = guildName;

                var cloak  = npc.Inventory.GetItem(eInventorySlot.Cloak);
                var shield = npc.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                if (cloak  != null) cloak.Emblem  = emblem;
                if (shield != null) shield.Emblem = emblem;
                npc.UpdateNPCEquipmentAppearance();

                if (saveToDb)
                {
                    string tplId = npc.EquipmentTemplateID;
                    if (tplId != null)
                    {
                        var inv = npc.Inventory;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try { inv.SaveIntoDatabase(tplId); npc.SaveIntoDatabase(); }
                            catch (Exception ex) { log.Error($"AchievementGuardLWRP persist failed for {realm}: {ex}"); }
                        });
                    }
                }
            }
        }

        // Scans GuildMgr for the given realm and immediately applies the LWRP leader.
        // Called from HydrateFromDatabase at startup only — GuildMgr is loaded before scripts fire.
        private void ApplyLwrpLeaderForRealm(eRealm realm)
        {
            Guild leader = null;
            long leaderRp = 0;

            foreach (Guild g in GuildMgr.GetGuilds())
            {
                if (g.Realm != realm) continue;
                long rp = g.CurrentWeekRps;
                if (rp > leaderRp) { leaderRp = rp; leader = g; }
            }

            if (leader == null) return;
            ApplyLwrpUpdate(realm, leader.Name, leader.Emblem, saveToDb: false);
        }

        private void ApplySoloLeaderAppearance(eRealm realm)
        {
            SoloTrackingState tracking = Volatile.Read(ref _soloTracking);
            LeaderAppearance leader = Volatile.Read(ref tracking.Leaders[(int)realm]);

            if (leader == null) return;

            foreach (AchievementGuardSolo npc in GetSoloNpcs())
            {
                if (npc.Realm != realm) continue;

                npc.GuildName = leader.Name;
                npc.Model     = leader.Model;

                var tpl = new GameNpcInventoryTemplate();
                foreach (var piece in leader.Equipment)
                    tpl.AddNPCEquipment(piece.Slot, piece.Model, piece.Color, piece.Effect, piece.Extension, piece.Emblem);
                npc.Inventory = tpl.CloseTemplate();
                npc.InitializeActiveWeaponFromInventory();
                npc.UpdateNPCEquipmentAppearance();

                if (npc.EquipmentTemplateID != null)
                {
                    string tplId = npc.EquipmentTemplateID;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { tpl.SaveIntoDatabase(tplId); npc.SaveIntoDatabase(); }
                        catch (Exception ex)
                        {
                            log.Error($"AchievementGuardService.ApplySoloLeaderAppearance save failed for {realm}: {ex}");
                        }
                    });
                }
            }

            log.Info($"AchievementGuardService: Solo NPC appearance updated for {realm} — leader: {leader.Name}");
        }

        private void ApplyFairFightLeaderAppearance(eRealm realm)
        {
            // Against the Odds appearance is derived from the rolling leaderboard and rebuilt on
            // startup. Keep this game-loop update in memory; persisting live NPC state from
            // worker tasks would race with later leader changes.
            FairFightLeader leader;
            lock (_fairFightTracking.SyncRoot)
                leader = _fairFightTracking.Leaders[(int)realm];

            foreach (AchievementGuardFairFight npc in GetFairFightNpcs())
            {
                if (npc.Realm != realm)
                    continue;

                if (leader == null || leader.Appearance == null)
                {
                    npc.RestoreDefaultAppearance();
                    continue;
                }

                npc.GuildName = leader.Name;
                npc.Model     = leader.Appearance.Model;

                var tpl = new GameNpcInventoryTemplate();
                foreach (EquipPiece piece in leader.Appearance.Equipment)
                    tpl.AddNPCEquipment(piece.Slot, piece.Model, piece.Color, piece.Effect, piece.Extension, piece.Emblem);
                npc.Inventory = tpl.CloseTemplate();
                npc.InitializeActiveWeaponFromInventory();
                npc.UpdateNPCEquipmentAppearance();
            }

            if (leader != null && leader.Appearance != null)
                log.Info($"AchievementGuardService: Against the Odds NPC appearance updated for {realm} — leader: {leader.Name}, victories: {leader.Victories}");
        }


    }
}
