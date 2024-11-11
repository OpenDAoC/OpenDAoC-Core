using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class BTCache
    {
        private static IMemoryCache _cache = null;
        public static T GetOrUpdate<T>(string key, Func<T> func, long seconds)
        {
            if (_cache == null)
            {
                _cache = new MemoryCache(new MemoryCacheOptions());
            }
            var current = _cache.Get<T>(key);
            if (!object.Equals(current, default(T))) return current;
            var res = func();
            _cache.Set(key, res, DateTimeOffset.UtcNow.AddSeconds(seconds));
            return res;
        }

    }
}
