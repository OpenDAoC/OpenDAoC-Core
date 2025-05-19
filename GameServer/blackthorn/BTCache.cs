using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public static class BTCache
    {
        private static IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());

        public static T Get<T>(string key)
        {
            var current = _cache.Get<T>(key);
            return current;
        }
        public static T GetOrUpdate<T>(string key, Func<T> func, long seconds)
        {
            var current = _cache.Get<T>(key);
            if (!object.Equals(current, default(T))) return current;
            var res = func();
            _cache.Set(key, res, DateTimeOffset.UtcNow.AddSeconds(seconds));
            return res;
        }

        public static T Update<T>(string key, Func<T, T> func, long seconds)
        {
            var current = _cache.Get<T>(key); 
            var res = func(current);
            _cache.Set(key, res, DateTimeOffset.UtcNow.AddSeconds(seconds));
            return res;
        }
        public static T Set<T>(string key, Func<T> func, long seconds)
        {
            var res = func();
            _cache.Set(key, res, DateTimeOffset.UtcNow.AddSeconds(seconds));
            return res;
        }
        public static void  Remove(string key)
        { 
            _cache.Remove(key); 
        }

    }
}
