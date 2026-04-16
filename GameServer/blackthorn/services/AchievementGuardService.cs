using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS;

namespace Blackthorn.GS
{
    // Tracks weekly leaderboard data for the Achievement Guard NPCs.
    // Guild LWRP is accumulated from GainedRealmPoints events; solo kills come from TrackSoloKill().
    // CommitWeek() is called by WeeklyRpsResetService every Monday at 6am.
    public sealed class AchievementGuardService
    {
        private static readonly DOL.Logging.Logger log =
            DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public sealed record RealmSnapshot(
            IReadOnlyList<(string Name, long Score)>  LwrpTop,
            IReadOnlyList<(string Name, int Kills)>   SoloTop
        );

        public static AchievementGuardService Instance { get; } = new();

        // realm → guildId → (accumulated RP this week, guild name, emblem)
        private readonly Dictionary<eRealm, Dictionary<string, (long Rp, string Name, int Emblem)>> _weeklyGuildRps
            = new()
            {
                [eRealm.Albion]   = new(),
                [eRealm.Midgard]  = new(),
                [eRealm.Hibernia] = new(),
            };

        // per-player solo kill totals this week, keyed by InternalID
        private readonly Dictionary<string, (eRealm Realm, string Name, int Kills)> _playerSoloMap = new();

        // current #1 guild per realm
        private readonly Dictionary<eRealm, string> _topGuildId = new()
        {
            [eRealm.Albion]   = string.Empty,
            [eRealm.Midgard]  = string.Empty,
            [eRealm.Hibernia] = string.Empty,
        };

        // cached RP total for the #1 guild — avoids a scan on every RP event
        private readonly Dictionary<eRealm, long> _topGuildRp = new()
        {
            [eRealm.Albion]   = 0,
            [eRealm.Midgard]  = 0,
            [eRealm.Hibernia] = 0,
        };

        // cached kill count for the current solo leader
        private readonly Dictionary<eRealm, int> _soloLeaderKills = new()
        {
            [eRealm.Albion]   = 0,
            [eRealm.Midgard]  = 0,
            [eRealm.Hibernia] = 0,
        };

        // cached appearance snapshot of the current solo leader
        private readonly Dictionary<eRealm, LeaderAppearance?> _soloLeader = new()
        {
            [eRealm.Albion]   = null,
            [eRealm.Midgard]  = null,
            [eRealm.Hibernia] = null,
        };

        private readonly object _trackLock = new();

        // cached NPC refs so we don't scan all world objects on every RP event
        private readonly object _npcListLock = new();
        private readonly List<AchievementGuardLWRP> _lwrpNpcs = new(6);
        private readonly List<AchievementGuardSolo> _soloNpcs = new(6);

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

        private static LeaderAppearance CaptureAppearance(GamePlayer player)
        {
            // player model IDs don't work on NPCs, map the race to its NPC model instead
            bool female = player.Gender == eGender.Female;
            ushort npcModel = (ushort)((eRace)player.Race switch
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

            var pieces = new List<EquipPiece>(AppearanceSlots.Length);
            foreach (var slot in AppearanceSlots)
            {
                var item = player.Inventory.GetItem(slot);
                if (item != null)
                    pieces.Add(new EquipPiece(slot, item.Model, item.Color, item.Effect, item.Extension, item.Emblem));
            }
            return new LeaderAppearance(player.Name, npcModel, pieces);
        }

        public void HydrateFromPlayer(GamePlayer player)
        {
            if (player == null) return;
            int kills = player.CurrentWeekSoloKills;
            if (kills <= 0) return;

            eRealm realm = player.Realm;
            if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) return;

            string id = player.InternalID;
            bool becameLeader = false;

            // read inventory before taking the lock
            LeaderAppearance candidate = CaptureAppearance(player);

            lock (_trackLock)
            {
                // skip if we already have a fresher count from this session
                if (_playerSoloMap.TryGetValue(id, out var existing) && existing.Kills >= kills)
                    return;

                _playerSoloMap[id] = (realm, player.Name, kills);

                // >= allows re-logging leader to refresh their appearance.
                if (kills >= _soloLeaderKills[realm])
                {
                    _soloLeaderKills[realm] = kills;
                    _soloLeader[realm] = candidate;
                    becameLeader = true;
                }
            }

            if (becameLeader)
                ApplySoloLeaderAppearance(realm);
        }

        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.AddHandler(GamePlayerEvent.GainedRealmPoints,
                new DOLEventHandler(Instance.OnPlayerGainedRPs));

