using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class Launcher
    {
        public static ConcurrentDictionary<string, string> AccountXVersion = new ConcurrentDictionary<string, string>();

        private static IMemoryCache _cache;

        public static void UpdateAccountVersion(string account, string version)
        {
            AccountXVersion.AddOrUpdate(account, version,(key, oldVal) => version);
        }
        public static string GetAccountVersion(string account)
        {
            AccountXVersion.TryGetValue(account, out string version);
            return version;
        }
        private static HttpClient _httpClient = new HttpClient();

        public static async Task<string> GetLatestLauncherVersion()
        {
            if (_cache == null)
            {
                _cache = new MemoryCache(new MemoryCacheOptions());
            }
            string version = _cache.Get<string>("LAUNCHER_VERSION");
            if (string.IsNullOrEmpty(version))
            {
                if (_httpClient ==null)
                {
                    _httpClient = new HttpClient();
                }
                var result = await _httpClient.GetStringAsync("https://blackthorn-daoc.com/api/version");
                Console.WriteLine("Result is" + result);
                dynamic obj = Newtonsoft.Json.JsonConvert.DeserializeObject<dynamic>(result);
                version = obj.version;
                _cache.Set("LAUNCHER_VERSION", version, TimeSpan.FromMinutes(15));
            }
            return version;
        }
    }
}
