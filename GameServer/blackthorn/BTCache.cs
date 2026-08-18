using Microsoft.Extensions.Caching.Memory;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace DOL.GS
{
    public static class BTCache
    {
        private static readonly MemoryCache _cache = new(new MemoryCacheOptions());
        private static readonly ConcurrentDictionary<string, long> _entryCountsByCategory = new(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, string> _categoryByCallerFile = new(StringComparer.Ordinal);

        public static int Count => _cache.Count;

        public static IReadOnlyList<KeyValuePair<string, long>> GetCategoryCounts()
        {
            return _entryCountsByCategory
                .Where(entry => entry.Value > 0)
                .OrderByDescending(entry => entry.Value)
                .ThenBy(entry => entry.Key, StringComparer.Ordinal)
                .ToArray();
        }

        public static T Get<T>(string key)
        {
            var current = _cache.Get<T>(key);
            return current;
        }
        public static T GetOrUpdate<T>(string key, Func<T> func, long seconds, [CallerFilePath] string callerFilePath = "")
        {
            var current = _cache.Get<T>(key);
            if (!object.Equals(current, default(T))) return current;
            var res = func();
            SetEntry(key, res, seconds, callerFilePath);
            return res;
        }

        public static T Update<T>(string key, Func<T, T> func, long seconds, [CallerFilePath] string callerFilePath = "")
        {
            var current = _cache.Get<T>(key); 
            var res = func(current);
            SetEntry(key, res, seconds, callerFilePath);
            return res;
        }
        public static T Set<T>(string key, Func<T> func, long seconds, [CallerFilePath] string callerFilePath = "")
        {
            var res = func();
            SetEntry(key, res, seconds, callerFilePath);
            return res;
        }
        public static void  Remove(string key)
        { 
            _cache.Remove(key); 
        }

        private static void SetEntry<T>(string key, T value, long seconds, string callerFilePath)
        {
            string category = GetCategory(callerFilePath);
            _entryCountsByCategory.AddOrUpdate(category, 1, static (_, count) => count + 1);

            try
            {
                MemoryCacheEntryOptions options = new MemoryCacheEntryOptions()
                    .SetAbsoluteExpiration(DateTimeOffset.UtcNow.AddSeconds(seconds))
                    .RegisterPostEvictionCallback(
                        static (_, _, _, state) => DecrementCategory((string)state),
                        category);

                _cache.Set(key, value, options);
            }
            catch
            {
                DecrementCategory(category);
                throw;
            }
        }

        private static string GetCategory(string callerFilePath)
        {
            return string.IsNullOrWhiteSpace(callerFilePath)
                ? "Unknown"
                : _categoryByCallerFile.GetOrAdd(callerFilePath, static path => Path.GetFileNameWithoutExtension(path));
        }

        private static void DecrementCategory(string category)
        {
            _entryCountsByCategory.AddOrUpdate(category, 0, static (_, count) => Math.Max(0, count - 1));
        }

    }
}
