using System;
using System.Collections.Concurrent;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Cache for DbItemData objects to avoid repeated database queries during item creation.
    /// Unlike ItemTemplateCache, this caches dynamically-created item metadata (crafting, enhancement info).
    /// Caches both positive hits (item has data) and negative hits (item has no data) to avoid repeated queries.
    /// </summary>
    public static class ItemDataCache
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // Cache stores DbItemData or a sentinel value for "no data exists"
        private static readonly ConcurrentDictionary<string, CacheEntry> _cache = new();

        // Sentinel object to represent "this item has no DbItemData in database"
        private static readonly DbItemData _noDataSentinel = new DbItemData { Id_nb = "__NO_DATA__" };

        private static bool _initialized = false;

        private class CacheEntry
        {
            public DbItemData Data { get; set; }
            public bool IsNoData => Data == _noDataSentinel;
        }

        /// <summary>
        /// Loads all existing ItemData from the database into the cache.
        /// Should be called once at server startup.
        /// </summary>
        public static bool Init()
        {
            if (_initialized)
                return true;

            try
            {
                log.Info("Loading item data cache...");
                var allItemData = GameServer.Database.SelectAllObjects<DbItemData>();

                foreach (var itemData in allItemData)
                {
                    if (itemData != null && !string.IsNullOrEmpty(itemData.Id_nb))
                    {
                        _cache[itemData.Id_nb.ToLower()] = new CacheEntry { Data = itemData };
                    }
                }

                _initialized = true;
                log.Info($"Item data cache loaded: {_cache.Count} item metadata records");
                return true;
            }
            catch (Exception e)
            {
                log.Error("Failed to initialize item data cache", e);
                return false;
            }
        }

        /// <summary>
        /// Gets item data by item template ID. Returns cached value if available, otherwise queries database.
        /// Caches both positive and negative results to minimize DB queries.
        /// </summary>
        /// <param name="itemTemplateId">The item template ID (Id_nb)</param>
        /// <returns>The DbItemData object, or null if no data exists</returns>
        public static DbItemData GetItemData(string itemTemplateId)
        {
            if (string.IsNullOrEmpty(itemTemplateId))
                return null;

            string key = itemTemplateId.ToLower();

            // Try cache first
            if (_cache.TryGetValue(key, out var entry))
            {
                return entry.IsNoData ? null : entry.Data;
            }

            // Cache miss - query database
            var itemData = GameServer.Database.FindObjectByKey<DbItemData>(itemTemplateId);

            // Cache the result (even if null)
            var cacheEntry = new CacheEntry
            {
                Data = itemData ?? _noDataSentinel
            };
            _cache[key] = cacheEntry;

            if (itemData == null)
            {
                log.Debug($"ItemData cache miss (no data) for '{itemTemplateId}' - cached negative result");
            }
            else
            {
                log.Debug($"ItemData cache miss for '{itemTemplateId}' - loaded and cached from database");
            }

            return itemData;
        }

        /// <summary>
        /// Invalidates the cache entry for an item when its data is updated.
        /// Call this after saving/updating DbItemData to ensure fresh data is loaded.
        /// </summary>
        /// <param name="itemTemplateId">The item template ID to invalidate</param>
        public static void Invalidate(string itemTemplateId)
        {
            if (!string.IsNullOrEmpty(itemTemplateId))
            {
                _cache.TryRemove(itemTemplateId.ToLower(), out _);
            }
        }

        /// <summary>
        /// Updates the cache with new/modified DbItemData.
        /// Call this after creating or updating item data in the database.
        /// </summary>
        /// <param name="itemData">The updated item data</param>
        public static void Update(DbItemData itemData)
        {
            if (itemData == null || string.IsNullOrEmpty(itemData.Id_nb))
                return;

            string key = itemData.Id_nb.ToLower();
            _cache[key] = new CacheEntry { Data = itemData };
        }

        /// <summary>
        /// Clears the entire cache. Use when reloading item data.
        /// </summary>
        public static void Clear()
        {
            _cache.Clear();
            log.Info("ItemData cache cleared");
        }

        /// <summary>
        /// Gets cache statistics
        /// </summary>
        public static int Count => _cache.Count;

        /// <summary>
        /// Saves all modified (dirty) DbItemData objects in the cache to the database.
        /// Should be called during periodic world saves.
        /// </summary>
        /// <returns>Number of items saved</returns>
        public static int SaveDirtyItemData()
        {
            int savedCount = 0;

            try
            {
                foreach (var entry in _cache.Values)
                {
                    // Skip sentinel "no data" entries
                    if (entry.IsNoData)
                        continue;

                    var itemData = entry.Data;

                    // Only save if marked as dirty and persisted
                    if (itemData != null)
                    {
                        if (itemData.Deleted)
                        {
                            // Remove from cache first
                            _cache.TryRemove(itemData.Id_nb.ToLower(), out _);

                            // Only delete from database if it was actually persisted
                            if (itemData.IsPersisted)
                            {
                                log.Info($"Deleting ItemData '{itemData.Id_nb}' from database and cache");
                                GameServer.Database.DeleteObject(itemData);
                            }
                            else
                            {
                                log.Debug($"Removing non-persisted ItemData '{itemData.Id_nb}' from cache only");
                            }
                        }
                        else if (itemData.Dirty && itemData.IsPersisted)
                        {
                            GameServer.Database.SaveObject(itemData);
                            savedCount++;
                        }
                    }
                }

                if (savedCount > 0)
                    log.Info($"Saved {savedCount} modified ItemData objects from cache");
            }
            catch (Exception e)
            {
                log.Error("Error saving dirty ItemData from cache", e);
            }

            return savedCount;
        }
    }
}