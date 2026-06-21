using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GS
{
    // Runs the weekly leaderboard for both Achievement Guard NPC types.
    // LWRP: guild.CurrentWeekRps is maintained live by GamePlayer — GuildMgr.GetGuilds() is the source of truth.
    // Solo: per-player kill counts are cached in _playerSoloMap; a dirty flag drives the 10-min tick.
    // Weekly reset fires every Monday via RolloverSchedulerService.
    public sealed class AchievementGuardService
    {
        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public sealed record RealmSnapshot(
            IReadOnlyList<(string Name, long Score)>  LwrpTop,
            IReadOnlyList<(string Name, int Kills)>   SoloTop
        );

        public static AchievementGuardService Instance { get; } = new();

        // Per-realm dirty flag for solo kills — set to 1 on kill, cleared by the timer.
        private readonly int[] _requiresSoloCheck  = new int[4]; // indexed by (int)eRealm

        // Interact window data — rebuilt in background every 10 min, swapped in atomically.
        private readonly RealmSnapshot?[] _cachedSnapshots = new RealmSnapshot[4]; // indexed by (int)eRealm

        private volatile System.Threading.Timer _leaderCheckTimer;
        private const int LEADER_CHECK_MS = 10 * 60 * 1000; // 10 minutes
        private const int SNAPSHOT_LIMIT = 10;

        private readonly record struct SoloKillEntry(eRealm Realm, string Name, int Kills);

        private sealed class SoloTrackingState
        {
            // per-player solo kill totals this week, keyed by InternalID
            internal readonly ConcurrentDictionary<string, SoloKillEntry> PlayerSoloMap = new();

            // cached kill count and appearance for the current solo leader, per realm
            internal readonly int[] LeaderKills = new int[4]; // indexed by (int)eRealm
            internal readonly LeaderAppearance?[] Leaders = new LeaderAppearance[4]; // indexed by (int)eRealm
        }

        private SoloTrackingState _soloTracking = new();

        // cached NPC refs so we don't scan all world objects on every leader check
        private readonly Lock _npcListLock = new();
        private readonly List<AchievementGuardLWRP> _lwrpNpcs = new(6);
        private readonly List<AchievementGuardSolo> _soloNpcs = new(6);

        // Bumped on every weekly reset so timer tasks mid-scan can detect stale data and bail.
        private int _generation;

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
            // Every 10 minutes: drain dirty flags and push leader changes to NPCs.
            Instance._leaderCheckTimer = new System.Threading.Timer(
                static _ => Instance.ScheduleLeaderCheck(),
                null, LEADER_CHECK_MS, 0);

            // Reset weekly RPS/kill stats every Monday via RolloverSchedulerService.
            RolloverSchedulerService.Instance.Subscribe(
                RolloverSchedulerService.IntervalKey.Weekly,
                ResetWeeklyRps);

            // Populate leaderboards from DB so NPCs aren't empty after a restart.
            HydrateFromDatabase();
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            var t = Instance._leaderCheckTimer;
            Instance._leaderCheckTimer = null;
            t?.Dispose();
        }

        private static void HydrateFromDatabase()
        {
            try
            {
                // Load every character with weekly solo kills so a restart cannot truncate a
                // realm leaderboard based on a global cross-realm LIMIT.
                var soloChars = DOLDB<DbCoreCharacter>.SelectObjects(
                    DB.Column("CurrentWeekSoloKills").IsGreaterThan(0));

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
                    var appearanceSlotInts = AppearanceSlots.Select(s => (int)s).ToArray();

                    var allInvItems = DOLDB<DbInventoryItem>.SelectObjects(
                        DB.Column("OwnerID").IsIn(leaderIds)
                          .And(DB.Column("SlotPosition").IsIn(appearanceSlotInts)));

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

                // Build initial snapshots so the interact window is populated from the first click.
                foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    Volatile.Write(ref Instance._cachedSnapshots[(int)realm], Instance.BuildSnapshot(realm));

                log.Info($"AchievementGuardService: DB hydration complete — {soloChars.Count} solo char(s) loaded.");
            }
            catch (Exception ex)
            {
                log.Error($"AchievementGuardService: DB hydration failed: {ex}");
            }
        }

        public RealmSnapshot GetSnapshot(eRealm realm)
        {
            return Volatile.Read(ref _cachedSnapshots[(int)realm])
                ?? new RealmSnapshot(Array.Empty<(string, long)>(), Array.Empty<(string, int)>());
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

            return new RealmSnapshot(lwrpTop, soloTop);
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

        public void TrackSoloKill(GamePlayer killer)
        {
            if (killer == null) return;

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
                LeaderAppearance? currentLeader = Volatile.Read(ref tracking.Leaders[realmIndex]);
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

        private AchievementGuardLWRP[] GetLwrpNpcs() { lock (_npcListLock) return _lwrpNpcs.ToArray(); }
        private AchievementGuardSolo[] GetSoloNpcs() { lock (_npcListLock) return _soloNpcs.ToArray(); }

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

        // Fires every 10 minutes. Scans GuildMgr (in-memory) for LWRP leader; drains solo dirty flags.
        // Posts NPC changes back to the game loop.
        private void ScheduleLeaderCheck()
        {
            var soloRealms = new List<eRealm>(3);
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                if (Interlocked.Exchange(ref _requiresSoloCheck[(int)realm], 0) == 1) soloRealms.Add(realm);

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
                        LeaderAppearance? leader = Volatile.Read(ref tracking.Leaders[(int)realm]);
                        if (leader != null) soloRealmsToApply.Add(realm);
                    }

                    // Abort if CommitWeek ran while we were scanning — our data is stale.
                    if (Volatile.Read(ref _generation) != gen)
                    {
                        log.Info("AchievementGuardService: generation changed during leader check — discarding stale update.");
                        return;
                    }

                    // Back on the game loop — final generation check before touching live NPCs.
                    GameLoopService.Instance.Post(static state =>
                    {
                        var (inst, lwrp, solo, capturedGen) = state;
                        if (Volatile.Read(ref inst._generation) != capturedGen) return;
                        foreach (var (realm, guildName, emblem) in lwrp)
                            inst.ApplyLwrpUpdate(realm, guildName, emblem);
                        foreach (eRealm realm in solo)
                            inst.ApplySoloLeaderAppearance(realm);
                    }, (inst: this, lwrp: lwrpUpdates, solo: soloRealmsToApply, capturedGen: gen));

                    // Rebuild snapshots for all realms (LWRP always; solo only if dirty).
                    if (Volatile.Read(ref _generation) == gen)
                    {
                        foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                            Volatile.Write(ref _cachedSnapshots[(int)realm], BuildSnapshot(realm));
                    }
                }
                catch (Exception ex)
                {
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
            LeaderAppearance? leader = Volatile.Read(ref tracking.Leaders[(int)realm]);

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


    }
}