            // populate leaderboards from DB so NPCs aren't empty after a restart
            HydrateFromDatabase();
        }

        [ScriptUnloadedEvent]
        public static void OnScriptUnloaded(DOLEvent e, object sender, EventArgs args)
        {
            GameEventMgr.RemoveHandler(GamePlayerEvent.GainedRealmPoints,
                new DOLEventHandler(Instance.OnPlayerGainedRPs));
        }

        private static void HydrateFromDatabase()
        {
            try
            {
                // top 25 at DB level, we only need the leaderboard
                var soloChars = DOLDB<DbCoreCharacter>.SelectObjects(
                    DB.Column("CurrentWeekSoloKills").IsGreaterThan(0)
                      .OrderBy(DB.Column("CurrentWeekSoloKills"), descending: true, limit: 25));

                lock (Instance._trackLock)
                {
                    foreach (var c in soloChars)
                    {
                        eRealm realm = (eRealm)c.Realm;
                        if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) continue;

                        int kills = c.CurrentWeekSoloKills;
                        Instance._playerSoloMap[c.ObjectId] = (realm, c.Name, kills);

                        if (kills > Instance._soloLeaderKills[realm])
                            Instance._soloLeaderKills[realm] = kills;
                    }
                }

                // guild LWRP — skip unguilded chars at DB level
                var rpChars = DOLDB<DbCoreCharacter>.SelectObjects(
                    DB.Column("CurrentWeekRps").IsGreaterThan(0L)
                      .And(DB.Column("GuildID").IsNotNull())
                      .And(DB.Column("GuildID").IsNotEqualTo(string.Empty)));

                // sum per guild before taking the lock
                var guildRpSums = new Dictionary<string, long>();
                foreach (var c in rpChars)
                {
                    guildRpSums.TryGetValue(c.GuildID, out long existing);
                    guildRpSums[c.GuildID] = existing + c.CurrentWeekRps;
                }

                lock (Instance._trackLock)
                {
                    foreach (var kv in guildRpSums)
                    {
                        Guild guild = GuildMgr.GetGuildByGuildID(kv.Key);
                        if (guild == null) continue;

                        eRealm realm = guild.Realm;
                        if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) continue;

                        long rp = kv.Value;
                        Instance._weeklyGuildRps[realm][kv.Key] = (rp, guild.Name, guild.Emblem);

                        if (rp > Instance._topGuildRp[realm])
                        {
                            Instance._topGuildRp[realm] = rp;
                            Instance._topGuildId[realm]  = kv.Key;
                        }
                    }
                }

