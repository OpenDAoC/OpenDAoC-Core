using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    /// <summary>
    /// Utility class for handling realm switching with timer restrictions.
    /// </summary>
    public static class RealmSwitchingTimer
    {
        private const string StaffRealmTimerExemptionProperty = "REALM_SWITCHING_STAFF_EXEMPT";
        private const long SlowQueryWarningMilliseconds = 100;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, DeviceTimerCacheEntry> DeviceTimersByHwid = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// How long this player waits, after going into RvR in one realm, before they may go into
        /// RvR in another.
        /// Flexible realm standing trades away the rank bonuses a player would otherwise choose in
        /// exchange for this being short, so the wait is a property of the account rather than one
        /// number for the whole server.
        /// </summary>
        public static int GetTimerMinutes(GamePlayer player)
        {
            return RealmStandingService.IsFlexible(player)
                ? Properties.REALM_STANDING_FLEXIBLE_RVR_TIMER_MINUTES
                : Properties.REALM_SWITCH_RVR_TIMER_MINUTES;
        }

        /// <summary>
        /// Returns whether the player is staff or was temporarily lowered with
        /// /plvl for testing during the current session.
        /// </summary>
        public static bool IsStaffExemptFromRealmTimer(GamePlayer player)
        {
            // Server-side players (bots, /fake players) have no client files to be out of date and never
            // switch realms: they enter RvR like staff.
            if (player is Commands.FakePlayer)
                return true;

            if (player?.Client?.Account == null)
                return false;

            if (player.Client.Account.PrivLevel > (uint)ePrivLevel.Player)
                return true;

            return player.TempProperties.GetProperty<bool>(StaffRealmTimerExemptionProperty);
        }

        /// <summary>
        /// Keeps a staff member's realm-timer exemption when /plvl temporarily
        /// lowers their privilege for gameplay testing. The marker is held only
        /// on the live player object and is not persisted to the account.
        /// </summary>
        public static void UpdateStaffExemption(GamePlayer player, uint previousPrivilegeLevel, uint newPrivilegeLevel)
        {
            if (player == null)
                return;

            bool wasStaff = previousPrivilegeLevel > (uint)ePrivLevel.Player;
            bool isStaff = newPrivilegeLevel > (uint)ePrivLevel.Player;

            if (wasStaff && !isStaff)
                player.TempProperties.SetProperty(StaffRealmTimerExemptionProperty, true);
            else if (isStaff)
                player.TempProperties.RemoveProperty(StaffRealmTimerExemptionProperty);
        }

        /// <summary>
        /// Save player's realm timer information.
        /// </summary>
        /// <param name="player">The player</param>
        /// <param name="targetRealm">The realm to record (uses current realm if None)</param>
        /// <returns>True if successful, false otherwise</returns>
        public static bool SwitchPlayerRealm(GamePlayer player, eRealm targetRealm = eRealm.None)
        {
            if (player?.Client?.Account == null)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Error("SwitchPlayerRealm: Player or account is null");
                }
                return false;
            }

            if (IsStaffExemptFromRealmTimer(player))
                return true;

            // Instant-50 characters are intentionally unrestricted across realms.
            // Do not persist a timer for them, including when a realm switch is
            // initiated through a path that otherwise records the current realm.
            if (CharacterModeRules.IsI50(player))
                return true;

            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"SwitchPlayerRealm: Realm switching disabled for player {player.Name}");
                }
                return false;
            }

            if (player.Level < Properties.REALM_SWITCH_MINIMUM_LEVEL)
            {
                player.Out.SendMessage($"You need to reach level {Properties.REALM_SWITCH_MINIMUM_LEVEL} before you can explore other realms!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            eRealm realmToRecord = targetRealm == eRealm.None ? player.Realm : targetRealm;
            if (!StartTimer(player, realmToRecord))
                return false;

            string realmString = GetRealmName(realmToRecord);
            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Info($"Player {player.Name} recorded non-main realm {realmString}, starting penalty timer");
            }

            player.Out.SendMessage($"You're now playing in {realmString}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return true;
        }

        public static bool StartTimer(GamePlayer player)
        {
            return StartTimer(player, player?.Realm ?? eRealm.None);
        }

        /// <summary>
        /// Get time remaining on realm switching timer.
        /// </summary>
        /// <param name="player">The player</param>
        /// <returns>Minutes remaining on timer</returns>
        public static double GetTimeLeftOnTimer(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return 0;

            if (IsStaffExemptFromRealmTimer(player))
                return 0;

            if (CharacterModeRules.IsI50(player))
                return 0;

            RealmTimerSnapshot timer = GetEffectiveTimer(player);
            return RealmSwitchingPolicy.GetTimeLeftOnTimer(timer, DateTime.UtcNow, GetTimerMinutes(player));
        }

        /// <summary>How often a player standing in RvR has their timer stamped again.</summary>
        public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(3);

        /// <summary>
        /// How a player in RvR should have their timer stamped now: started on first entry or once it
        /// has expired, refreshed once the stamp for their own realm is older than <see cref="RefreshInterval"/>.
        /// </summary>
        public static ERealmTimerStamp GetStampAction(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return ERealmTimerStamp.None;

            if (IsStaffExemptFromRealmTimer(player))
                return ERealmTimerStamp.None;

            if (CharacterModeRules.IsI50(player))
                return ERealmTimerStamp.None;

            RealmTimerSnapshot timer = GetEffectiveTimer(player);
            return RealmSwitchingPolicy.GetStampAction(
                timer: timer,
                playerRealm: player.Realm,
                now: DateTime.UtcNow,
                timerMinutes: GetTimerMinutes(player),
                refreshInterval: RefreshInterval);
        }

        /// <summary>
        /// Check if player is in their main realm.
        /// </summary>
        /// <param name="player">The player</param>
        /// <returns>True if in main realm</returns>
        public static bool IsMainRealm(GamePlayer player)
        {
            if (player?.Client?.Account == null)
                return true;

            if (IsStaffExemptFromRealmTimer(player))
                return true;

            if (CharacterModeRules.IsI50(player))
                return true;

            RealmTimerSnapshot timer = GetEffectiveTimer(player);
            return RealmSwitchingPolicy.IsMainRealm(timer, player.Realm);
        }

        /// <summary>
        /// Cleans up old entries from memory to prevent unbounded growth.
        /// </summary>
        /// <param name="olderThanHours">Entrys older than this many hours will be removed</param>
        public static void CleanupOldEntries(int olderThanHours = 24)
        {
            DateTime cutoff = DateTime.UtcNow.AddHours(-olderThanHours);
            foreach (var entry in DeviceTimersByHwid)
            {
                if (entry.Value.LastCachedAt < cutoff)
                    DeviceTimersByHwid.TryRemove(entry.Key, out _);
            }
        }

        /// <summary>
        /// Check whether the client has the minimum patch required for RvR.
        /// </summary>
        public static bool HasMinimumBtClientRvrVersion(GamePlayer player)
        {
            if (Properties.MINIMUM_BTCLIENT_RVR_VERSION <= 0)
                return true;

            if (player?.Client?.Account == null)
                return false;

            // Staff/admin accounts are always allowed to enter RvR for testing and moderation.
            if (IsStaffExemptFromRealmTimer(player))
                return true;

            return player.Client.BTClientVersion >= Properties.MINIMUM_BTCLIENT_RVR_VERSION;
        }

        /// <summary>
        /// Tell a player why an old client cannot enter RvR.
        /// </summary>
        public static void SendBtClientVersionDeniedMessage(GamePlayer player)
        {
            if (player?.Out == null)
                return;

            player.Out.SendMessage(
                $"Your Blackthorn client files are too old for RvR. Please update your client before entering RvR.\nhttps://blackthorn-daoc.com/download",
                eChatType.CT_Staff,
                eChatLoc.CL_ChatWindow);
        }

        /// <summary>
        /// Check if player can access RvR zones based on realm switching timer.
        /// </summary>
        /// <param name="player">The player to check</param>
        /// <returns>True if player can access RvR, false otherwise</returns>
        public static bool CanAccessRvR(GamePlayer player)
        {
            if (player?.Client == null)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug("CanAccessRvR: Player or client is null");
                }
                return false;
            }

            if (!HasMinimumBtClientRvrVersion(player))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: Client version {player.Client.BTClientVersion} is below minimum {Properties.MINIMUM_BTCLIENT_RVR_VERSION} for player {player.Name}");
                }
                return false;
            }

            // i50 characters do not participate in the realm timer system.
            if (CharacterModeRules.IsI50(player))
                return true;

            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: REALM_SWITCHING_ENABLED is false for player {player.Name}");
                }
                return true;
            }

            DbAccount account = player.Client.Account;
            if (account == null)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CanAccessRvR: Account is null for player {player.Name}");
                }
                return false;
            }

            bool isStaff = IsStaffExemptFromRealmTimer(player);
            if (isStaff)
            {
                if (Properties.LOG_REALM_SWITCHING)
                    log.Debug($"CanAccessRvR: Allowing access for staff player {player.Name}");

                return true;
            }

            RealmTimerSnapshot timer = GetEffectiveTimer(player);
            DateTime now = DateTime.UtcNow;
            int timerMinutes = GetTimerMinutes(player);
            double timeLeft = RealmSwitchingPolicy.GetTimeLeftOnTimer(timer, now, timerMinutes);
            bool isMainRealm = RealmSwitchingPolicy.IsMainRealm(timer, player.Realm);
            bool canAccess = RealmSwitchingPolicy.CanAccessRvR(Properties.REALM_SWITCHING_ENABLED, isStaff, player.Realm, timer, now, timerMinutes);

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CanAccessRvR: Player {player.Name}, Current Realm: {player.Realm}, Timer Realm: {(eRealm)timer.Realm}, Time Left: {timeLeft} minutes");
            }

            if (canAccess)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    string reason = isStaff ? "staff" : !timer.HasTimer ? "no timer" : timeLeft <= 0 ? "timer expired" : isMainRealm ? "in main realm" : "allowed";
                    log.Debug($"CanAccessRvR: Allowing access for player {player.Name} - {reason}");
                }
                return true;
            }

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CanAccessRvR: DENYING access for player {player.Name} - not in main realm and timer active ({timeLeft:F1} minutes remaining)");
            }
            return false;
        }

        /// <summary>
        /// Check if player is trying to enter an RvR zone and handle accordingly.
        /// </summary>
        /// <param name="player">The player</param>
        /// <param name="targetZone">The zone being entered</param>
        /// <param name="moveToBind">Move the player to bind when access is denied; set to false for movement boundary checks.</param>
        /// <returns>True if access is allowed, false otherwise</returns>
        public static bool CheckRvRZoneAccess(GamePlayer player, Zone targetZone, bool moveToBind = true)
        {
            if (player == null)
                return false;

            if (targetZone == null || !IsRvRZone(targetZone))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: Zone {targetZone?.Description ?? "null"} is not RvR for player {player.Name}");
                }
                return true;
            }

            if (!HasMinimumBtClientRvrVersion(player))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Info($"CheckRvRZoneAccess: DENYING RvR access for player {player.Name}; client version {player.Client?.BTClientVersion ?? 0} is below minimum {Properties.MINIMUM_BTCLIENT_RVR_VERSION}");
                }

                SendBtClientVersionDeniedMessage(player);
                if (moveToBind)
                    player.MoveToBind();
                else
                    player.Out?.SendPlayerJump(false);
                return false;
            }

            if (!Properties.REALM_SWITCHING_ENABLED)
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: REALM_SWITCHING_ENABLED is false for player {player.Name}");
                }
                return true;
            }

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Debug($"CheckRvRZoneAccess: Player {player.Name} trying to enter RvR zone {targetZone.Description}");
            }

            if (CanAccessRvR(player))
            {
                if (Properties.LOG_REALM_SWITCHING)
                {
                    log.Debug($"CheckRvRZoneAccess: Player {player.Name} can access RvR - allowed");
                }
                return true;
            }

            double timeLeft = GetTimeLeftOnTimer(player);
            int minutesLeft = (int)Math.Ceiling(timeLeft);
            int hoursLeft = minutesLeft / 60;
            int remainingMins = minutesLeft % 60;

            string friendlyTimeLeft;
            if (hoursLeft > 0)
            {
                friendlyTimeLeft = remainingMins > 0
                    ? $"{hoursLeft}h {remainingMins}m"
                    : $"{hoursLeft}h";
            }
            else
            {
                friendlyTimeLeft = $"{remainingMins}m";
            }

            if (Properties.LOG_REALM_SWITCHING)
            {
                log.Info($"CheckRvRZoneAccess: DENYING access to RvR zone {targetZone.Description} for player {player.Name}, time left: {timeLeft} minutes");
            }

            player.Out.SendMessage($"RvR access blocked for {friendlyTimeLeft} more.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage("Return to your home realm for access to RvR!", eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow);

            if (Properties.LOG_REALM_SWITCHING)
            {
                if (moveToBind)
                    log.Info($"CheckRvRZoneAccess: moving player {player.Name} to bind point");
                else
                    log.Info($"CheckRvRZoneAccess: restoring the last accepted position for player {player.Name}");
            }

            if (moveToBind)
                player.MoveToBind();
            else
                SendPositionCorrection(player);

            return false;
        }

        private static bool SendPositionCorrection(GamePlayer player)
        {
            player.Out?.SendPlayerJump(false);
            return true;
        }

        private static bool StartTimer(GamePlayer player, eRealm realmToRecord)
        {
            if (!ApplyTimer(player, realmToRecord))
                return false;

            SaveTimer(player);
            return true;
        }

        /// <summary>
        /// Moves the timer forward in memory only, so every check sees it at once while the database
        /// write waits for <see cref="SaveTimer"/> when the player is next saved.
        /// </summary>
        public static bool RefreshTimer(GamePlayer player)
        {
            return ApplyTimer(player, player?.Realm ?? eRealm.None);
        }

        /// <summary>Writes the player's current account timer and its device timer to the database.</summary>
        public static void SaveTimer(GamePlayer player)
        {
            DbAccount account = player?.Client?.Account;
            if (account == null)
                return;

            GameServer.Database.SaveObject(account);

            if (AccountDeviceIdentityService.TryGetLatestHwid(account.Name, out string hwidHash))
                SaveDeviceTimer(hwidHash, account.Name, GetDeviceTimer(hwidHash), DateTime.UtcNow);
        }

        private static bool ApplyTimer(GamePlayer player, eRealm realmToRecord)
        {
            if (player?.Client?.Account == null || realmToRecord == eRealm.None)
                return false;

            // Staff can enter RvR for testing and moderation without creating
            // timer state that can affect them after a temporary /plvl change.
            if (IsStaffExemptFromRealmTimer(player))
                return false;

            if (CharacterModeRules.IsI50(player))
                return false;

            if (!Properties.REALM_SWITCHING_ENABLED)
                return false;

            DbAccount account = player.Client.Account;
            RealmTimerSnapshot timer = new RealmTimerSnapshot((int)realmToRecord, DateTime.UtcNow);

            account.Realm_Timer_Realm = timer.Realm;
            account.Realm_Timer_Last_Combat = timer.LastCombatAt;

            if (AccountDeviceIdentityService.TryGetLatestHwid(account.Name, out string hwidHash) &&
                AccountDeviceIdentityService.IsLauncherDevice(hwidHash))
                CacheDeviceTimer(hwidHash.Trim(), timer);

            return true;
        }

        private static RealmTimerSnapshot GetEffectiveTimer(GamePlayer player)
        {
            DbAccount account = player?.Client?.Account;
            if (account == null)
                return RealmTimerSnapshot.Empty;

            RealmTimerSnapshot accountTimer = GetAccountTimer(account);
            RealmTimerSnapshot deviceTimer = GetDeviceTimer(account);
            return RealmSwitchingPolicy.GetEffectiveTimer(accountTimer, deviceTimer);
        }

        private static RealmTimerSnapshot GetAccountTimer(DbAccount account)
        {
            if (account == null || account.Realm_Timer_Realm == 0 || account.Realm_Timer_Last_Combat == DateTime.MinValue)
                return RealmTimerSnapshot.Empty;

            return new RealmTimerSnapshot(account.Realm_Timer_Realm, account.Realm_Timer_Last_Combat);
        }

        private static RealmTimerSnapshot GetDeviceTimer(DbAccount account)
        {
            if (account == null || !AccountDeviceIdentityService.TryGetLatestHwid(account.Name, out string hwidHash))
                return RealmTimerSnapshot.Empty;

            return GetDeviceTimer(hwidHash);
        }

        private static RealmTimerSnapshot GetDeviceTimer(string hwidHash)
        {
            if (!AccountDeviceIdentityService.IsLauncherDevice(hwidHash))
                return RealmTimerSnapshot.Empty;

            string normalizedHwid = hwidHash.Trim();
            if (DeviceTimersByHwid.TryGetValue(normalizedHwid, out DeviceTimerCacheEntry cached))
                return cached.HasTimer ? cached.Timer : RealmTimerSnapshot.Empty;

            DbRealmSwitchDeviceTimer dbTimer = TraceSlowQuery(
                nameof(GetDeviceTimer),
                "hwidHashPresent=true",
                () => DOLDB<DbRealmSwitchDeviceTimer>.SelectObjects(
                        DB.Column(nameof(DbRealmSwitchDeviceTimer.HwidHash)).IsEqualTo(normalizedHwid))
                    .OrderByDescending(x => x.LastCombatAt)
                    .FirstOrDefault());

            RealmTimerSnapshot timer = dbTimer == null
                ? RealmTimerSnapshot.Empty
                : new RealmTimerSnapshot(dbTimer.Realm, dbTimer.LastCombatAt);

            CacheDeviceTimer(normalizedHwid, timer);
            return timer;
        }

        private static void SaveDeviceTimer(string hwidHash, string accountName, RealmTimerSnapshot timer, DateTime now)
        {
            if (!AccountDeviceIdentityService.IsLauncherDevice(hwidHash) || !timer.HasTimer)
                return;

            string normalizedHwid = hwidHash.Trim();
            string normalizedAccount = string.IsNullOrWhiteSpace(accountName) ? null : accountName.Trim().ToLowerInvariant();
            DbRealmSwitchDeviceTimer dbTimer = TraceSlowQuery(
                nameof(SaveDeviceTimer) + ".SelectDeviceTimer",
                "hwidHashPresent=true",
                () => GameServer.Database.SelectObject<DbRealmSwitchDeviceTimer>(
                    DB.Column(nameof(DbRealmSwitchDeviceTimer.HwidHash)).IsEqualTo(normalizedHwid)));

            if (dbTimer == null)
            {
                dbTimer = new DbRealmSwitchDeviceTimer
                {
                    HwidHash = normalizedHwid
                };
                GameServer.Database.AddObject(dbTimer);
            }

            dbTimer.Realm = timer.Realm;
            dbTimer.LastCombatAt = timer.LastCombatAt;
            dbTimer.UpdatedAt = now;
            dbTimer.LastAccountName = normalizedAccount;
            GameServer.Database.SaveObject(dbTimer);
            CacheDeviceTimer(normalizedHwid, timer);
        }

        private static void CacheDeviceTimer(string hwidHash, RealmTimerSnapshot timer)
        {
            DeviceTimersByHwid[hwidHash] = timer.HasTimer
                ? DeviceTimerCacheEntry.ForTimer(timer)
                : DeviceTimerCacheEntry.Missing;
        }

        private static string GetRealmName(eRealm realm)
        {
            switch (realm)
            {
                case eRealm.Albion:
                    return "Albion";
                case eRealm.Midgard:
                    return "Midgard";
                case eRealm.Hibernia:
                    return "Hibernia";
                default:
                    return "None";
            }
        }

        /// <summary>
        /// Check if a zone is an RvR zone.
        /// </summary>
        /// <param name="zone">The zone to check</param>
        /// <returns>True if zone is RvR</returns>
        private static bool IsRvRZone(Zone zone)
        {
            if (zone == null)
                return false;

            return zone.IsRvR;
        }

        private static T TraceSlowQuery<T>(string operation, string context, Func<T> query)
        {
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                return query();
            }
            finally
            {
                long elapsedMs = watch.ElapsedMilliseconds;
                if (elapsedMs >= SlowQueryWarningMilliseconds)
                {
                    log.WarnFormat(
                        "[REALM_SWITCH_TIMER_SLOW_DB] {0} took {1}ms. {2}",
                        operation,
                        elapsedMs,
                        context);
                }
            }
        }

        private sealed class DeviceTimerCacheEntry
        {
            public static readonly DeviceTimerCacheEntry Missing = new DeviceTimerCacheEntry(false, RealmTimerSnapshot.Empty);

            private DeviceTimerCacheEntry(bool hasTimer, RealmTimerSnapshot timer)
            {
                HasTimer = hasTimer;
                Timer = timer;
                LastCachedAt = DateTime.UtcNow;
            }

            public bool HasTimer { get; }
            public RealmTimerSnapshot Timer { get; }
            public DateTime LastCachedAt { get; }

            public static DeviceTimerCacheEntry ForTimer(RealmTimerSnapshot timer)
            {
                return new DeviceTimerCacheEntry(true, timer);
            }
        }
    }
}
