using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// Anti multiboxing for oaths: one machine may not hold oaths to more than one realm. A conflict
    /// raises a warning, and actually playing the foreign realm past the grace period forsakes the
    /// conflicting oaths.
    /// </summary>
    public static class RealmStandingDeviceService
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public const string ConflictStatusWarning = "Warning";
        public const string ConflictStatusResolved = "Resolved";

        /// <summary>Sentinel meaning the grace period has not started, so a warning can sit open indefinitely.</summary>
        private static readonly DateTime CountdownNotStarted = new(9999, 12, 31);

        private static TimeSpan PlayGrace => TimeSpan.FromMinutes(Math.Max(1, Properties.REALM_STANDING_DEVICE_CONFLICT_GRACE_MINUTES));

        /// <summary>Records a launcher device and rechecks the machine for conflicting oaths.</summary>
        public static void RecordDevice(string accountName, string hwidHash, string ipAddress, string launcherVersion, string operatingSystem)
        {
            DbAccountDeviceIdentity device = AccountDeviceIdentityService.RecordDevice(accountName, hwidHash, ipAddress, launcherVersion, operatingSystem);

            if (RealmStandingService.IsEnabled && device != null)
                CheckConflicts(device.AccountName);
        }

        /// <summary>Raises or refreshes a warning when one machine carries oaths to different realms.</summary>
        public static void CheckConflicts(string accountName)
        {
            if (!RealmStandingService.IsEnabled || !AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash))
                return;

            List<string> deviceAccounts = GetDeviceAccountNames(hwidHash, accountName);
            List<DBRealmStandingAccount> oaths = GetSwornAccounts(deviceAccounts);

            DBRealmStandingDeviceConflict conflict = GetOpenConflict(hwidHash);
            EStandingConflictAction action = RealmStandingPolicy.GetConflictAction(
                deviceAccountCount: deviceAccounts.Count,
                swornRealmCount: CountDistinctRealms(oaths),
                hasOpenWarning: conflict != null);

            if (action == EStandingConflictAction.None)
                return;

            DateTime now = RealmStandingService.UtcNow();

            if (conflict == null)
            {
                conflict = new DBRealmStandingDeviceConflict
                {
                    HwidHash = hwidHash,
                    FirstDetectedAt = now,
                    WarningExpiresAt = CountdownNotStarted,
                    Status = ConflictStatusWarning
                };

                GameServer.Database.AddObject(conflict);
            }

            conflict.ConflictSummary = BuildSummary(oaths, null, eRealm.None);
            GameServer.Database.SaveObject(conflict);
        }

        /// <summary>
        /// Called when a player enters the world. If this machine holds an oath to another realm the
        /// grace period starts, and once it expires those oaths are forsaken.
        /// </summary>
        public static void RecordForeignRealmPlay(string accountName, eRealm playingRealm, GamePlayer player)
        {
            if (!RealmStandingService.IsEnabled || !AccountDeviceIdentityService.TryGetLatestHwid(accountName, out string hwidHash))
                return;

            List<string> deviceAccounts = GetDeviceAccountNames(hwidHash, accountName);
            List<DBRealmStandingAccount> oaths = GetSwornAccounts(deviceAccounts);
            List<DBRealmStandingAccount> foreignOaths = new();

            for (int index = 0; index < oaths.Count; index++)
            {
                if (oaths[index].SwornRealm != (int)playingRealm)
                    foreignOaths.Add(oaths[index]);
            }

            if (foreignOaths.Count == 0)
                return;

            DateTime now = RealmStandingService.UtcNow();
            DBRealmStandingDeviceConflict conflict = GetOpenConflict(hwidHash);
            bool countdownStarted = IsCountdownStarted(conflict);

            EStandingConflictAction action = RealmStandingPolicy.GetForeignRealmPlayAction(
                hasConflict: true,
                countdownStarted: countdownStarted,
                warningExpiresAt: conflict?.WarningExpiresAt ?? CountdownNotStarted,
                now: now);

            string summary = BuildSummary(oaths, accountName, playingRealm);

            if (action == EStandingConflictAction.Forsake)
            {
                ForsakeConflictingOaths(conflict, foreignOaths, summary, now);
                return;
            }

            if (conflict == null)
            {
                conflict = new DBRealmStandingDeviceConflict
                {
                    HwidHash = hwidHash,
                    FirstDetectedAt = now,
                    Status = ConflictStatusWarning
                };

                GameServer.Database.AddObject(conflict);
            }

            if (!countdownStarted)
            {
                conflict.FirstDetectedAt = now;
                conflict.WarningExpiresAt = now.Add(PlayGrace);
            }

            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);

            TimeSpan remaining = conflict.WarningExpiresAt - now;
            if (remaining < TimeSpan.Zero)
                remaining = TimeSpan.Zero;

            player?.Out?.SendMessage(
                $"Realm standing warning: this device holds an oath to another realm. Playing {GlobalConstants.RealmToName(playingRealm)} for {Math.Ceiling(remaining.TotalMinutes)} more minute(s) will forsake that oath.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);
        }

        /// <summary>Lists every open conflict, for the staff command.</summary>
        public static IList<DBRealmStandingDeviceConflict> GetOpenConflicts()
        {
            return DOLDB<DBRealmStandingDeviceConflict>.SelectObjects(
                DB.Column(nameof(DBRealmStandingDeviceConflict.Status)).IsEqualTo(ConflictStatusWarning));
        }

        private static void ForsakeConflictingOaths(DBRealmStandingDeviceConflict conflict, List<DBRealmStandingAccount> foreignOaths, string summary, DateTime now)
        {
            for (int index = 0; index < foreignOaths.Count; index++)
            {
                string accountName = foreignOaths[index].AccountName;
                RealmStandingResult result = RealmStandingService.TryForsake(accountName);

                if (!result.Success)
                {
                    log.Warn($"[REALM_STANDING] Could not forsake the conflicting oath for {accountName}: {result.Message}");
                    continue;
                }

                log.Info($"[REALM_STANDING] Forsook the oath for {accountName} after a device conflict. {summary}");
                NotifyForsaken(accountName);
            }

            if (conflict == null)
                return;

            conflict.Status = ConflictStatusResolved;
            conflict.ResolvedAt = now;
            conflict.ConflictSummary = summary;
            GameServer.Database.SaveObject(conflict);
        }

        private static void NotifyForsaken(string accountName)
        {
            foreach (GameClient client in ClientService.Instance.GetClients())
            {
                if (!string.Equals(client?.Account?.Name, accountName, StringComparison.OrdinalIgnoreCase))
                    continue;

                client.Out.SendMessage(
                    "Your realm standing oath was forsaken: this device held oaths to more than one realm.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }
        }

        private static DBRealmStandingDeviceConflict GetOpenConflict(string hwidHash)
        {
            return GameServer.Database.SelectObject<DBRealmStandingDeviceConflict>(
                DB.Column(nameof(DBRealmStandingDeviceConflict.HwidHash)).IsEqualTo(hwidHash)
                    .And(DB.Column(nameof(DBRealmStandingDeviceConflict.Status)).IsEqualTo(ConflictStatusWarning)));
        }

        private static List<string> GetDeviceAccountNames(string hwidHash, string accountName)
        {
            List<string> accountNames = new();

            foreach (DbAccountDeviceIdentity device in DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(hwidHash)))
            {
                string normalized = RealmStandingService.NormalizeAccountName(device.AccountName);

                if (normalized.Length > 0 && !accountNames.Contains(normalized))
                    accountNames.Add(normalized);
            }

            string current = RealmStandingService.NormalizeAccountName(accountName);

            if (current.Length > 0 && !accountNames.Contains(current))
                accountNames.Add(current);

            return accountNames;
        }

        private static List<DBRealmStandingAccount> GetSwornAccounts(List<string> accountNames)
        {
            List<DBRealmStandingAccount> sworn = new();

            if (accountNames == null || accountNames.Count == 0)
                return sworn;

            foreach (DBRealmStandingAccount account in DOLDB<DBRealmStandingAccount>.SelectObjects(
                DB.Column(nameof(DBRealmStandingAccount.AccountName)).IsIn(accountNames)))
            {
                if (account.SwornRealm != 0)
                    sworn.Add(account);
            }

            return sworn;
        }

        private static int CountDistinctRealms(List<DBRealmStandingAccount> oaths)
        {
            int mask = 0;
            int count = 0;

            for (int index = 0; index < oaths.Count; index++)
            {
                int bit = 1 << oaths[index].SwornRealm;

                if ((mask & bit) != 0)
                    continue;

                mask |= bit;
                count++;
            }

            return count;
        }

        private static bool IsCountdownStarted(DBRealmStandingDeviceConflict conflict)
        {
            if (conflict == null || conflict.WarningExpiresAt == default || conflict.WarningExpiresAt == CountdownNotStarted)
                return false;

            return conflict.WarningExpiresAt - conflict.FirstDetectedAt <= PlayGrace.Add(TimeSpan.FromMinutes(1));
        }

        private static string BuildSummary(List<DBRealmStandingAccount> oaths, string playingAccountName, eRealm playingRealm)
        {
            StringBuilder builder = new();

            for (int index = 0; index < oaths.Count; index++)
            {
                if (builder.Length > 0)
                    builder.Append(", ");

                builder.Append(oaths[index].AccountName).Append(':').Append(GlobalConstants.RealmToName((eRealm)oaths[index].SwornRealm));
            }

            if (!string.IsNullOrEmpty(playingAccountName))
            {
                if (builder.Length > 0)
                    builder.Append("; ");

                builder.Append(playingAccountName).Append(':').Append(GlobalConstants.RealmToName(playingRealm)).Append(" playing");
            }

            return builder.Length > 255 ? builder.ToString(0, 255) : builder.ToString();
        }
    }
}
