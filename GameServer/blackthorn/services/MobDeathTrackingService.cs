using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.ServerProperties;

namespace DOL.GS.Services
{
    /// <summary>
    /// Service for tracking mob deaths with rolling daily windows
    /// Used to identify rare mobs for exploration item drops
    /// </summary>
    public sealed class MobDeathTrackingService : GameServiceBase
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        // Temporary kill switch: prevents all MobDeathStats reads and writes.
        private static readonly bool _temporarilyDisabled = true;
        
        // Ring buffer for daily data
        private const int MAX_DAYS = 30;
        private static DailyBucket[] _dailyBuckets = new DailyBucket[MAX_DAYS];
        private static int _currentDayIndex = 0;
        private static DateTime _currentDate = DateTime.UtcNow.Date;
        private static bool _isInitialized = false;
        private static readonly object _lockObject = new object();
        
        // Cache for rare mob calculations
        private static readonly ConcurrentDictionary<ushort, HashSet<string>> _rareMobCache = new ConcurrentDictionary<ushort, HashSet<string>>();

        // Dirty flag to skip cache refresh when no data has changed
        private static volatile bool _cacheNeedsRefresh = false;

        // Timing for periodic tasks (using GameLoop time)
        private static long _lastPersistenceTick = 0;
        private static long _lastCacheRefreshTick = 0;
        private static long _lastMidnightCheckTick = 0;
        
        // Intervals in milliseconds
        private const int PERSISTENCE_INTERVAL_MS = 30 * 60 * 1000; // 60 * 1000 = minutes
        private const int CACHE_REFRESH_INTERVAL_MS = 5 * 60 * 1000; 
        private const int MIDNIGHT_CHECK_INTERVAL_MS = 60 * 1000;

        private class DailyBucket
        {
            public DateTime Date { get; set; }
            public ConcurrentDictionary<string, int> Deaths { get; set; } = new ConcurrentDictionary<string, int>();
        }

        public static MobDeathTrackingService Instance { get; }

        static MobDeathTrackingService()
        {
            Instance = new();
        }

        /// <summary>
        /// Initialize the MobDeathTrackingService
        /// </summary>
        public static void Init()
        {
            if (_temporarilyDisabled)
            {
                log.Info("MobDeathTrackingService is temporarily disabled; MobDeathStats will not be accessed");
                return;
            }

            if (!Properties.MOB_DEATH_TRACKING_ENABLED)
            {
                log.Info("MobDeathTrackingService is disabled via server properties");
                return;
            }
            
            if (_isInitialized)
                return;
                
            lock (_lockObject)
            {
                if (_isInitialized)
                    return;
                    
                try
                {
                    log.Info("Initializing MobDeathTrackingService");
                    
                    // Load existing data from database
                    LoadFromDatabase();

                    // Initialize timing
                    long currentTime = GameLoop.GameLoopTime;
                    _lastPersistenceTick = currentTime;
                    _lastCacheRefreshTick = currentTime;
                    _lastMidnightCheckTick = currentTime;

                    // Initial cache refresh
                    _cacheNeedsRefresh = true;
                    RefreshRareMobCache();
                    _cacheNeedsRefresh = false;
                    
                    _isInitialized = true;
                    log.Info($"MobDeathTrackingService initialized with {Properties.MOB_DEATH_WINDOW_DAYS}-day rolling window");
                }
                catch (Exception ex)
                {
                    log.Error("Failed to initialize MobDeathTrackingService", ex);
                    throw;
                }
            }
        }
        
        /// <summary>
        /// Called by the GameLoop to update the service
        /// </summary>
        public override void Tick()
        {
            if (!_isInitialized || !Properties.MOB_DEATH_TRACKING_ENABLED)
                return;

            try
            {
                long currentTime = GameLoop.GameLoopTime;
                
                // Check for midnight rollover (every minute)
                if (currentTime - _lastMidnightCheckTick >= MIDNIGHT_CHECK_INTERVAL_MS)
                {
                    CheckDateRollover();
                    _lastMidnightCheckTick = currentTime;
                }

                // Check for cache refresh (every 5 minutes) - only if data has changed
                if (currentTime - _lastCacheRefreshTick >= CACHE_REFRESH_INTERVAL_MS)
                {
                    if (_cacheNeedsRefresh)
                    {
                        RefreshRareMobCache();
                        _cacheNeedsRefresh = false;
                    }
                    _lastCacheRefreshTick = currentTime;
                }

                // Check for database persistence (every 30 minutes)
                if (currentTime - _lastPersistenceTick >= PERSISTENCE_INTERVAL_MS)
                {
                    PersistCurrentBucket();
                    _lastPersistenceTick = currentTime;
                }
            }
            catch (Exception ex)
            {
                log.Error("Error in MobDeathTrackingService.Tick", ex);
            }
        }

