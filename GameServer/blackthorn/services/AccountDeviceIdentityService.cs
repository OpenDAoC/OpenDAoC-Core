using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using log4net;

namespace DOL.GS
{
    public static class AccountDeviceIdentityService
    {
        public const string WebsiteHwidHash = "blackthorn-website";
        public const string WindowsOperatingSystem = "Windows";
        public const string LinuxOperatingSystem = "Linux";

        private const long SlowQueryWarningMilliseconds = 100;
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, DeviceCacheEntry> LatestDeviceByAccount = new(StringComparer.OrdinalIgnoreCase);

        static AccountDeviceIdentityService()
        {
            GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
        }

        private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
        {
            if (sender is GamePlayer player)
                LatestDeviceByAccount.TryRemove(NormalizeAccountName(player.Client?.Account?.Name), out _);
        }

        public static DbAccountDeviceIdentity RecordDevice(string accountName, string hwidHash, string ipAddress, string launcherVersion, string operatingSystem)
        {
            if (string.IsNullOrWhiteSpace(accountName) || !IsLauncherDevice(hwidHash))
                return null;

            string normalizedAccount = NormalizeAccountName(accountName);
            string normalizedHwid = hwidHash.Trim();
            DbAccountDeviceIdentity device = TraceSlowQuery(
                nameof(RecordDevice) + ".SelectDevice",
                $"account={normalizedAccount}",
                () => GameServer.Database.SelectObject<DbAccountDeviceIdentity>(
                    DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(normalizedAccount)
                        .And(DB.Column(nameof(DbAccountDeviceIdentity.HwidHash)).IsEqualTo(normalizedHwid))));

            DateTime now = DateTime.UtcNow;
            if (device == null)
            {
                device = new DbAccountDeviceIdentity
                {
                    AccountName = normalizedAccount,
                    HwidHash = normalizedHwid,
                    FirstSeenAt = now
                };
                GameServer.Database.AddObject(device);
            }

            device.LastSeenAt = now;
            device.LastIp = ipAddress;
            device.LauncherVersion = launcherVersion;
            device.OperatingSystem = NormalizeOperatingSystem(operatingSystem);
            GameServer.Database.SaveObject(device);

            LatestDeviceByAccount[normalizedAccount] = DeviceCacheEntry.ForDevice(normalizedHwid);
            return device;
        }

        public static bool TryGetLatestHwid(string accountName, out string hwidHash)
        {
            hwidHash = null;
            string normalizedAccount = NormalizeAccountName(accountName);
            if (string.IsNullOrWhiteSpace(normalizedAccount))
                return false;

            if (LatestDeviceByAccount.TryGetValue(normalizedAccount, out DeviceCacheEntry cached))
            {
                hwidHash = cached.HwidHash;
                return cached.HasDevice;
            }

            DbAccountDeviceIdentity device = TraceSlowQuery(
                nameof(TryGetLatestHwid),
                $"account={normalizedAccount}",
                () => DOLDB<DbAccountDeviceIdentity>.SelectObjects(
                        DB.Column(nameof(DbAccountDeviceIdentity.AccountName)).IsEqualTo(normalizedAccount))
                    .OrderByDescending(x => x.LastSeenAt)
                    .FirstOrDefault(x => IsLauncherDevice(x.HwidHash)));

            if (device == null)
            {
                LatestDeviceByAccount[normalizedAccount] = DeviceCacheEntry.Missing;
                return false;
            }

            hwidHash = device.HwidHash;
            LatestDeviceByAccount[normalizedAccount] = DeviceCacheEntry.ForDevice(hwidHash);
            return true;
        }

        public static bool IsLauncherDevice(string hwidHash)
        {
            return !string.IsNullOrWhiteSpace(hwidHash)
                && !string.Equals(hwidHash.Trim(), "HWID Error", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(hwidHash.Trim(), WebsiteHwidHash, StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeOperatingSystem(string operatingSystem)
        {
            if (string.Equals(operatingSystem?.Trim(), WindowsOperatingSystem, StringComparison.OrdinalIgnoreCase))
                return WindowsOperatingSystem;

            if (string.Equals(operatingSystem?.Trim(), LinuxOperatingSystem, StringComparison.OrdinalIgnoreCase))
                return LinuxOperatingSystem;

            return null;
        }

        private static string NormalizeAccountName(string accountName)
        {
            return string.IsNullOrWhiteSpace(accountName) ? string.Empty : accountName.Trim().ToLowerInvariant();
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
                        "[ACCOUNT_DEVICE_SLOW_DB] {0} took {1}ms. {2}",
                        operation,
                        elapsedMs,
                        context);
                }
            }
        }

        private sealed class DeviceCacheEntry
        {
            public static readonly DeviceCacheEntry Missing = new DeviceCacheEntry(false, null);

            private DeviceCacheEntry(bool hasDevice, string hwidHash)
            {
                HasDevice = hasDevice;
                HwidHash = hwidHash;
            }

            public bool HasDevice { get; }
            public string HwidHash { get; }

            public static DeviceCacheEntry ForDevice(string hwidHash)
            {
                return new DeviceCacheEntry(true, hwidHash);
            }
        }
    }
}
