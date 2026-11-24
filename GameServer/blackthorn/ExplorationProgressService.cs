using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class ExplorationProgressService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const string MobExaminedType = "mobexamine";
        public const string NpcSeenType = "npcnear";
        public const string NamedTomeType = "namedzonetome";
        public const string NamedKillType = "namedkill";
        public const string ZoneTomeType = "zonetome";
        private const string ZoneTomeKeyPrefix = "zonedb_";
        private const ushort ThidrankiRegionId = OldThidranki.RegionId;
        private const string AlbionFallbackRedeemerId = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
        private const string MidgardFallbackRedeemerId = "6d2f9921-babf-47b4-958d-a7665f1c745d";
        private const string HiberniaFallbackRedeemerId = "83399ca6-2b90-47e0-aceb-cf271c450cab";

        private static readonly object TomeRedeemerCacheLock = new();
        private static readonly Dictionary<(ushort ZoneId, eRealm Realm, bool PreferRealmFallback), GameNPC> TomeRedeemerByZoneIdAndRealm = new();
        private static readonly NamedRosterEntry[] EmptyRoster = [];
        private static Dictionary<ushort, NamedRosterEntry[]> _namedRosterByZoneId = new();
        private static long _namedRosterVersion = 1;

        public static long NamedRosterVersion => Volatile.Read(ref _namedRosterVersion);

        public sealed class NamedRosterEntry
        {
            public string Name { get; set; }
            public string InternalID { get; set; }
            public string KillExploreKey { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int Z { get; set; }
            public ushort RegionId { get; set; }
            public ushort Heading { get; set; }

            /// <summary>
            /// The live NPC for this spawn, or null while it is dead or not yet placed. Resolved on
            /// demand so a roster entry never pins a stale GameNPC across a respawn.
            /// </summary>
            public GameNPC Npc => NpcMgr.GetNPCByInternalID(InternalID);
        }

        public sealed class TomeRedeemerInfo
        {
            public string objectId { get; set; }
            public string name { get; set; }
            public ushort zoneId { get; set; }
            public string zoneName { get; set; }
            public int x { get; set; }
            public int y { get; set; }
            public int z { get; set; }
        }

        public sealed class NamedTomeStatus
        {
            public string status { get; set; }
            public string tomeName { get; set; }
            public int current { get; set; }
            public int max { get; set; }
            public TomeRedeemerInfo redeemer { get; set; }
        }

        public static string GetMobExaminedKey(GameNPC npc) => npc == null ? null : $"mobexamine_{npc.InternalID}";
        public static string GetNpcSeenKey(GameObject npc) => npc == null ? null : $"npcnear_{npc.InternalID}";
        public static string GetNamedTomeKey(ushort zoneId) => $"namedzonetome_{zoneId}";
        public static string GetZoneTomeKey(ushort zoneId) => ZoneTomeKeyPrefix + zoneId;

        /// <summary>
        /// Whether a zone has drops worth a tome. New Frontiers cannot be reached, and Thidranki's
        /// mobs drop nothing the item database locks behind one.
        /// </summary>
        public static bool IsTomeZone(Zone zone)
        {
            return zone?.ZoneRegion != null
                && zone.ZoneRegion.ID is not (Keeps.DefaultKeepManager.DEFAULT_FRONTIERS_REGION or ThidrankiRegionId);
        }

        public static bool TryParseZoneTomeKey(string key, out ushort zoneId)
        {
            zoneId = 0;
            return key != null
                && key.StartsWith(ZoneTomeKeyPrefix, StringComparison.Ordinal)
                && ushort.TryParse(key.AsSpan(start: ZoneTomeKeyPrefix.Length), out zoneId);
        }

        public static bool HasZoneTome(BTPlayer player, ushort zoneId) => HasExplored(player: player, key: GetZoneTomeKey(zoneId: zoneId));

        public static HashSet<ushort> GetUnlockedZoneTomeIds(BTPlayer player)
        {
            HashSet<string> exploreList = player?.ExploreList;
            if (exploreList == null)
            {
                return new HashSet<ushort>();
            }

            lock (exploreList)
            {
                return GetUnlockedZoneTomeIds(exploredKeys: exploreList);
            }
        }

        public static HashSet<ushort> GetUnlockedZoneTomeIds(IEnumerable<string> exploredKeys)
        {
            var zoneIds = new HashSet<ushort>();
            if (exploredKeys == null)
            {
                return zoneIds;
            }

            foreach (string key in exploredKeys)
            {
                if (TryParseZoneTomeKey(key: key, zoneId: out ushort zoneId))
                {
                    zoneIds.Add(zoneId);
                }
            }

            return zoneIds;
        }

        /// <summary>
        /// Whether any of these monster sources is known to the player: its zone's tome (which reveals every
        /// drop of that zone) or its species dug up for the bestiary (which reveals that monster's drops only).
        /// </summary>
        public static bool HasUnlockedDrop(IReadOnlyList<MobThatDropItem> drops, IReadOnlySet<ushort> unlockedZoneIds,
            IReadOnlySet<string> discoveredSpecies = null)
        {
            if (drops == null)
            {
                return false;
            }

            for (int i = 0; i < drops.Count; i++)
            {
                if (IsKnownDrop(drops[i], unlockedZoneIds, discoveredSpecies))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsKnownDrop(MobThatDropItem drop, IReadOnlySet<ushort> unlockedZoneIds, IReadOnlySet<string> discoveredSpecies) =>
            drop != null
            && ((unlockedZoneIds != null && unlockedZoneIds.Contains(drop.ZoneID))
                || (discoveredSpecies != null && drop.Name != null && discoveredSpecies.Contains(drop.Name.Trim())));

        /// <summary>The species this character has dug up, for item database unlocks.</summary>
        public static HashSet<string> GetDiscoveredSpecies(GamePlayer player) =>
            DOL.GS.Services.Bestiary.CanDiscover(player)
                ? new HashSet<string>(DOL.GS.Services.Bestiary.GetDiscoveries(player.DBCharacter), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string GetNamedKillKey(ushort zoneId, string name) => string.IsNullOrWhiteSpace(name) ? null : $"namedkill_{zoneId}_{name.Trim().ToLowerInvariant()}";

        public static bool HasExplored(BTPlayer player, string key)
        {
            return player != null && !string.IsNullOrWhiteSpace(key) && player.ExploreList?.Contains(key) == true;
        }

        internal static bool HasAnyExplored(BTPlayer player, IReadOnlyList<string> keys)
        {
            if (player?.ExploreList == null || keys == null)
            {
                return false;
            }

            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                if (!string.IsNullOrWhiteSpace(key) && player.ExploreList.Contains(key))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool MarkExplored(BTPlayer player, string key, string type, bool accountWide = false)
        {
            return ExplorationStorageService.TryMarkExplored(player, key, type, accountWide);
        }

        public static void MarkNpcSeenIfClose(BTPlayer player, GameObject npc, int range = 6000)
        {
            if (player == null || npc == null || npc.CurrentRegionID != player.CurrentRegionID)
            {
                return;
            }

            if (player.IsWithinRadius(npc, range) || npc.GetDistanceTo(player) <= range)
            {
                MarkExplored(player, GetNpcSeenKey(npc), NpcSeenType);
            }
        }

        public static void MarkMobExamined(GamePlayer player, GameNPC npc)
        {
            if (player is not BTPlayer btPlayer || npc == null || npc.Realm != eRealm.None)
            {
                return;
            }

            if (MarkExplored(btPlayer, GetMobExaminedKey(npc), MobExaminedType))
            {
                BTUIMapMarkerService.SendNamedNpcMapMarkerUpdate(btPlayer, npc);
                btPlayer.WebSocket?.SendPlayerInfo();
            }
        }

        public static (int current, int max) GetNamedProgress(BTPlayer player, ushort zoneId)
        {
            IReadOnlyList<NamedRosterEntry> named = GetNamedRosterForZone(zoneId);
            int killed = 0;

            foreach (NamedRosterEntry entry in named)
            {
                if (player != null && HasKilledNamed(player, entry))
                {
                    killed++;
                }
            }

            return (killed, named.Count);
        }

        /// <summary>
        /// Rebuilds the cached zone progress the launcher receives through SendPlayerInfo.
        /// Mirrors the login-time rebuild in BTPlayer.LoadFromDatabaseAsync.
        /// </summary>
        public static ExploreZoneProgress RefreshZoneExploreProgress(BTPlayer player, Zone zone)
        {
            if (player == null || zone == null)
            {
                return null;
            }

            ExploreZoneProgress progress;
            if (zone.IsDungeon)
            {
                progress = new ExploreZoneProgress
                {
                    current = HasZoneTome(player: player, zoneId: zone.ID) ? 1 : 0,
                    max = 1
                };
            }
            else
            {
                progress = ExplorationAreaControllerNPC.BuildAreaProgressForZone(zone.ID, player.ExploreList);
            }

            var namedProgress = GetNamedProgress(player, zone.ID);

            if (progress.max > 0 && progress.current >= progress.max)
            {
                RealmStandingService.AwardMilestone(
                    player,
                    EStandingSource.ZoneExploration,
                    RealmStandingService.GetZoneExplorationMilestoneKey(zone.ID));
            }

            if (namedProgress.max > 0 && namedProgress.current >= namedProgress.max)
            {
                RealmStandingService.AwardMilestone(
                    player,
                    EStandingSource.ZoneNamedKills,
                    RealmStandingService.GetZoneNamedMilestoneKey(zone.ID));
            }

            progress.current += namedProgress.current;
            progress.max += namedProgress.max;
            player.ExploreZones[zone.ID] = progress;
            return progress;
        }

        public static Dictionary<ushort, (int current, int max)> GetNamedProgressForZones(BTPlayer player, IEnumerable<ushort> zoneIds)
        {
            Dictionary<ushort, (int current, int max)> progressByZone = new();
            if (zoneIds == null)
            {
                return progressByZone;
            }

            HashSet<string> killedMobNames = player?.GetPlayerKilledMobNamesSnapshot();
            HashSet<string> exploredKeys = player?.ExploreList;
            foreach (ushort zoneId in new HashSet<ushort>(zoneIds))
            {
                progressByZone[zoneId] = CalculateNamedProgress(GetNamedRosterForZone(zoneId), killedMobNames, exploredKeys);
            }

            return progressByZone;
        }

        private static (int current, int max) CalculateNamedProgress(IReadOnlyList<NamedRosterEntry> named, ISet<string> killedMobNames, ISet<string> exploredKeys)
        {
            int killed = 0;

            foreach (NamedRosterEntry entry in named)
            {
                if (killedMobNames?.Contains(entry.Name) == true
                    || (!string.IsNullOrWhiteSpace(entry.KillExploreKey) && exploredKeys?.Contains(entry.KillExploreKey) == true))
                {
                    killed++;
                }
            }

            return (killed, named.Count);
        }

        public static GameNPC GetFirstUnkilledNamed(BTPlayer player, ushort zoneId)
        {
            if (player == null)
            {
                return null;
            }

            return GetNamedRosterForZone(zoneId)
                .Where(entry => !HasKilledNamed(player, entry))
                .OrderBy(entry => entry.Name)
                .Select(entry => entry.Npc ?? NpcMgr.GetNPCByInternalID(entry.InternalID))
                .FirstOrDefault(IsNamedPortTarget);
        }

        public static void RecordNamedKill(BTPlayer player, GameNPC killedNamed)
        {
            Zone zone = killedNamed?.CurrentZone;
            if (player == null || zone == null || killedNamed?.IsNamed != true || killedNamed.Realm != eRealm.None)
            {
                return;
            }

            // A kill counts as having seen the mob, so a group member who was away when it died still gets its map marker.
            bool markedExamined = MarkExplored(player, GetMobExaminedKey(killedNamed), MobExaminedType);

            // Script-spawned mobs flag themselves as named for combat and loot, but they have no Mob row
            // and so are not on any roster. Crediting them would write kill keys that no zone can ever count.
            bool markedKill = IsOnNamedRoster(zone.ID, killedNamed.Name)
                && MarkExplored(player, GetNamedKillKey(zone.ID, killedNamed.Name), NamedKillType);

            if (markedExamined)
            {
                BTUIMapMarkerService.SendNamedNpcMapMarkerUpdate(player, killedNamed);
            }

            if (markedKill)
            {
                RefreshZoneExploreProgress(player, zone);
                SendNamedZoneTomeProgress(player, zone.ID);
                player.WebSocket?.SendRefetchExplorationPolygons(zone.ID);
            }

            if (markedExamined || markedKill)
            {
                player.WebSocket?.SendPlayerInfo();
            }
        }

        public static void RecordNamedKillForParticipants(GameNPC killedNamed, GameObject killer)
        {
            if (killedNamed?.CurrentZone == null || killedNamed.IsNamed != true || killedNamed.Realm != eRealm.None)
            {
                return;
            }

            var players = new HashSet<BTPlayer>();
            if (killer is BTPlayer directKiller)
            {
                players.Add(directKiller);
            }

            List<GameLiving> xpGainers;
            lock (killedNamed.XpGainersLock)
            {
                xpGainers = killedNamed.XPGainers.Keys.ToList();
            }

            foreach (GameLiving xpGainer in xpGainers)
            {
                if (xpGainer is BTPlayer btPlayer)
                {
                    players.Add(btPlayer);
                }
            }

            foreach (BTPlayer player in players)
            {
                if (player.ObjectState == GameObject.eObjectState.Active && player.IsWithinRadius(killedNamed, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                {
                    RecordNamedKill(player, killedNamed);
                }
            }
        }

        public static bool HasKilledNamed(BTPlayer player, ushort zoneId, string name)
        {
            return HasKilledNamed(player, name, GetNamedKillKey(zoneId, name));
        }

        public static bool HasKilledNamed(BTPlayer player, NamedRosterEntry named)
        {
            return named != null && HasKilledNamed(player, named.Name, named.KillExploreKey);
        }

        private static bool HasKilledNamed(BTPlayer player, string name, string killExploreKey)
        {
            return player != null && (player.HasPlayerKilledMob(name) || HasExplored(player, killExploreKey));
        }

        public static void SendNamedZoneTomeProgress(BTPlayer player, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (player == null || !IsTomeZone(zone: zone))
            {
                return;
            }

            var progress = GetNamedProgress(player, zoneId);
            if (progress.max <= 0)
            {
                return;
            }

            if (progress.current >= progress.max)
            {
                if (HasExplored(player, GetNamedTomeKey(zoneId)))
                {
                    player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. You have already claimed this Tome.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                TomeRedeemerInfo redeemer = CreateRedeemerInfo(GetNamedTomeRedeemer(player, zoneId));
                if (redeemer != null)
                {
                    player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. Speak to {redeemer.name} in {redeemer.zoneName} to claim it.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Tome of {zone.Description} ready: {redeemer.name} awaits in {redeemer.zoneName}.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. You have earned this Tome, but no redeemer is configured.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. Kill every named creature in this zone to earn its Tome.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public static void TryGrantNamedZoneTome(BTPlayer player, GameNPC killedNamed)
        {
            RecordNamedKill(player, killedNamed);
        }

        public static bool TryRedeemNamedZoneTome(BTPlayer player, GameNPC redeemer)
        {
            if (player == null || redeemer == null)
            {
                return false;
            }

            List<ushort> readyZoneIds = GetRedeemableZoneIdsForRedeemer(player, redeemer);
            if (readyZoneIds.Count == 0)
            {
                ushort? nearestZoneId = GetNearestTomeZoneIdForRedeemer(player, redeemer);
                if (nearestZoneId.HasValue)
                {
                    Zone nearestZone = WorldMgr.GetZone(nearestZoneId.Value);
                    var progress = GetNamedProgress(player, nearestZoneId.Value);
                    if (nearestZone != null && progress.max > 0 && !HasExplored(player, GetNamedTomeKey(nearestZoneId.Value)))
                    {
                        redeemer.SayTo(player, $"You have defeated {progress.current}/{progress.max} named creatures for the Tome of {nearestZone.Description}.");
                    }
                }
                return false;
            }

            bool redeemedAny = false;
            foreach (ushort zoneId in readyZoneIds)
            {
                redeemedAny |= RedeemNamedZoneTome(player, redeemer, zoneId);
            }

            return redeemedAny;
        }

        public static NamedTomeStatus GetNamedTomeStatus(BTPlayer player, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            var progress = GetNamedProgress(player, zoneId);
            bool available = IsTomeZone(zone: zone) && progress.max > 0;
            bool redeemed = HasExplored(player, GetNamedTomeKey(zoneId));
            bool ready = available && progress.current >= progress.max;

            return new NamedTomeStatus
            {
                status = !available ? "unavailable" : redeemed ? "redeemed" : ready ? "ready" : "incomplete",
                tomeName = $"Tome of {zone?.Description ?? "This Zone"}",
                current = progress.current,
                max = progress.max,
                redeemer = CreateRedeemerInfo(GetNamedTomeRedeemer(player, zoneId))
            };
        }

        private static bool RedeemNamedZoneTome(BTPlayer player, GameNPC redeemer, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (!IsTomeZone(zone: zone))
            {
                return false;
            }

            var progress = GetNamedProgress(player, zoneId);
            if (progress.max <= 0 || progress.current < progress.max)
            {
                redeemer.SayTo(player, $"You have defeated {progress.current}/{progress.max} named creatures for the Tome of {zone.Description}.");
                return false;
            }

            string rewardKey = GetNamedTomeKey(zoneId);
            if (HasExplored(player, rewardKey))
            {
                redeemer.SayTo(player, $"You have already claimed the Tome of {zone.Description}.");
                return false;
            }

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>($"zonetome_{zone.ID}");
            if (template == null)
            {
                redeemer.SayTo(player, $"You have mastered the named threats of {zone.Description}, but its Tome is missing.");
                return false;
            }

            if (!MarkExplored(player, rewardKey, NamedTomeType))
            {
                return false;
            }

            GameInventoryItem tome = GameInventoryItem.Create(template);
            if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, tome))
            {
                redeemer.SayTo(player, $"Your record is complete. Take the {template.Name}.");
                player.Out.SendMessage($"You receive {template.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Zone Tome claimed: {template.Name}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendInventoryItemsUpdate([tome]);
            }
            else
            {
                player.CreateItemOnTheGround(tome);
                player.Out.SendMessage($"Your pack is full, so the {template.Name} falls at your feet.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            player.WebSocket?.SendPlayerInfo();
            player.WebSocket?.SendRefetchExplorationPolygons(zoneId);
            return true;
        }

        public static bool HasExaminedNamed(BTPlayer player, GameNPC npc)
        {
            return HasExplored(player, GetMobExaminedKey(npc));
        }

        public static bool HasExaminedMonsterInPolygon(BTPlayer player, ushort zoneId, int zoneX, int zoneY)
        {
            if (player == null)
            {
                return false;
            }

            IReadOnlyList<string> mobExaminedKeys = GetExplorationPolygons.GetHostileMobExaminedKeysInPolygon(zoneId, zoneX, zoneY);
            return HasAnyExplored(player, mobExaminedKeys);
        }

        /// <summary>
        /// Builds every zone's named roster from Mob.IsNamed, once, before players can log in.
        ///
        /// The roster used to be assembled lazily from whatever named mobs happened to be alive and
        /// indexed in the zone when the first player logged in, then cached for the lifetime of the
        /// process. Anything dead at that moment, or not yet flagged, was missing from the zone's max
        /// forever. Reading the authored flag straight off the Mob rows removes both failure modes:
        /// the roster is complete, identical for every player, and independent of world state.
        ///
        /// Script-spawned mobs that set IsNamed on themselves stay named for combat, loot and health
        /// scaling, but they have no Mob row, so they never join a roster. Exploration counts placed
        /// world spawns only.
        /// </summary>
        public static bool BuildNamedRosters()
        {
            Dictionary<ushort, Dictionary<string, NamedRosterEntry>> byZone = new();
            int unplaced = 0;

            foreach (DbMob mob in GameServer.Database.SelectObjects<DbMob>(DB.Column("IsNamed").IsEqualTo(true)))
            {
                if (string.IsNullOrWhiteSpace(mob.Name))
                {
                    continue;
                }

                Zone zone = WorldMgr.GetRegion(mob.Region)?.GetZone(mob.X, mob.Y);

                if (zone == null)
                {
                    unplaced++;
                    continue;
                }

                if (!byZone.TryGetValue(zone.ID, out Dictionary<string, NamedRosterEntry> roster))
                {
                    roster = new Dictionary<string, NamedRosterEntry>(StringComparer.OrdinalIgnoreCase);
                    byZone[zone.ID] = roster;
                }

                // Kill credit is keyed by name, so several spawns sharing a name are one roster entry.
                // Ordering by InternalID keeps which spawn wins stable across restarts.
                if (roster.TryGetValue(mob.Name, out NamedRosterEntry existing)
                    && string.CompareOrdinal(existing.InternalID, mob.ObjectId) <= 0)
                {
                    continue;
                }

                roster[mob.Name] = new NamedRosterEntry
                {
                    Name = mob.Name,
                    InternalID = mob.ObjectId,
                    KillExploreKey = GetNamedKillKey(zone.ID, mob.Name),
                    X = mob.X,
                    Y = mob.Y,
                    Z = mob.Z,
                    RegionId = mob.Region,
                    Heading = mob.Heading
                };
            }

            Dictionary<ushort, NamedRosterEntry[]> snapshot = new(byZone.Count);
            int total = 0;

            foreach (KeyValuePair<ushort, Dictionary<string, NamedRosterEntry>> pair in byZone)
            {
                NamedRosterEntry[] entries = new NamedRosterEntry[pair.Value.Count];
                pair.Value.Values.CopyTo(entries, 0);
                Array.Sort(entries, static (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
                snapshot[pair.Key] = entries;
                total += entries.Length;
            }

            Volatile.Write(ref _namedRosterByZoneId, snapshot);
            Interlocked.Increment(ref _namedRosterVersion);

            if (log.IsInfoEnabled)
            {
                log.Info($"Named rosters built from Mob.IsNamed: {total} named creature(s) across {snapshot.Count} zone(s)."
                    + (unplaced > 0 ? $" {unplaced} flagged mob(s) sit outside any loaded zone and were skipped." : string.Empty));
            }

            return true;
        }

        public static IReadOnlyList<NamedRosterEntry> GetNamedRosterForZone(ushort zoneId)
        {
            return Volatile.Read(ref _namedRosterByZoneId).TryGetValue(zoneId, out NamedRosterEntry[] roster) ? roster : EmptyRoster;
        }

        private static bool IsOnNamedRoster(ushort zoneId, string name)
        {
            IReadOnlyList<NamedRosterEntry> roster = GetNamedRosterForZone(zoneId);

            for (int i = 0; i < roster.Count; i++)
            {
                if (string.Equals(roster[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsNamedPortTarget(GameNPC npc)
        {
            return npc != null && npc.IsNamed && npc.Realm == eRealm.None && npc.IsAlive && npc.ObjectState == GameObject.eObjectState.Active;
        }

        private static List<ushort> GetRedeemableZoneIdsForRedeemer(BTPlayer player, GameNPC redeemer)
        {
            eRealm? tomeRealm = GetTomeInteractionRealm(player, redeemer);
            return WorldMgr.Zones.Values
                .Where(zone => IsTomeZone(zone: zone) && IsNamedTomeZoneForRealm(zone, tomeRealm))
                .Where(zone => string.Equals(GetNamedTomeRedeemer(player, zone.ID, tomeRealm)?.InternalID, redeemer.InternalID, StringComparison.OrdinalIgnoreCase))
                .Where(zone =>
                {
                    var progress = GetNamedProgress(player, zone.ID);
                    return progress.max > 0
                        && progress.current >= progress.max
                        && !HasExplored(player, GetNamedTomeKey(zone.ID));
                })
                .Select(zone => zone.ID)
                .OrderBy(zoneId => zoneId)
                .ToList();
        }

        private static ushort? GetNearestTomeZoneIdForRedeemer(BTPlayer player, GameNPC redeemer)
        {
            eRealm? tomeRealm = GetTomeInteractionRealm(player, redeemer);
            return WorldMgr.Zones.Values
                .Where(zone => IsTomeZone(zone: zone) && IsNamedTomeZoneForRealm(zone, tomeRealm))
                .Where(zone => string.Equals(GetNamedTomeRedeemer(player, zone.ID, tomeRealm)?.InternalID, redeemer.InternalID, StringComparison.OrdinalIgnoreCase))
                .Where(zone => GetNamedProgress(null, zone.ID).max > 0)
                .OrderBy(zone => zone.ZoneRegion != null && zone.ZoneRegion.ID == redeemer.CurrentRegionID ? 0 : 1)
                .ThenBy(zone => GetDistanceSquaredToZoneCenter(redeemer, zone))
                .Select(zone => (ushort?)zone.ID)
                .FirstOrDefault();
        }

        internal static bool IsNamedTomeZoneForRealm(Zone zone, eRealm? playerRealm)
        {
            if (zone == null || !IsPlayerRealm(playerRealm))
            {
                return true;
            }

            if (zone.IsRvR)
            {
                return true;
            }

            if (IsPlayerRealm(zone.Realm))
            {
                return zone.Realm == playerRealm.Value;
            }

            if (zone.ZoneRegion == null)
            {
                return true;
            }

            int regionId = zone.ZoneRegion.ID;
            bool isRealmRegion = RealmUtil.ALBION_REGION_IDS.Contains(regionId)
                || RealmUtil.MIDGARD_REGION_IDS.Contains(regionId)
                || RealmUtil.HIBERNIA_REGION_IDS.Contains(regionId);
            return !isRealmRegion || RealmUtil.GetRegionIdsForRealm(playerRealm.Value).Contains(regionId);
        }

        private static eRealm? GetTomeInteractionRealm(BTPlayer player, GameNPC redeemer)
        {
            if (IsPlayerRealm(redeemer?.Realm))
            {
                return redeemer.Realm;
            }

            if (IsPlayerRealm(player?.Realm))
            {
                return player.Realm;
            }

            eRealm regionRealm = RealmUtil.GetRealmFromRegionId(redeemer?.CurrentRegionID ?? 0);
            return IsPlayerRealm(regionRealm) ? regionRealm : null;
        }

        private static GameNPC GetNamedTomeRedeemer(BTPlayer player, ushort zoneId, eRealm? realmOverride = null)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            eRealm? playerRealm = IsPlayerRealm(realmOverride)
                ? realmOverride
                : IsPlayerRealm(player?.Realm) ? player.Realm : null;
            eRealm redeemerRealm = GetTomeRedeemerRealm(playerRealm, zone);
            bool preferRealmFallback = playerRealm.HasValue;
            var cacheKey = (zoneId, redeemerRealm, preferRealmFallback);

            lock (TomeRedeemerCacheLock)
            {
                if (TomeRedeemerByZoneIdAndRealm.TryGetValue(cacheKey, out GameNPC cached))
                {
                    return cached;
                }

                GameNPC redeemer = FindNamedTomeRedeemer(zone, redeemerRealm, preferRealmFallback);
                TomeRedeemerByZoneIdAndRealm[cacheKey] = redeemer;
                return redeemer;
            }
        }

        private static GameNPC FindNamedTomeRedeemer(Zone zone, eRealm redeemerRealm, bool preferRealmFallback)
        {
            if (preferRealmFallback)
            {
                return IsPlayerRealm(redeemerRealm) ? GetFallbackRedeemer(redeemerRealm) : null;
            }

            if (zone?.ZoneRegion == null)
            {
                return null;
            }

            var regionNpcs = WorldMgr.GetNPCsFromRegion(zone.ZoneRegion.ID)
                .Where(IsPotentialTomeRedeemer)
                .ToList();

            GameNPC local = regionNpcs
                .Where(npc => npc.CurrentZone?.ID == zone.ID)
                .OrderBy(npc => GetRedeemerScore(npc, zone))
                .ThenBy(npc => npc.Name)
                .FirstOrDefault();
            if (local != null)
            {
                return local;
            }

            GameNPC regional = regionNpcs
                .Where(npc => zone.Realm == eRealm.None || npc.Realm == zone.Realm || npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
                .OrderBy(npc => GetRedeemerScore(npc, zone) + 2000)
                .ThenBy(npc => npc.Name)
                .FirstOrDefault();
            if (regional != null)
            {
                return regional;
            }

            return GetFallbackRedeemer(redeemerRealm);
        }

        private static eRealm GetTomeRedeemerRealm(eRealm? playerRealm, Zone zone)
        {
            if (IsPlayerRealm(playerRealm))
            {
                return playerRealm.Value;
            }

            return IsPlayerRealm(zone?.Realm) ? zone.Realm : eRealm.None;
        }

        private static bool IsPlayerRealm(eRealm? realm)
        {
            return realm.HasValue && realm.Value >= eRealm._FirstPlayerRealm && realm.Value <= eRealm._LastPlayerRealm;
        }

        private static bool IsPotentialTomeRedeemer(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID) || string.IsNullOrWhiteSpace(npc.Name))
            {
                return false;
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET)
                || npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME)
                || npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            string name = npc.Name.ToLowerInvariant();
            if (name.Contains("remains")
                || name.Contains("camp")
                || name.Contains("portal")
                || name.Contains("stone")
                || name.Contains("passageway")
                || name.Contains("hideout"))
            {
                return false;
            }

            return npc.Realm != eRealm.None || npc.Flags.HasFlag(GameNPC.eFlags.PEACE);
        }

        private static int GetRedeemerScore(GameNPC npc, Zone zone)
        {
            int score = 0;
            string combined = $"{npc.Name} {npc.GuildName}".ToLowerInvariant();

            if (combined.Contains("librarian") || combined.Contains("loremaster") || combined.Contains("sage") || combined.Contains("scholar") || combined.Contains("historian"))
            {
                score -= 600;
            }
            if (combined.Contains("keeper") || combined.Contains("steward") || combined.Contains("emissary") || combined.Contains("herald") || combined.Contains("master"))
            {
                score -= 300;
            }
            if (combined.Contains("trainer") || combined.Contains("merchant") || combined.Contains("guard") || combined.Contains("warden") || combined.Contains("huskarl"))
            {
                score -= 120;
            }
            if (zone.Realm != eRealm.None && npc.Realm == zone.Realm)
            {
                score -= 150;
            }
            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
            {
                score -= 80;
            }

            score += (int)Math.Min(1000, GetDistanceSquaredToZoneCenter(npc, zone) / 1000000);
            return score;
        }

        private static long GetDistanceSquaredToZoneCenter(GameNPC npc, Zone zone)
        {
            long centerX = zone.XOffset + zone.Width / 2;
            long centerY = zone.YOffset + zone.Height / 2;
            long dx = npc.X - centerX;
            long dy = npc.Y - centerY;
            return dx * dx + dy * dy;
        }

        private static GameNPC GetFallbackRedeemer(eRealm realm)
        {
            string internalId = realm switch
            {
                eRealm.Albion => AlbionFallbackRedeemerId,
                eRealm.Midgard => MidgardFallbackRedeemerId,
                eRealm.Hibernia => HiberniaFallbackRedeemerId,
                _ => null
            };

            if (string.IsNullOrWhiteSpace(internalId))
            {
                return null;
            }

            return WorldMgr.GetNPCByInternalID(internalId);
        }

        private static TomeRedeemerInfo CreateRedeemerInfo(GameNPC redeemer)
        {
            if (redeemer?.CurrentZone == null)
            {
                return null;
            }

            return new TomeRedeemerInfo
            {
                objectId = redeemer.InternalID,
                name = redeemer.Name,
                zoneId = redeemer.CurrentZone.ID,
                zoneName = redeemer.CurrentZone.Description,
                x = redeemer.X - redeemer.CurrentZone.XOffset,
                y = redeemer.Y - redeemer.CurrentZone.YOffset,
                z = redeemer.Z
            };
        }
    }
}