                log.Info($"AchievementGuardService: DB hydration complete — " +
                         $"{soloChars.Count} solo char(s), {guildRpSums.Count} guild(s) loaded.");
            }
            catch (Exception ex)
            {
                log.Error($"AchievementGuardService: DB hydration failed: {ex}");
            }
        }

        public RealmSnapshot GetSnapshot(eRealm realm)
        {
            // copy under lock, sort outside
            List<(string Name, long Rp)> guildCopy;
            List<(eRealm Realm, string Name, int Kills)> soloCopy;

            lock (_trackLock)
            {
                var guildMap = _weeklyGuildRps[realm];
                guildCopy = new List<(string, long)>(guildMap.Count);
                foreach (var kv in guildMap)
                    guildCopy.Add((kv.Value.Name, kv.Value.Rp));

                soloCopy = new List<(eRealm, string, int)>(_playerSoloMap.Count);
                foreach (var p in _playerSoloMap.Values)
                    if (p.Realm == realm) soloCopy.Add(p);
            }

            var lwrpTop = guildCopy
                .OrderByDescending(g => g.Rp)
                .Take(10)
                .ToList();

            var soloTop = soloCopy
                .OrderByDescending(p => p.Kills)
                .Take(10)
                .Select(p => (p.Name, p.Kills))
                .ToList();

            return new RealmSnapshot(lwrpTop, soloTop);
        }

        public void TrackSoloKill(GamePlayer killer)
        {
            if (killer == null) return;

            eRealm realm = killer.Realm;
            if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) return;

            string id    = killer.InternalID;
            string name  = killer.Name;
            int    kills = killer.CurrentWeekSoloKills;

            // capture before taking the lock
            LeaderAppearance candidate = CaptureAppearance(killer);

            bool becameLeader = false;
            lock (_trackLock)
            {
                _playerSoloMap[id] = (realm, name, kills);

                if (kills > _soloLeaderKills[realm])
                {
                    _soloLeaderKills[realm] = kills;
                    // Only update NPC if a DIFFERENT player is now #1.
                    if (_soloLeader[realm]?.Name != name)
                    {
                        _soloLeader[realm] = candidate;
                        becameLeader = true;
                    }
                }
            }

            if (becameLeader)
                ApplySoloLeaderAppearance(realm);
        }

        public string GetDebugInfo()
        {
            // copy under lock, format outside
            List<(eRealm Realm, string Name, int Kills)> soloCopy;
            List<(eRealm Realm, string GuildName, long Rp)> guildCopy;

            lock (_trackLock)
            {
                soloCopy = new List<(eRealm, string, int)>(_playerSoloMap.Count);
                foreach (var p in _playerSoloMap.Values)
                    soloCopy.Add(p);

                guildCopy = new List<(eRealm, string, long)>();
                foreach (var realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
                    foreach (var kv in _weeklyGuildRps[realm].Values)
                        guildCopy.Add((realm, kv.Name, kv.Rp));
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

            sb.AppendLine("Guild LWRP:");
            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var entries = guildCopy
                    .Where(g => g.Realm == realm)
                    .OrderByDescending(g => g.Rp)
                    .Take(3)
                    .ToList();
                sb.AppendLine($"  {realm}: {entries.Count} guild(s) in top-3");
                foreach (var g in entries)
                    sb.AppendLine($"    {g.GuildName} — {g.Rp:N0} RP");
            }

            return sb.ToString();
        }

        // called by each NPC on AddToWorld/RemoveFromWorld
        internal void RegisterLwrpNpc(AchievementGuardLWRP npc)  { lock (_npcListLock) _lwrpNpcs.Add(npc);    }
        internal void UnregisterLwrpNpc(AchievementGuardLWRP npc) { lock (_npcListLock) _lwrpNpcs.Remove(npc); }
        internal void RegisterSoloNpc(AchievementGuardSolo npc)   { lock (_npcListLock) _soloNpcs.Add(npc);    }
        internal void UnregisterSoloNpc(AchievementGuardSolo npc) { lock (_npcListLock) _soloNpcs.Remove(npc); }

        private AchievementGuardLWRP[] GetLwrpNpcs() { lock (_npcListLock) return _lwrpNpcs.ToArray(); }
        private AchievementGuardSolo[] GetSoloNpcs() { lock (_npcListLock) return _soloNpcs.ToArray(); }

        public void CommitWeek()
        {
            log.Info("AchievementGuardService: resetting week...");

            lock (_trackLock)
            {
                foreach (var map in _weeklyGuildRps.Values)
                    map.Clear();
                _playerSoloMap.Clear();
                _soloLeader[eRealm.Albion]       = null;
                _soloLeader[eRealm.Midgard]      = null;
                _soloLeader[eRealm.Hibernia]     = null;
                _soloLeaderKills[eRealm.Albion]   = 0;
                _soloLeaderKills[eRealm.Midgard]  = 0;
                _soloLeaderKills[eRealm.Hibernia] = 0;
                _topGuildId[eRealm.Albion]       = string.Empty;
                _topGuildId[eRealm.Midgard]      = string.Empty;
                _topGuildId[eRealm.Hibernia]     = string.Empty;
                _topGuildRp[eRealm.Albion]       = 0;
                _topGuildRp[eRealm.Midgard]      = 0;
                _topGuildRp[eRealm.Hibernia]     = 0;
            }

            // Clear LWRP NPC tags and emblems.
            foreach (AchievementGuardLWRP npc in GetLwrpNpcs())
            {
                npc.GuildName = string.Empty;
                if (npc.Inventory == null) continue;
                var cloak  = npc.Inventory.GetItem(eInventorySlot.Cloak);
                var shield = npc.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                if (cloak  != null) cloak.Emblem  = 0;
                if (shield != null) shield.Emblem = 0;
                npc.UpdateNPCEquipmentAppearance();

                // save to DB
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

            // reset solo NPC appearances
            foreach (AchievementGuardSolo soloNpc in GetSoloNpcs())
                soloNpc.RestoreDefaultAppearance();

            log.Info("AchievementGuardService: week reset.");
        }

        private void ApplySoloLeaderAppearance(eRealm realm)
        {
            LeaderAppearance? leader;
            lock (_trackLock)
                leader = _soloLeader[realm];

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

                // save to DB async
                if (npc.EquipmentTemplateID != null)
                {
                    string tplId = npc.EquipmentTemplateID;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            tpl.SaveIntoDatabase(tplId);
                            npc.SaveIntoDatabase();
                        }
                        catch (Exception ex)
                        {
                            log.Error($"AchievementGuardService.ApplySoloLeaderAppearance save failed for {realm}: {ex}");
                        }
                    });
                }
            }

            log.Info($"AchievementGuardService: Solo NPC appearance updated for {realm} — leader: {leader.Name}");
        }

        private void OnPlayerGainedRPs(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is not GamePlayer player) return;
            if (args is not GainedRealmPointsEventArgs rpArgs || rpArgs.RealmPoints <= 0) return;

            eRealm realm = player.Realm;
            if (realm != eRealm.Albion && realm != eRealm.Midgard && realm != eRealm.Hibernia) return;

            string guildId = player.GuildID;
            if (string.IsNullOrEmpty(guildId)) return; // unguilded — skip for LWRP

            // read before taking the lock
            string guildName = player.Guild?.Name ?? string.Empty;
            int    emblem    = player.Guild?.Emblem ?? 0;

            string topGuildName = string.Empty;
            int    topEmblem    = 0;
            bool   guildChanged;
            lock (_trackLock)
            {
                var map = _weeklyGuildRps[realm];
                long newRp = map.TryGetValue(guildId, out var entry)
                    ? entry.Rp + rpArgs.RealmPoints
                    : rpArgs.RealmPoints;
                map[guildId] = (newRp, guildName, emblem);

                if (guildId == _topGuildId[realm])
                {
                    // still the leader, just keep the total up to date
                    _topGuildRp[realm] = newRp;
                    guildChanged = false;
                }
                else if (newRp > _topGuildRp[realm])
                {
                    // new leader
                    _topGuildId[realm] = guildId;
                    _topGuildRp[realm] = newRp;
                    topGuildName = guildName;
                    topEmblem    = emblem;
                    guildChanged = true;
                }
                else
                {
                    guildChanged = false;
                }
            }

            if (!guildChanged) return;

            // update LWRP NPCs with the new guild name and emblem
            foreach (AchievementGuardLWRP npc in GetLwrpNpcs())
            {
                if (npc.Realm != realm || npc.Inventory == null) continue;

                npc.GuildName = topGuildName;

                var cloak  = npc.Inventory.GetItem(eInventorySlot.Cloak);
                var shield = npc.Inventory.GetItem(eInventorySlot.LeftHandWeapon);
                if (cloak  != null) cloak.Emblem  = topEmblem;
                if (shield != null) shield.Emblem = topEmblem;
                npc.UpdateNPCEquipmentAppearance();

                // save to DB
                string tplId = npc.EquipmentTemplateID;
                if (tplId != null)
                {
                    var inv = npc.Inventory;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            inv.SaveIntoDatabase(tplId);
                            npc.SaveIntoDatabase();
                        }
                        catch (Exception ex)
                        {
                            log.Error($"AchievementGuardLWRP persist failed for {realm}: {ex}");
                        }
                    });
                }
            }
        }

    }
}
