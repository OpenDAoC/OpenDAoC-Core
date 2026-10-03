using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// GM moderation for the contender system: manual bans, ban checks and admin notes.
    /// </summary>
    public static class ContenderAbuseTracker
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Get current Unix timestamp (seconds since epoch)
        /// </summary>
        private static long GetCurrentUnixTimestamp()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        /// <summary>
        /// Check if a player is banned from the contender system
        /// Returns true if banned, false if allowed to participate
        /// </summary>
        public static bool IsPlayerBannedFromContender(GamePlayer player, out string banReason)
        {
            banReason = null;

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    log.Error($"[CONTENDER-ABUSE] Cannot check ban status for {player.Name} - account name is null or empty");
                    return false; // Allow them to play if we can't verify - safer than blocking legitimate players
                }

                var abuseRecord = GameServer.Database.SelectObject<DbContenderAbuseRecord>(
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
                    log.Info($"[CONTENDER-ABUSE] Temp ban expired for account '{accountName}' (character: {player.Name})");
                    return false;
                }

                // Still banned
                if (abuseRecord.BanExpiryTime == 0)
                {
                    banReason = "Your account is permanently banned from the contender system.";
                }
                else
                {
                    var timeRemaining = TimeSpan.FromSeconds(abuseRecord.BanExpiryTime - GetCurrentUnixTimestamp());
                    banReason = $"Your account is temporarily banned from the contender system. Ban expires in {timeRemaining.Hours}h {timeRemaining.Minutes}m.";
                }

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[CONTENDER-ABUSE] Error checking ban status for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Get the moderation record for a player (admin command)
        /// </summary>
        public static IList<string> GetAbuseStatistics(GamePlayer player)
        {
            var result = new List<string>();

            try
            {
                string accountName = player.Client?.Account?.Name;
                if (string.IsNullOrEmpty(accountName))
                {
                    result.Add($"Cannot retrieve moderation record - account name is unavailable.");
                    return result;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbContenderAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    result.Add($"No moderation record found for account '{accountName}'.");
                    return result;
                }

                result.Add($"MODERATION RECORD FOR ACCOUNT: {accountName}");
                result.Add($"Character: {player.Name} ({ContenderMessages.GetRealmDisplayName(player.Realm)})");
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

                if (!string.IsNullOrEmpty(abuseRecord.AdminNotes))
                {
                    result.Add("");
                    result.Add($"Admin Notes: {abuseRecord.AdminNotes}");
                }
            }
            catch (Exception ex)
            {
                log.Error($"[CONTENDER-ABUSE] Error getting moderation record: {ex.Message}", ex);
                result.Add("Error retrieving moderation record.");
            }

            return result;
        }

        // ============= GM MANUAL INTERVENTION METHODS =============

        /// <summary>
        /// Manually ban a player from the contender system (GM command)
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
                    log.Error($"[CONTENDER-ABUSE] Cannot ban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbContenderAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbContenderAbuseRecord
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

                // Remove from contender system if currently active
                if (ContenderHuntState.PlayerIsActive(player) || ContenderHuntState.IsPlayerQueued(player))
                {
                    ContenderRoster.RemovePlayer(player);
                }

                log.Warn($"[CONTENDER-ABUSE] GM {adminName} manually banned account '{accountName}' (character: {player.Name}) for {(hours == 0 ? "permanent" : $"{hours} hours")}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[CONTENDER-ABUSE] Error manually banning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Manually unban a player from the contender system (GM command)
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
                    log.Error($"[CONTENDER-ABUSE] Cannot unban {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbContenderAbuseRecord>(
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

                log.Info($"[CONTENDER-ABUSE] GM {adminName} manually unbanned account '{accountName}' (character: {player.Name})");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[CONTENDER-ABUSE] Error manually unbanning player {player.Name}: {ex.Message}", ex);
                return false;
            }
        }

        /// <summary>
        /// Add an admin note to a player's moderation record (GM command)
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
                    log.Error($"[CONTENDER-ABUSE] Cannot add note for {player.Name} - account name is null or empty");
                    return false;
                }

                var abuseRecord = GameServer.Database.SelectObject<DbContenderAbuseRecord>(
                    DB.Column("AccountName").IsEqualTo(accountName)
                    .And(DB.Column("PlayerRealm").IsEqualTo((int)player.Realm)));

                if (abuseRecord == null)
                {
                    abuseRecord = new DbContenderAbuseRecord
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

                log.Info($"[CONTENDER-ABUSE] GM {adminName} added note to account '{accountName}' (character: {player.Name}): {noteText}");
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"[CONTENDER-ABUSE] Error adding admin note for {player.Name}: {ex.Message}", ex);
                return false;
            }
        }
    }
}
