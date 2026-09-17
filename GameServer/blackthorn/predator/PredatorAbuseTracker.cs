using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Detection, recording and enforcement for non-1v1 predator kills.
    /// </summary>
    public static class PredatorAbuseTracker
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        private static readonly HashSet<GamePlayer> _processedAbuseKills = new();
        private static readonly Lock _abuseKillsLock = new();

        internal static void ClearProcessedKills()
        {
            lock (_abuseKillsLock)
            {
                _processedAbuseKills.Clear();
            }
        }

        // ============= ABUSE DETECTION & TRACKING SYSTEM =============

        /// <summary>
        /// Get current Unix timestamp (seconds since epoch)
        /// </summary>
        private static long GetCurrentUnixTimestamp()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        /// <summary>
        /// Track a suspicious kill (non-1v1) and analyze for ganking patterns
        /// </summary>
        internal static void TrackSuspiciousKill(GamePlayer killer, GamePlayer victim)
        {
            try
            {
                lock (_abuseKillsLock)
                {
                    if (!_processedAbuseKills.Add(victim))
                        return;
                }

                // Gather all accounts involved in the kill using combat session tracking
                var friendlyAccounts = new HashSet<string>();
                var enemyAccounts = new HashSet<string>();

                // Always include the killer themselves in friendly participants
                string killerAccountName = killer.Client?.Account?.Name;
                if (!string.IsNullOrEmpty(killerAccountName))
                {
                    friendlyAccounts.Add(killerAccountName);
                }

                // Always include the victim themselves in enemy participants
                string victimAccountName = victim.Client?.Account?.Name;
                if (!string.IsNullOrEmpty(victimAccountName))
                {
                    enemyAccounts.Add(victimAccountName);
                }

                // Analyze killer's side (their allies from combat session)
                foreach (var participant in victim.GetCombatSessionParticipants())
                {
                    if (participant.Realm == killer.Realm)
                    {
                        string accountName = participant.Client?.Account?.Name;
                        if (!string.IsNullOrEmpty(accountName))
                        {
                            friendlyAccounts.Add(accountName);
                        }
                    }
                }

                // Analyze victim's side (their allies from combat session)
                foreach (var participant in killer.GetCombatSessionParticipants())
                {
                    if (participant.Realm == victim.Realm)
                    {
                        string accountName = participant.Client?.Account?.Name;
                        if (!string.IsNullOrEmpty(accountName))
                        {
                            enemyAccounts.Add(accountName);
                        }
                    }
                }

                int friendlyCount = friendlyAccounts.Count;
                int enemyCount = enemyAccounts.Count;
                int outnumberRatio = friendlyCount - enemyCount;

                // Only track if the killer's side outnumbered the victim's side
                if (outnumberRatio <= 0)
                {
                    log.Debug($"[PREDATOR-ABUSE] {killer.Name} kill on {victim.Name} not tracked - victim had equal/more allies ({friendlyCount} vs {enemyCount})");
                    return;
                }

                // Log the suspicious kill to database (with account names for better tracking)
                var killRecord = new DbPredatorKillParticipation
                {
                    PredatorName = killer.Name,
                    PredatorRealm = (int)killer.Realm,
                    PreyName = victim.Name,
                    PreyRealm = (int)victim.Realm,
                    KillTimestamp = GetCurrentUnixTimestamp(),
                    FriendlyParticipants = string.Join(",", friendlyAccounts),
                    FriendlyCount = friendlyCount,
                    EnemyParticipants = string.Join(",", enemyAccounts),
                    EnemyCount = enemyCount,
                    OutnumberRatio = outnumberRatio,
                    ZoneID = victim.CurrentZone?.ID ?? 0,
                    RegionID = victim.CurrentRegionID,
                    PositionX = victim.X,
                    PositionY = victim.Y,
                    PositionZ = victim.Z,
                    Notes = $"{friendlyCount}v{enemyCount} - Outnumbered by {outnumberRatio}"
                };

                GameServer.Database.AddObject(killRecord);

                log.Info($"[PREDATOR-ABUSE] Suspicious kill logged: {killer.Name} ({friendlyCount}) vs {victim.Name} ({enemyCount}) - Ratio: +{outnumberRatio}");
                log.Info($"[PREDATOR-ABUSE] Participants - Friendly Accounts: [{string.Join(", ", friendlyAccounts)}] vs Enemy Accounts: [{string.Join(", ", enemyAccounts)}]");

                // Update abuse record for the killer (pass accomplice account names)
                UpdateAbuseRecord(killer, friendlyAccounts, outnumberRatio);
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error tracking suspicious kill: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Update abuse record for a player and check for escalating violations
        /// </summary>
        private static void UpdateAbuseRecord(GamePlayer player, HashSet<string> accomplices, int outnumberRatio)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot track abuse for {player.Name} - account name is null or empty");
                    return;
                }

                // Load or create abuse record (account-level tracking)
                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                // Update violation counts
                abuseRecord.TotalViolations++;
                abuseRecord.LastViolationTime = GetCurrentUnixTimestamp();

                if (outnumberRatio >= 2)
                    abuseRecord.SevereViolations++; // 3v1 or worse

                if (outnumberRatio >= 3)
                    abuseRecord.ExtremeViolations++; // 4v1 or worse

                // Track accomplice accounts (remove the player's own account from the list)
                var actualAccomplices = accomplices.Where(acct => acct != accountName).ToList();
                if (actualAccomplices.Any())
                {
                    UpdateAccompliceTracking(abuseRecord, actualAccomplices);
                }

                GameServer.Database.SaveObject(abuseRecord);

                // Check thresholds and issue warnings/disqualifications
                CheckAbuseThresholds(player, abuseRecord);

                log.Info($"[PREDATOR-ABUSE] Updated abuse record for account '{accountName}' (character: {player.Name}): Total={abuseRecord.TotalViolations}, Severe={abuseRecord.SevereViolations}, Extreme={abuseRecord.ExtremeViolations}");
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error updating abuse record: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Update the list of frequent accomplice accounts for pattern detection
        /// </summary>
        private static void UpdateAccompliceTracking(DbPredatorAbuseRecord record, List<string> newAccomplices)
        {
            // Parse existing accomplices (format: "accountname1:count,accountname2:count")
            var accompliceDict = new Dictionary<string, int>();

            if (!string.IsNullOrEmpty(record.FrequentAccomplices))
            {
                var pairs = record.FrequentAccomplices.Split(',');
                foreach (var pair in pairs)
                {
                    var parts = pair.Split(':');
                    if (parts.Length == 2 && int.TryParse(parts[1], out int count))
                    {
                        accompliceDict[parts[0]] = count;
                    }
                }
            }

            // Add new accomplices
            foreach (var accomplice in newAccomplices)
            {
                if (accompliceDict.ContainsKey(accomplice))
                    accompliceDict[accomplice]++;
                else
                    accompliceDict[accomplice] = 1;
            }

            // Sort by frequency and keep top 20
            var topAccomplices = accompliceDict
                .OrderByDescending(kvp => kvp.Value)
                .Take(20)
                .Select(kvp => $"{kvp.Key}:{kvp.Value}");

            record.FrequentAccomplices = string.Join(",", topAccomplices);
            record.UniqueAccompliceCount = accompliceDict.Count;
        }

        /// <summary>
        /// Check abuse thresholds and take action (warnings, disqualification, bans)
        /// </summary>
        private static void CheckAbuseThresholds(GamePlayer player, DbPredatorAbuseRecord record)
        {
            // Check if player is already banned
            if (record.IsBanned)
            {
                // Check if ban has expired (temp ban)
                if (record.BanExpiryTime > 0 && GetCurrentUnixTimestamp() >= record.BanExpiryTime)
                {
                    record.IsBanned = false;
                    record.BanExpiryTime = 0;
                    GameServer.Database.SaveObject(record);
                    log.Info($"[PREDATOR-ABUSE] Ban expired for {player.Name} - violations reset to monitoring");
                }
                else
                {
                    // Still banned - disqualify them
                    DisqualifyPlayerForAbuse(player, "You are banned from the predator system for repeated abuse.");
                    return;
                }
            }

            // Threshold 1: First warning at 3 violations
            if (record.TotalViolations >= 3 && record.WarningCount == 0)
            {
                record.WarningCount++;
                GameServer.Database.SaveObject(record);

                player.Out.SendMessage(
                    "WARNING: You have been detected ganking prey with allies. The predator system is for solo 1v1 combat only. " +
                    "Continued abuse will result in disqualification and bans.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);

                log.Warn($"[PREDATOR-ABUSE] First warning issued to {player.Name} (Violations: {record.TotalViolations})");
            }

            // Threshold 2: Second warning at 5 violations
            else if (record.TotalViolations >= 5 && record.WarningCount == 1)
            {
                record.WarningCount++;
                GameServer.Database.SaveObject(record);

                player.Out.SendMessage(
                    "FINAL WARNING: You have been repeatedly detected abusing the predator system by ganking with allies. " +
                    "Next violation will result in automatic disqualification and temporary ban.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);

                log.Warn($"[PREDATOR-ABUSE] Final warning issued to {player.Name} (Violations: {record.TotalViolations})");
            }

            // Threshold 3: Auto-disqualify at 7 violations (1 day temp ban)
            else if (record.TotalViolations >= 7 && record.AutoDisqualifyCount == 0)
            {
                record.AutoDisqualifyCount++;
                record.IsBanned = true;
                record.BanExpiryTime = GetCurrentUnixTimestamp() + (24 * 60 * 60); // 1 day ban (in seconds)
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been disqualified and temporarily banned (24 hours) from the predator system for repeated ganking abuse.");

                log.Warn($"[PREDATOR-ABUSE] Auto-disqualified {player.Name} with 1-day ban (Violations: {record.TotalViolations})");
            }

            // Threshold 4: Extreme violations - immediate 3 day ban
            else if (record.ExtremeViolations >= 3 && record.AutoDisqualifyCount <= 1)
            {
                record.AutoDisqualifyCount++;
                record.IsBanned = true;
                record.BanExpiryTime = GetCurrentUnixTimestamp() + (3 * 24 * 60 * 60); // 3 day ban (in seconds)
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been disqualified and banned (3 days) from the predator system for extreme ganking abuse (4v1 or worse).");

                log.Warn($"[PREDATOR-ABUSE] Auto-disqualified {player.Name} with 3-day ban for extreme abuse (Extreme Violations: {record.ExtremeViolations})");
            }

            // Threshold 5: Repeat offender - permanent ban
            else if (record.TotalViolations >= 15 || record.AutoDisqualifyCount >= 3)
            {
                record.IsBanned = true;
                record.BanExpiryTime = 0; // Permanent ban
                GameServer.Database.SaveObject(record);

                DisqualifyPlayerForAbuse(player,
                    "You have been permanently banned from the predator system for persistent abuse. Contact an administrator to appeal.");

                log.Error($"[PREDATOR-ABUSE] PERMANENT BAN issued to {player.Name} (Violations: {record.TotalViolations}, Auto-DQs: {record.AutoDisqualifyCount})");
            }
        }

        /// <summary>
        /// Disqualify a player for abuse and remove them from the predator system
        /// </summary>
        private static void DisqualifyPlayerForAbuse(GamePlayer player, string message)
        {
            player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            // Remove from predator system
            PredatorRoster.CleanupAndDisqualifyPlayer(player, null);
            PredatorRoster.RemovePlayer(player);

            log.Warn($"[PREDATOR-ABUSE] {player.Name} disqualified and removed from predator system for abuse");
        }

        /// <summary>
        /// Check if a player is banned from the predator system
        /// Returns true if banned, false if allowed to participate
        /// </summary>
        public static bool IsPlayerBannedFromPredator(GamePlayer player, out string banReason)
        {
            banReason = null;

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot check ban status for {player.Name} - account name is null or empty");
                    return false; // Allow them to play if we can't verify - safer than blocking legitimate players
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                    return false;

                if (!abuseRecord.IsBanned)
                    return false;

                // Check if temp ban expired
                if (abuseRecord.BanExpiryTime > 0 && GetCurrentUnixTimestamp() >= abuseRecord.BanExpiryTime)
                {
                    abuseRecord.IsBanned = false;
                    abuseRecord.BanExpiryTime = 0;
                    GameServer.Database.SaveObject(abuseRecord);
                    log.Info($"[PREDATOR-ABUSE] Temp ban expired for account '{accountName}' (character: {player.Name})");
                    return false;
                }

                // Still banned
                if (abuseRecord.BanExpiryTime == 0)
                {
                    banReason = "Your account is permanently banned from the predator system for repeated abuse.";
                }
                else
                {
                    var timeRemaining = TimeSpan.FromSeconds(abuseRecord.BanExpiryTime - GetCurrentUnixTimestamp());
                    banReason = $"Your account is temporarily banned from the predator system. Ban expires in {timeRemaining.Hours}h {timeRemaining.Minutes}m.";
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error checking ban status for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Get abuse statistics for a player (admin command)
        /// </summary>
        public static IList<string> GetAbuseStatistics(GamePlayer player)
        {
            var result = new List<string>();

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    result.Add($"Cannot retrieve abuse statistics - account name is unavailable.");
                    return result;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    result.Add($"No abuse record found for account '{accountName}'.");
                    return result;
                }

                result.Add($"ABUSE RECORD FOR ACCOUNT: {accountName}");
                result.Add($"Character: {player.Name} ({PredatorMessages.GetRealmDisplayName(player.Realm)})");
                result.Add("");
                result.Add($"Total Violations: {abuseRecord.TotalViolations}");
                result.Add($"Severe Violations (3+v1): {abuseRecord.SevereViolations}");
                result.Add($"Extreme Violations (4+v1): {abuseRecord.ExtremeViolations}");
                result.Add("");
                result.Add($"Warnings Issued: {abuseRecord.WarningCount}");
                result.Add($"Auto-Disqualifications: {abuseRecord.AutoDisqualifyCount}");
                result.Add("");

                if (abuseRecord.IsBanned)
                {
                    if (abuseRecord.BanExpiryTime == 0)
                    {
                        result.Add("Status: PERMANENTLY BANNED");
                    }
                    else
                    {
                        var timeRemaining = TimeSpan.FromSeconds(abuseRecord.BanExpiryTime - GetCurrentUnixTimestamp());
                        result.Add($"Status: TEMP BANNED ({timeRemaining.Hours}h {timeRemaining.Minutes}m remaining)");
                    }
                }
                else
                {
                    result.Add("Status: Active (No current ban)");
                }

                result.Add("");
                result.Add($"Unique Accomplices: {abuseRecord.UniqueAccompliceCount}");

                if (!string.IsNullOrEmpty(abuseRecord.FrequentAccomplices))
                {
                    result.Add("Frequent Accomplices:");
                    var pairs = abuseRecord.FrequentAccomplices.Split(',').Take(10);
                    foreach (var pair in pairs)
                    {
                        var parts = pair.Split(':');
                        if (parts.Length == 2)
                        {
                            result.Add($"  {parts[0]}: {parts[1]} times");
                        }
                    }
                }

                if (abuseRecord.LastViolationTime > 0)
                {
                    var timeSince = TimeSpan.FromSeconds(GetCurrentUnixTimestamp() - abuseRecord.LastViolationTime);
                    result.Add("");
                    result.Add($"Last Violation: {timeSince.Days}d {timeSince.Hours}h {timeSince.Minutes}m ago");
                }

                if (!string.IsNullOrEmpty(abuseRecord.AdminNotes))
                {
                    result.Add("");
                    result.Add($"Admin Notes: {abuseRecord.AdminNotes}");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error getting abuse statistics: {ex.Message}", ex);
                result.Add("Error retrieving abuse statistics.");
            }

            return result;
        }

        /// <summary>
        /// Get recent suspicious kills (admin command)
        /// </summary>
        public static IList<string> GetRecentSuspiciousKills(int limit = 20)
        {
            var result = new List<string>();

            try
            {
                var sevenDaysAgo = GetCurrentUnixTimestamp() - (7 * 24 * 60 * 60); // 7 days in seconds
                var recentKills = GameServer.Database.SelectObjects<DbPredatorKillParticipation>(
                    DB.Column("KillTimestamp").IsGreaterThan(sevenDaysAgo))
                    .OrderByDescending(k => k.KillTimestamp)
                    .Take(limit)
                    .ToList();

                result.Add($"RECENT SUSPICIOUS KILLS (Last 7 days, showing {Math.Min(limit, recentKills.Count)})");
                result.Add("");

                foreach (var kill in recentKills)
                {
                    var timeAgo = TimeSpan.FromSeconds(GetCurrentUnixTimestamp() - kill.KillTimestamp);
                    var timeDesc = timeAgo.TotalDays >= 1
                        ? $"{timeAgo.Days}d {timeAgo.Hours}h ago"
                        : $"{timeAgo.Hours}h {timeAgo.Minutes}m ago";

                    result.Add($"[{timeDesc}] {kill.PredatorName} ({kill.FriendlyCount}) vs {kill.PreyName} ({kill.EnemyCount}) - Ratio: +{kill.OutnumberRatio}");
                    result.Add($"  Allies: [{kill.FriendlyParticipants}]");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error getting recent suspicious kills: {ex.Message}", ex);
                result.Add("Error retrieving suspicious kills.");
            }

            return result;
        }

        // ============= GM MANUAL INTERVENTION METHODS =============

        /// <summary>
        /// Manually ban a player from the predator system (GM command)
        /// </summary>
        /// <param name="player">Player to ban</param>
        /// <param name="hours">Duration in hours (0 = permanent)</param>
        /// <param name="adminName">Name of admin issuing the ban</param>
        /// <returns>True if ban was successful</returns>
        public static bool ManualBanPlayer(GamePlayer player, int hours, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot ban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                abuseRecord.IsBanned = true;
                abuseRecord.BanExpiryTime = hours == 0 ? 0 : GetCurrentUnixTimestamp() + (hours * 60 * 60);
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = hours == 0
                    ? $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Permanently banned by {adminName} (Character: {player.Name})"
                    : $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Banned for {hours} hours by {adminName} (Character: {player.Name})";

                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                // Remove from predator system if currently active
                if (PredatorHuntState.PlayerIsActive(player) || PredatorHuntState.IsPlayerQueued(player))
                {
                    PredatorRoster.RemovePlayer(player);
                }

                log.Warn($"[PREDATOR-ABUSE] GM {adminName} manually banned account '{accountName}' (character: {player.Name}) for {(hours == 0 ? "permanent" : $"{hours} hours")}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error manually banning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Manually unban a player from the predator system (GM command)
        /// </summary>
        /// <param name="player">Player to unban</param>
        /// <param name="adminName">Name of admin lifting the ban</param>
        /// <returns>True if player was unbanned</returns>
        public static bool ManualUnbanPlayer(GamePlayer player, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot unban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null || !abuseRecord.IsBanned)
                    return false;

                abuseRecord.IsBanned = false;
                abuseRecord.BanExpiryTime = 0;
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Ban lifted by {adminName} (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} manually unbanned account '{accountName}' (character: {player.Name})");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error manually unbanning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Clear all violations for a player (GM command)
        /// </summary>
        /// <param name="player">Player whose violations to clear</param>
        /// <param name="adminName">Name of admin clearing violations</param>
        /// <returns>True if violations were cleared</returns>
        public static bool ClearViolations(GamePlayer player, string adminName)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot clear violations for {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                    return false;

                // Store old values for logging
                int oldTotal = abuseRecord.TotalViolations;
                int oldSevere = abuseRecord.SevereViolations;
                int oldExtreme = abuseRecord.ExtremeViolations;

                // Clear violation counts but keep accomplice data for reference
                abuseRecord.TotalViolations = 0;
                abuseRecord.SevereViolations = 0;
                abuseRecord.ExtremeViolations = 0;
                abuseRecord.WarningCount = 0;
                abuseRecord.AutoDisqualifyCount = 0;
                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string noteText = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] Violations cleared by {adminName} (was {oldTotal} total, {oldSevere} severe, {oldExtreme} extreme) (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = noteText;
                else
                    abuseRecord.AdminNotes += "\n" + noteText;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} cleared violations for account '{accountName}' (character: {player.Name}) (Total: {oldTotal}, Severe: {oldSevere}, Extreme: {oldExtreme})");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error clearing violations for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Add an admin note to a player's abuse record (GM command)
        /// </summary>
        /// <param name="player">Player to add note to</param>
        /// <param name="adminName">Name of admin adding the note</param>
        /// <param name="noteText">Note text to add</param>
        /// <returns>True if note was added</returns>
        public static bool AddAdminNote(GamePlayer player, string adminName, string noteText)
        {
            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[PREDATOR-ABUSE] Cannot add note for {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbPredatorAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbPredatorAbuseRecord
                    {
                        AccountName = accountName,
                        PlayerRealm = (int)player.Realm
                    };
                    GameServer.Database.AddObject(abuseRecord);
                }

                abuseRecord.AdminReviewed = true;
                abuseRecord.LastReviewTime = GetCurrentUnixTimestamp();

                string formattedNote = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm}] {adminName}: {noteText} (Character: {player.Name})";
                if (string.IsNullOrEmpty(abuseRecord.AdminNotes))
                    abuseRecord.AdminNotes = formattedNote;
                else
                    abuseRecord.AdminNotes += "\n" + formattedNote;

                GameServer.Database.SaveObject(abuseRecord);

                log.Info($"[PREDATOR-ABUSE] GM {adminName} added note to account '{accountName}' (character: {player.Name}): {noteText}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[PREDATOR-ABUSE] Error adding admin note for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }
    }
}