        /// <summary>
        /// Record a mob death from a GameNPC object
        /// </summary>
        public static void RecordDeath(GameNPC npc, Zone zone)
        {
            if (npc == null || zone == null || npc is GameSummonedPet)
                return;

            RecordDeath(zone.ID, npc.Name, npc.IsNamed);
        }
        
        /// <summary>
        /// Record a mob death
        /// </summary>
        public static void RecordDeath(ushort zoneId, string mobName, bool isNamed = false)
        {
            if (!_isInitialized || string.IsNullOrEmpty(mobName))
                return;

            // Ensure current bucket exists
            if (_dailyBuckets[_currentDayIndex] == null)
            {
                _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = DateTime.UtcNow.Date };
            }

            // Use different key format for named vs non-named mobs
            var key = isNamed ?
                $"{zoneId}:NAMED:{NormalizeName(mobName)}" :
                $"{zoneId}:{NormalizeName(mobName)}";
            _dailyBuckets[_currentDayIndex].Deaths.AddOrUpdate(key, 1, (_, count) => count + 1);

            // Mark cache as needing refresh since data changed
            _cacheNeedsRefresh = true;
        }
        
        /// <summary>
        /// Check if a mob is considered rare in the specified zone
        /// </summary>
        public static bool IsRareMob(ushort zoneId, string mobName)
        {
            // If exploration rare mob only is disabled, all mobs can drop
            if (!Properties.EXPLORATION_RARE_MOB_ONLY)
                return true;
                
            if (!_isInitialized || string.IsNullOrEmpty(mobName))
                return false;
            
            // Fast O(1) cache lookup
            if (_rareMobCache.TryGetValue(zoneId, out var rareMobs))
            {
                var normalizedName = NormalizeName(mobName);
                // If we have data for this zone, check if mob is in the rare list
                // Empty rareMobs means no mobs qualified as rare in this zone
                return rareMobs != null && rareMobs.Contains(normalizedName);
            }
            
            return false;
        }

        /// <summary>
        /// Get rare mobs for a specific zone (for admin commands)
        /// </summary>
        public static List<string> GetRareMobsInZone(ushort zoneId)
        {
            if (!_isInitialized)
                return new List<string>();
                
            var windowDays = Properties.MOB_DEATH_WINDOW_DAYS;
            var counts = GetMobCountsForZone(zoneId, windowDays);
            var percentile = Properties.EXPLORATION_RARE_MOB_PERCENTILE;
            
            if (counts.Count == 0)
                return new List<string>();
                
            // For admin command, sorting is acceptable since it's rarely called
            // Sort by death count and take the bottom percentile
            var sortedCounts = counts.OrderBy(kvp => kvp.Value).ToList();
            var takeCount = Math.Max(1, (counts.Count * percentile) / 100);
            
            return sortedCounts.Take(takeCount).Select(kvp => kvp.Key).ToList();
        }
        
        /// <summary>
        /// Get statistics for monitoring
        /// </summary>
        public static string GetStatistics()
        {
            if (!_isInitialized)
                return "Service not initialized";
                
            int totalDeaths = 0;
            var uniqueMobs = new HashSet<string>();
            var zones = new HashSet<ushort>();
            
            foreach (var bucket in _dailyBuckets.Where(b => b != null))
            {
                foreach (var kvp in bucket.Deaths)
                {
                    totalDeaths += kvp.Value;
                    uniqueMobs.Add(kvp.Key);
                    
                    var parts = kvp.Key.Split(':');
                    if (parts.Length >= 1 && ushort.TryParse(parts[0], out ushort zone))
                    {
                        zones.Add(zone);
                    }
                }
            }
            
            return $"Tracking {uniqueMobs.Count} mobs across {zones.Count} zones, {totalDeaths} total deaths in memory";
        }
        
        /// <summary>
        /// Force refresh cache (admin command)
        /// </summary>
        public static void ForceRefreshCache()
        {
            _cacheNeedsRefresh = true;
            RefreshRareMobCache();
            _cacheNeedsRefresh = false;
            _lastCacheRefreshTick = GameLoop.GameLoopTime;
            log.Info("Rare mob cache manually refreshed");
        }
        
        /// <summary>
        /// Refresh the rare mob cache for all zones
        /// </summary>
        private static void RefreshRareMobCache()
        {
            try
            {
                log.Debug("Refreshing rare mob cache");
                var startTime = DateTime.UtcNow;

                var windowDays = Properties.MOB_DEATH_WINDOW_DAYS;
                var percentile = Properties.EXPLORATION_RARE_MOB_PERCENTILE;
                var cutoffDate = DateTime.UtcNow.Date.AddDays(-windowDays);

                // Single-pass aggregation: O(buckets × deaths) instead of O(zones × buckets × deaths)
                var zoneCounts = new Dictionary<ushort, Dictionary<string, int>>();

                foreach (var bucket in _dailyBuckets)
                {
                    if (bucket == null || bucket.Date < cutoffDate)
                        continue;

                    foreach (var kvp in bucket.Deaths)
                    {
                        var key = kvp.Key;
                        var firstColonIndex = key.IndexOf(':');

                        if (firstColonIndex < 0 || !ushort.TryParse(key.Substring(0, firstColonIndex), out ushort zoneId))
                            continue;

                        // Skip named mobs - check for ":NAMED:" pattern using character comparison
                        if (key.Length > firstColonIndex + 6 &&
                            key[firstColonIndex + 1] == 'N' &&
                            key[firstColonIndex + 2] == 'A' &&
                            key[firstColonIndex + 3] == 'M' &&
                            key[firstColonIndex + 4] == 'E' &&
                            key[firstColonIndex + 5] == 'D' &&
                            key[firstColonIndex + 6] == ':')
                        {
                            continue;
                        }

                        var mobName = key.Substring(firstColonIndex + 1);

                        if (!zoneCounts.TryGetValue(zoneId, out var mobCounts))
                        {
                            mobCounts = new Dictionary<string, int>();
                            zoneCounts[zoneId] = mobCounts;
                        }

                        mobCounts[mobName] = mobCounts.GetValueOrDefault(mobName, 0) + kvp.Value;
                    }
                }

                var newCache = new ConcurrentDictionary<ushort, HashSet<string>>();

                foreach (var zoneKvp in zoneCounts)
                {
                    var mobCounts = zoneKvp.Value;

                    if (mobCounts.Count >= 5)
                    {
                        var sortedCounts = mobCounts.OrderBy(kvp => kvp.Value).ToList();
                        var takeCount = Math.Max(1, (mobCounts.Count * percentile) / 100);
                        var rareMobs = new HashSet<string>(sortedCounts.Take(takeCount).Select(kvp => kvp.Key));

                        newCache[zoneKvp.Key] = rareMobs;
                    }
                }

                _rareMobCache.Clear();
                foreach (var kvp in newCache)
                {
                    _rareMobCache[kvp.Key] = kvp.Value;
                }

                var elapsed = (DateTime.UtcNow - startTime).TotalMilliseconds;
                log.Info($"Rare mob cache refreshed in {elapsed:F1}ms for {newCache.Count} zones");
            }
            catch (Exception ex)
            {
                log.Error("Error refreshing rare mob cache", ex);
            }
        }
        
        /// <summary>
        /// Shutdown the service and save data
        /// </summary>
        public static void Shutdown()
        {
            if (!_isInitialized)
                return;
                
            try
            {
                log.Info("Shutting down MobDeathTrackingService");
                
                // Save current data
                PersistCurrentBucket();
                
                _isInitialized = false;
                
                log.Info("MobDeathTrackingService shut down successfully");
            }
            catch (Exception ex)
            {
                log.Error("Error shutting down MobDeathTrackingService", ex);
            }
        }
        
        /// <summary>
        /// Handle server startup event
        /// </summary>
        [ScriptLoadedEvent]
        public static void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            Init();
        }
        
        /// <summary>
        /// Handle server shutdown event
        /// </summary>
        [GameServerStoppedEvent]
        public static void OnServerStopped(DOLEvent e, object sender, EventArgs args)
        {
            Shutdown();
        }
        
        /// <summary>
        /// Check if the service is initialized
        /// </summary>
        public static bool IsInitialized => _isInitialized;
        
        /// <summary>
        /// Get the tracking window start time
        /// </summary>
        public static DateTime TrackingWindowStart => DateTime.UtcNow.Date.AddDays(-Properties.MOB_DEATH_WINDOW_DAYS);
        
        #region Private Helper Methods
        
        /// <summary>
        /// Get mob death counts for a zone within the specified window
        /// </summary>
        private static Dictionary<string, int> GetMobCountsForZone(ushort zoneId, int days, bool excludeNamed = false)
        {
            var results = new Dictionary<string, int>();
            var cutoffDate = DateTime.UtcNow.Date.AddDays(-days);

            foreach (var bucket in _dailyBuckets.Where(b => b != null && b.Date >= cutoffDate))
            {
                var prefix = $"{zoneId}:";
                var namedPrefix = $"{zoneId}:NAMED:";

                foreach (var kvp in bucket.Deaths.Where(k => k.Key.StartsWith(prefix)))
                {
                    // Skip named mobs if excludeNamed is true
                    if (excludeNamed && kvp.Key.StartsWith(namedPrefix))
                        continue;

                    var mobName = kvp.Key.StartsWith(namedPrefix) ?
                        kvp.Key.Substring(namedPrefix.Length) :
                        kvp.Key.Substring(prefix.Length);

                    results[mobName] = results.GetValueOrDefault(mobName, 0) + kvp.Value;
                }
            }

            return results;
        }
        
        /// <summary>
        /// Handle date rollover at midnight
        /// </summary>
        private static void CheckDateRollover()
        {
            var today = DateTime.UtcNow.Date;
            if (_currentDate < today)
            {
                lock (_lockObject)
                {
                    if (_currentDate < today) // Double-check after acquiring lock
                    {
                        // Save yesterday's data before rolling over
                        if (_dailyBuckets[_currentDayIndex] != null)
                        {
                            Task.Run(() => PersistBucket(_dailyBuckets[_currentDayIndex]));
                        }
                        
                        // Move to next bucket
                        _currentDayIndex = (_currentDayIndex + 1) % MAX_DAYS;

                        // Clear the old bucket's dictionary to help GC (this is 30-day-old data)
                        if (_dailyBuckets[_currentDayIndex] != null)
                        {
                            _dailyBuckets[_currentDayIndex].Deaths.Clear();
                        }

                        _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = today };
                        _currentDate = today;

                        log.Info($"Rolled over to new day: {today:yyyy-MM-dd}");

                        // Clean up old data from database
                        Task.Run(() => CleanupOldRecords());

                        // Mark cache for refresh since window data changed
                        _cacheNeedsRefresh = true;
                    }
                }
            }
            
            // Ensure current bucket exists
            if (_dailyBuckets[_currentDayIndex] == null)
            {
                _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = _currentDate };
            }
        }
        
        /// <summary>
        /// Normalize mob name for consistent tracking
        /// </summary>
        private static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return string.Empty;
                
            name = name.ToLowerInvariant().Trim();
            
            // Remove common articles
            string[] articles = { "a ", "an ", "the " };
            foreach (var article in articles)
            {
                if (name.StartsWith(article))
                {
                    name = name.Substring(article.Length);
                    break;
                }
            }
            
            return name.Trim();
        }
        
        /// <summary>
        /// Load data from database on startup
        /// </summary>
        private static void LoadFromDatabase()
        {
            try
            {
                log.Info("Loading mob death statistics from database");
                
                var cutoff = DateTime.UtcNow.Date.AddDays(-MAX_DAYS);
                var whereClause = DB.Column(nameof(DbMobDeathStats.Date)).IsGreaterThan(cutoff);
                var records = DOLDB<DbMobDeathStats>.SelectObjects(whereClause);
                
                if (records == null || records.Count == 0)
                {
                    log.Info("No existing death statistics found");
                    // Initialize today's bucket
                    _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = _currentDate };
                    return;
                }
                
                // Group by date and populate buckets
                int loadedDays = 0;
                int totalRecords = 0;
                
                foreach (var dateGroup in records.GroupBy(r => r.Date.Date))
                {
                    var bucketIndex = GetBucketIndexForDate(dateGroup.Key);
                    if (bucketIndex >= 0)
                    {
                        var bucket = new DailyBucket { Date = dateGroup.Key };
                        
                        foreach (var record in dateGroup)
                        {
                            // Reconstruct the correct key format based on IsNamed flag
                            var key = record.IsNamed ?
                                $"{record.ZoneId}:NAMED:{NormalizeName(record.MobName)}" :
                                $"{record.ZoneId}:{NormalizeName(record.MobName)}";
                            bucket.Deaths[key] = record.Deaths;
                            totalRecords++;
                        }
                        
                        _dailyBuckets[bucketIndex] = bucket;
                        loadedDays++;
                    }
                }
                
                // Ensure today's bucket exists
                if (_dailyBuckets[_currentDayIndex] == null)
                {
                    _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = _currentDate };
                }
                
                log.Info($"Loaded {totalRecords} death records for {loadedDays} days from database");
            }
            catch (Exception ex)
            {
                log.Error("Error loading from database", ex);
                // Initialize today's bucket even if load failed
                _dailyBuckets[_currentDayIndex] = new DailyBucket { Date = _currentDate };
            }
        }
        
        /// <summary>
        /// Persist current bucket to database
        /// </summary>
        private static void PersistCurrentBucket()
        {
            var bucket = _dailyBuckets[_currentDayIndex];
            if (bucket != null && bucket.Deaths.Count > 0)
            {
                Task.Run(() => PersistBucket(bucket));
            }
        }
        
        /// <summary>
        /// Persist a specific bucket to database
        /// </summary>
        private static void PersistBucket(DailyBucket bucket)
        {
            try
            {
                log.Debug($"Persisting death statistics for {bucket.Date:yyyy-MM-dd}");
                
                var records = new List<DbMobDeathStats>();
                
                foreach (var kvp in bucket.Deaths)
                {
                    var parts = kvp.Key.Split(':');
                    bool isNamed = false;
                    string mobName;
                    ushort zoneId;

                    if (parts.Length == 3 && parts[1] == "NAMED")
                    {
                        // Format: "zoneId:NAMED:mobName"
                        if (!ushort.TryParse(parts[0], out zoneId))
                            continue;
                        isNamed = true;
                        mobName = parts[2];
                    }
                    else if (parts.Length == 2)
                    {
                        // Format: "zoneId:mobName"
                        if (!ushort.TryParse(parts[0], out zoneId))
                            continue;
                        isNamed = false;
                        mobName = parts[1];
                    }
                    else
                    {
                        // Invalid format, skip
                        continue;
                    }

                    records.Add(new DbMobDeathStats
                    {
                        ZoneId = zoneId,
                        MobName = mobName,
                        Date = bucket.Date,
                        Deaths = kvp.Value,
                        IsNamed = isNamed
                    });
                }
                
                if (records.Count == 0)
                    return;
                    
                // Delete existing records for this date first to avoid duplicates
                var whereClause = DB.Column(nameof(DbMobDeathStats.Date)).IsEqualTo(bucket.Date);
                var existingRecords = DOLDB<DbMobDeathStats>.SelectObjects(whereClause);
                
                if (existingRecords != null && existingRecords.Count > 0)
                {
                    // Batch delete all existing records for this date
                    try
                    {
                        GameServer.Database.DeleteObject(existingRecords);
                        log.Debug($"Batch deleted {existingRecords.Count} existing records for {bucket.Date:yyyy-MM-dd}");
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Failed to batch delete existing records for {bucket.Date:yyyy-MM-dd}", ex);
                        // Fall back to individual deletes if batch fails
                        foreach (var record in existingRecords)
                        {
                            try
                            {
                                GameServer.Database.DeleteObject(record);
                            }
                            catch (Exception delEx)
                            {
                                log.Error($"Failed to delete record for {record.MobName}", delEx);
                            }
                        }
                    }
                }
                
                // Batch insert new records
                try
                {
                    bool success = GameServer.Database.AddObject(records);
                    if (success)
                    {
                        log.Info($"Batch persisted {records.Count} death records for {bucket.Date:yyyy-MM-dd}");
                    }
                    else
                    {
                        log.Warn($"Batch persist returned false for {bucket.Date:yyyy-MM-dd}, falling back to individual inserts");
                        // Fall back to individual inserts if batch fails
                        int savedCount = 0;
                        foreach (var record in records)
                        {
                            try
                            {
                                if (GameServer.Database.AddObject(record))
                                    savedCount++;
                            }
                            catch (Exception ex)
                            {
                                log.Error($"Failed to save death record for {record.MobName} in zone {record.ZoneId}", ex);
                            }
                        }
                        log.Info($"Individually persisted {savedCount}/{records.Count} death records for {bucket.Date:yyyy-MM-dd}");
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to batch persist records for {bucket.Date:yyyy-MM-dd}", ex);
                    // Fall back to individual inserts if batch fails
                    int savedCount = 0;
                    foreach (var record in records)
                    {
                        try
                        {
                            if (GameServer.Database.AddObject(record))
                                savedCount++;
                        }
                        catch (Exception addEx)
                        {
                            log.Error($"Failed to save death record for {record.MobName} in zone {record.ZoneId}", addEx);
                        }
                    }
                    log.Info($"Individually persisted {savedCount}/{records.Count} death records for {bucket.Date:yyyy-MM-dd} after batch failure");
                }
            }
            catch (Exception ex)
            {
                log.Error($"Error persisting bucket for {bucket.Date}", ex);
            }
        }
        
        /// <summary>
        /// Clean up old records from database
        /// </summary>
        private static void CleanupOldRecords()
        {
            try
            {
                var cutoff = DateTime.UtcNow.Date.AddDays(-MAX_DAYS);
                log.Debug($"Cleaning up death records older than {cutoff:yyyy-MM-dd}");
                
                var whereClause = DB.Column(nameof(DbMobDeathStats.Date)).IsLessThan(cutoff);
                var oldRecords = DOLDB<DbMobDeathStats>.SelectObjects(whereClause);
                
                if (oldRecords != null && oldRecords.Count > 0)
                {
                    try
                    {
                        // Batch delete all old records
                        bool success = GameServer.Database.DeleteObject(oldRecords);
                        if (success)
                        {
                            log.Info($"Batch cleaned up {oldRecords.Count} old death records");
                        }
                        else
                        {
                            log.Warn($"Batch cleanup returned false, falling back to individual deletes");
                            // Fall back to individual deletes if batch fails
                            int deletedCount = 0;
                            foreach (var record in oldRecords)
                            {
                                try
                                {
                                    if (GameServer.Database.DeleteObject(record))
                                        deletedCount++;
                                }
                                catch (Exception ex)
                                {
                                    log.Error($"Failed to delete old record for {record.MobName}", ex);
                                }
                            }
                            log.Info($"Individually cleaned up {deletedCount}/{oldRecords.Count} old death records");
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Failed to batch delete old records", ex);
                        // Fall back to individual deletes if batch fails
                        int deletedCount = 0;
                        foreach (var record in oldRecords)
                        {
                            try
                            {
                                if (GameServer.Database.DeleteObject(record))
                                    deletedCount++;
                            }
                            catch (Exception delEx)
                            {
                                log.Error($"Failed to delete old record for {record.MobName}", delEx);
                            }
                        }
                        log.Info($"Individually cleaned up {deletedCount}/{oldRecords.Count} old death records after batch failure");
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error("Error cleaning up old records", ex);
            }
        }
        
        /// <summary>
        /// Get bucket index for a specific date
        /// </summary>
        private static int GetBucketIndexForDate(DateTime date)
        {
            var daysDiff = (DateTime.UtcNow.Date - date.Date).Days;
            if (daysDiff < 0 || daysDiff >= MAX_DAYS)
                return -1;
                
            return (_currentDayIndex - daysDiff + MAX_DAYS) % MAX_DAYS;
        }
        
        #endregion
    }
}
