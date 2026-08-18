using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class Launcher
    {
        public static ConcurrentDictionary<string, int> AccountXVersion = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        private static readonly HttpClient _httpClient = new HttpClient();
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Cache state — no IDisposable allocations, no GC pressure
        private static readonly SemaphoreSlim _fetchLock = new SemaphoreSlim(1, 1);
        private static volatile int _cachedVersion = 0;
        private static DateTime _cacheExpiry = DateTime.MinValue;
        private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

        private static string ExtractVersionFromLatestManifest(string manifest)
        {
            if (string.IsNullOrWhiteSpace(manifest)) return null;

            using var reader = new StringReader(manifest);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                // A BOM may be present before the first YAML key. Keep indentation
                // intact so nested version keys are not mistaken for the top-level one.
                if (line.Length > 0 && line[0] == '\uFEFF')
                    line = line.Substring(1);

                if (line.Length == 0 || char.IsWhiteSpace(line[0]))
                    continue;

                int separator = line.IndexOf(':');
                if (separator <= 0 || !string.Equals(line.Substring(0, separator), "version", StringComparison.Ordinal))
                    continue;

                string version = line.Substring(separator + 1).Trim();
                int commentStart = version.IndexOf(" #", StringComparison.Ordinal);
                if (commentStart >= 0)
                    version = version.Substring(0, commentStart).Trim();

                if (version.Length >= 2 &&
                    ((version[0] == '\'' && version[version.Length - 1] == '\'') ||
                     (version[0] == '"' && version[version.Length - 1] == '"')))
                {
                    version = version.Substring(1, version.Length - 2).Trim();
                }

                return version;
            }

            return null;
        }

        public static void UpdateAccountVersion(string account, int version)
        {
            AccountXVersion.AddOrUpdate(account, version, (key, oldVal) => version);
        }

        public static int GetAccountVersion(string account)
        {
            AccountXVersion.TryGetValue(account, out int version);
            return version;
        }

        /// <summary>
        /// Parses a version string (e.g. "0.11.9" or "1.2.3") into a comparable integer
        /// using the formula: major * 1_000_000 + minor * 1_000 + patch.
        /// Supports up to 999 per segment, ensuring correct ordering for any realistic version.
        /// Examples: "0.0.1" -> 1, "0.1.0" -> 1000, "0.11.9" -> 11009, "0.100.0" -> 100000, "1.0.0" -> 1000000
        /// </summary>
        public static int ParseVersion(string versionStr)
        {
            if (string.IsNullOrEmpty(versionStr)) return 0;
            var parts = versionStr.Trim().Split('.');
            int major = parts.Length > 0 && int.TryParse(parts[0], out int maj) ? maj : 0;
            int minor = parts.Length > 1 && int.TryParse(parts[1], out int min) ? min : 0;
            int patch = parts.Length > 2 && int.TryParse(parts[2], out int pat) ? pat : 0;
            return major * 1_000_000 + minor * 1_000 + patch;
        }

        /// <summary>
        /// Formats a parsed version integer back into a human-readable version string.
        /// Inverse of ParseVersion: reconstructs "X.Y.Z" from the encoded integer.
        /// Examples: 1 -> "0.0.1", 1000 -> "0.1.0", 11009 -> "0.11.9", 1000000 -> "1.0.0"
        /// </summary>
        public static string FormatVersion(int versionCode)
        {
            if (versionCode <= 0) return "0.0.0";
            int major = versionCode / 1_000_000;
            int minor = (versionCode % 1_000_000) / 1_000;
            int patch = versionCode % 1_000;
            return $"{major}.{minor}.{patch}";
        }

        /// <summary>
        /// Returns the latest launcher version, fetching from the patch server if the cache has expired.
        /// Concurrent callers block on a single in-flight request rather than firing multiple HTTP calls.
        /// On fetch error the last known good value is returned instead of 0.
        /// </summary>
        public static async Task<int> GetLatestLauncherVersion()
        {
            // Fast path: serve from cache without taking the lock
            if (_cachedVersion != 0 && DateTime.UtcNow < _cacheExpiry)
                return _cachedVersion;

            await _fetchLock.WaitAsync();
            try
            {
                // Re-check inside lock — another thread may have refreshed while we waited
                if (_cachedVersion != 0 && DateTime.UtcNow < _cacheExpiry)
                    return _cachedVersion;

                var result = await _httpClient.GetStringAsync("https://patch.blackthorn-daoc.com/latest.yml");
                log.Info($"Launcher manifest response: {result}");

                string versionString = ExtractVersionFromLatestManifest(result);
                if (string.IsNullOrEmpty(versionString))
                {
                    log.Error($"Launcher manifest missing top-level version field. Response: {result}");
                    return _cachedVersion; // return stale value rather than 0
                }

                int version = ParseVersion(versionString);
                if (version <= 0)
                {
                    log.Error($"Launcher manifest contains an invalid version field: {versionString}. Response: {result}");
                    return _cachedVersion; // return stale value rather than 0
                }

                log.Info($"Parsed launcher version: {versionString} -> {version}");
                _cacheExpiry = DateTime.UtcNow.Add(CacheDuration);
                _cachedVersion = version;
                return version;
            }
            catch (Exception ex)
            {
                log.Error($"GetLatestLauncherVersion error: {ex.Message}");
                return _cachedVersion; // return stale value rather than 0
            }
            finally
            {
                _fetchLock.Release();
            }
        }
    }
}
