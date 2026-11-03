using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StackExchange.Redis;

namespace DOL.GS.Services
{
    /// <summary>
    /// Service for managing Redis operations, specifically for list management
    /// </summary>
    public static class RedisManager
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static IConnectionMultiplexer _connection;
        private static IDatabase _database;
        private static readonly object _lockObject = new object();
        private static bool _isInitialized = false;

        /// <summary>
        /// Initialize the Redis connection
        /// </summary>
        static RedisManager()
        {
           // InitializeConnection();
        }

        /// <summary>
        /// Initialize Redis connection with configuration from environment variables
        /// </summary>
        public static void InitializeConnection()
        {
            if (_isInitialized)
                return;
            var connectionString = ServerProperties.Properties.REDIS_URL;
            if (string.IsNullOrEmpty(connectionString))
            {
                log.Error($"Redis connection string is empty,  redis persistence will not work!");
                _isInitialized = true;
                return;
            }

            lock (_lockObject)
            {
                if (_isInitialized)
                    return;

                try
                { 
                    log.Info("Initializing RedisManager");

                    // Get Redis connection details from environment variables 


                   // var password = Environment.GetEnvironmentVariable("REDIS_PASSWORD");
                    var database = "0";// Environment.GetEnvironmentVariable("REDIS_DATABASE") ?? "0";



                    // Build connection string 
                    
                    var configurationOptions = ConfigurationOptions.Parse(connectionString);
                    
                    /*
                    if (!string.IsNullOrEmpty(password))
                    {
                        configurationOptions.Password = password;
                    }*/

                    configurationOptions.AbortOnConnectFail = false;
                    configurationOptions.ConnectRetry = 3;
                    configurationOptions.ConnectTimeout = 5000;
                    configurationOptions.SyncTimeout = 1000;

                    // Create connection redis://localhost:6379:6379/Interactive
                    _connection = ConnectionMultiplexer.Connect(configurationOptions); 
                    _database = _connection.GetDatabase(int.Parse(database));

                    log.Info($"RedisManager initialized successfully - Connected to connectionString, Database: {database}");
                    _isInitialized = true;
                }
                catch (Exception ex)
                {
                    log.Error("Failed to initialize Redis connection", ex);
                    throw;
                }
            }
        }

        /// <summary>
        /// Ensure Redis is connected and available
        /// </summary>
        private static void EnsureConnection()
        {
            if (!_isInitialized || _connection == null || !_connection.IsConnected)
            {
                InitializeConnection();
            }
        }

        /// <summary>
        /// Add an item to the beginning of a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <param name="value">The value to add</param>
        /// <param name="maxLength">Optional maximum length - if provided, the list will be trimmed to this size after adding</param>
        /// <returns>The new length of the list after adding</returns>
        public static async Task<long> AddToListAsync(string key, string value, int? maxLength = null)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (value == null)
                throw new ArgumentException("Value cannot be null", nameof(value));

            try
            {
                EnsureConnection();

                // Add to the beginning of the list (LPUSH)
                var length = await _database.ListLeftPushAsync(key, value).ConfigureAwait(false);

                // Trim if max length is specified
                if (maxLength.HasValue && maxLength.Value > 0)
                {
                    await _database.ListTrimAsync(key, 0, maxLength.Value - 1).ConfigureAwait(false);
                    // Return the actual length after trimming
                    length = Math.Min(length, maxLength.Value);
                }

                //log.Debug($"Added item to Redis list '{key}'. New length: {length}");
                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding item to Redis list '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Add an item to the beginning of a Redis list (synchronous version)
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <param name="value">The value to add</param>
        /// <param name="maxLength">Optional maximum length - if provided, the list will be trimmed to this size after adding</param>
        /// <returns>The new length of the list after adding</returns>
        public static long AddToList(string key, string value, int? maxLength = null, bool fireAndForget = false)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
            {
                log.Info($"Redis url is null, AddToList returning empty");
                return 0;
            }

            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (value == null)
                throw new ArgumentException("Value cannot be null", nameof(value));

            CommandFlags flags = fireAndForget ? CommandFlags.FireAndForget : CommandFlags.None;

            try
            {
                EnsureConnection();

                // Add to the beginning of the list (LPUSH)
                var length = _database.ListLeftPush(key, value, flags: flags);

                // Trim if max length is specified
                if (maxLength.HasValue && maxLength.Value > 0)
                {
                    _database.ListTrim(key, 0, maxLength.Value - 1, flags);

                    // Return the actual length after trimming
                    if (!fireAndForget)
                        length = Math.Min(length, maxLength.Value);
                }

                //log.Debug($"Added item to Redis list '{key}'. New length: {length}");
                return fireAndForget ? 0 : length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding item to Redis list '{key}'", ex);

                if (fireAndForget)
                    return 0;

                throw;
            }
        }

        /// <summary>
        /// Adds an item to the beginning of a Redis list while removing any prior
        /// duplicates of the same value first.
        /// </summary>
        public static long AddToListUniqueFront(string key, string value, int? maxLength = null, bool fireAndForget = false)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
            {
                return 0;
            }

            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (value == null)
                throw new ArgumentException("Value cannot be null", nameof(value));

            CommandFlags flags = fireAndForget ? CommandFlags.FireAndForget : CommandFlags.None;

            try
            {
                EnsureConnection();

                _database.ListRemove(key, value, 0, flags);
                var length = _database.ListLeftPush(key, value, flags: flags);

                if (maxLength.HasValue && maxLength.Value > 0)
                {
                    _database.ListTrim(key, 0, maxLength.Value - 1, flags);

                    if (!fireAndForget)
                        length = Math.Min(length, maxLength.Value);
                }

                return fireAndForget ? 0 : length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding unique item to Redis list '{key}'", ex);

                if (fireAndForget)
                    return 0;

                throw;
            }
        }

        /// <summary>
        /// Add multiple items to the beginning of a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <param name="values">The values to add</param>
        /// <param name="maxLength">Optional maximum length - if provided, the list will be trimmed to this size after adding</param>
        /// <returns>The new length of the list after adding</returns>
        public static async Task<long> AddToListAsync(string key, IEnumerable<string> values, int? maxLength = null)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (values == null)
                throw new ArgumentException("Values cannot be null", nameof(values));

            var valueArray = values.ToArray();
            if (valueArray.Length == 0)
                return await GetListLengthAsync(key);

            try
            {
                EnsureConnection();

                // Convert to RedisValue array
                var redisValues = valueArray.Select(v => (RedisValue)v).ToArray();
                
                // Add all values to the beginning of the list (LPUSH)
                var length = await _database.ListLeftPushAsync(key, redisValues).ConfigureAwait(false);

                // Trim if max length is specified
                if (maxLength.HasValue && maxLength.Value > 0)
                {
                    await _database.ListTrimAsync(key, 0, maxLength.Value - 1).ConfigureAwait(false);
                    // Return the actual length after trimming
                    length = Math.Min(length, maxLength.Value);
                }

                log.Debug($"Added {valueArray.Length} items to Redis list '{key}'. New length: {length}");
                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding multiple items to Redis list '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Get all items from a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>List of items (newest first if added with AddToList methods)</returns>
        public static async Task<List<string>> GetListAsync(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));


            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL)) {
                //log.Info($"Redis url is null, GetListAsync returning empty");
                return new List<string>();
            }

            try
            {
                EnsureConnection();

                var values = await _database.ListRangeAsync(key).ConfigureAwait(false);
                var result = values.Select(v => v.ToString()).ToList();
                //log.Debug($"Retrieved {result.Count} items from Redis list '{key}'");
                return result;
            }
            catch (Exception ex)
            {
                //log.Error($"Error getting Redis list '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Get all items from a Redis list (synchronous version)
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>List of items (newest first if added with AddToList methods)</returns>
        public static List<string> GetList(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null  or empty", nameof(key));

            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
            {
                log.Info($"Redis url is null, GetListAsync returning empty");
                return new List<string>();
            }
            try
            {
                EnsureConnection();

                var values = _database.ListRange(key);
                var result = values.Select(v => v.ToString()).ToList();

                //log.Debug($"Retrieved {result.Count} items from Redis list '{key}'");
                return result;
            }
            catch (Exception ex)
            {
                //log.Error($"Error getting Redis list '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Get a range of items from a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <param name="start">Start index (0-based)</param>
        /// <param name="stop">Stop index (-1 means end of list)</param>
        /// <returns>List of items in the specified range</returns>
        public static async Task<List<string>> GetListRangeAsync(string key, long start = 0, long stop = -1)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                var values = await _database.ListRangeAsync(key, start, stop).ConfigureAwait(false);
                var result = values.Select(v => v.ToString()).ToList();

                //log.Debug($"Retrieved {result.Count} items from Redis list '{key}' (range {start}:{stop})");
                return result;
            }
            catch (Exception ex)
            {
                log.Error($"Error getting Redis list range '{key}' ({start}:{stop})", ex);
                throw;
            }
        }

        /// <summary>
        /// Get the length of a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>The length of the list</returns>
        public static async Task<long> GetListLengthAsync(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                var length = await _database.ListLengthAsync(key).ConfigureAwait(false);
                log.Debug($"Redis list '{key}' length: {length}");
                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error getting Redis list length '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Get the length of a Redis list (synchronous version)
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>The length of the list</returns>
        public static long GetListLength(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                var length = _database.ListLength(key);
                log.Debug($"Redis list '{key}' length: {length}");
                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error getting Redis list length '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Check if a Redis list exists
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>True if the list exists, false otherwise</returns>
        public static async Task<bool> ListExistsAsync(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                var exists = await _database.KeyExistsAsync(key).ConfigureAwait(false);
                log.Debug($"Redis list '{key}' exists: {exists}");
                return exists;
            }
            catch (Exception ex)
            {
                log.Error($"Error checking if Redis list exists '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Delete a Redis list
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <returns>True if the list was deleted, false if it didn't exist</returns>
        public static async Task<bool> DeleteListAsync(string key)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                var deleted = await _database.KeyDeleteAsync(key).ConfigureAwait(false);
                log.Debug($"Redis list '{key}' deleted: {deleted}");
                return deleted;
            }
            catch (Exception ex)
            {
                log.Error($"Error deleting Redis list '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Deletes a Redis list without creating an async state machine. This is used by
        /// synchronous cleanup paths such as autonomous-bot deletion.
        /// </summary>
        public static bool DeleteList(string key)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
                return false;

            try
            {
                EnsureConnection();
                bool deleted = _database.KeyDelete(key);
                if (log.IsDebugEnabled)
                    log.Debug($"Redis list '{key}' deleted: {deleted}");
                return deleted;
            }
            catch (Exception ex)
            {
                log.Error($"Error deleting Redis list '{key}'", ex);
                return false;
            }
        }

        public static bool TryIncrementCounterWithLeaderboard(string counterKey, string leaderboardKey, out long count)
        {
            count = 0;

            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL) ||
                string.IsNullOrEmpty(counterKey) ||
                string.IsNullOrEmpty(leaderboardKey))
            {
                return false;
            }

            try
            {
                EnsureConnection();

                RedisResult result = _database.ScriptEvaluate(
                    "local count = redis.call('INCR', KEYS[1]); redis.call('ZINCRBY', KEYS[2], ARGV[1], KEYS[1]); return count",
                    new RedisKey[] { counterKey, leaderboardKey },
                    new RedisValue[] { 1 });

                count = (long) result;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryIncrementCountersWithLeaderboard(IReadOnlyCollection<KeyValuePair<string, long>> deltas, string leaderboardKey)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL) ||
                string.IsNullOrEmpty(leaderboardKey) ||
                deltas == null ||
                deltas.Count == 0)
            {
                return false;
            }

            try
            {
                EnsureConnection();

                IBatch batch = _database.CreateBatch();
                List<Task> pending = new List<Task>(deltas.Count * 2);

                foreach (KeyValuePair<string, long> delta in deltas)
                {
                    if (string.IsNullOrEmpty(delta.Key) || delta.Value == 0)
                        continue;

                    pending.Add(batch.StringIncrementAsync(delta.Key, delta.Value));
                    pending.Add(batch.SortedSetIncrementAsync(leaderboardKey, delta.Key, delta.Value));
                }

                if (pending.Count == 0)
                    return true;

                batch.Execute();
                Task.WaitAll(pending.ToArray());
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error incrementing Redis counters for leaderboard '{leaderboardKey}'", ex);
                return false;
            }
        }

        public static bool TryGetSortedSetByRankWithScores(string key, int count, out List<KeyValuePair<string, long>> values)
        {
            values = new List<KeyValuePair<string, long>>();

            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL) ||
                string.IsNullOrEmpty(key) ||
                count <= 0)
            {
                return false;
            }

            try
            {
                EnsureConnection();

                SortedSetEntry[] entries = _database.SortedSetRangeByRankWithScores(
                    key,
                    0,
                    count - 1,
                    Order.Descending);

                foreach (SortedSetEntry entry in entries)
                {
                    values.Add(new KeyValuePair<string, long>(
                        entry.Element.ToString(),
                        Convert.ToInt64(entry.Score)));
                }

                return true;
            }
            catch
            {
                values = new List<KeyValuePair<string, long>>();
                return false;
            }
        }

        /// <summary>
        /// Adds an item to a Redis sorted set with the given score, refreshing its score if it
        /// already exists (so re-adding moves it to the front), then trims the set down to the
        /// newest <paramref name="maxLength"/> items by score.
        /// </summary>
        public static long AddToSortedSetWithExpiry(string key, string value, double score, int? maxLength = null)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
            {
                return 0;
            }

            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (value == null)
                throw new ArgumentException("Value cannot be null", nameof(value));

            try
            {
                EnsureConnection();

                _database.SortedSetAdd(key, value, score);
                long length = _database.SortedSetLength(key);

                if (maxLength.HasValue && maxLength.Value > 0 && length > maxLength.Value)
                {
                    _database.SortedSetRemoveRangeByRank(key, 0, length - maxLength.Value - 1);
                    length = maxLength.Value;
                }

                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding item to Redis sorted set '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Adds multiple items to a Redis sorted set with a shared score, then trims the set to
        /// the newest <paramref name="maxLength"/> items when requested.
        /// </summary>
        public static async Task<long> AddToSortedSetWithExpiryAsync(
            string key,
            IEnumerable<string> values,
            double score,
            int? maxLength = null)
        {
            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL))
                return 0;

            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            if (values == null)
                throw new ArgumentNullException(nameof(values));

            SortedSetEntry[] entries = values
                .Where(value => value != null)
                .Select(value => new SortedSetEntry(value, score))
                .ToArray();

            if (entries.Length == 0)
                return 0;

            try
            {
                EnsureConnection();

                await _database.SortedSetAddAsync(key, entries).ConfigureAwait(false);
                long length = await _database.SortedSetLengthAsync(key).ConfigureAwait(false);

                if (maxLength.HasValue && maxLength.Value > 0 && length > maxLength.Value)
                {
                    await _database.SortedSetRemoveRangeByRankAsync(key, 0, length - maxLength.Value - 1).ConfigureAwait(false);
                    length = maxLength.Value;
                }

                return length;
            }
            catch (Exception ex)
            {
                log.Error($"Error adding items to Redis sorted set '{key}'", ex);
                throw;
            }
        }

        /// <summary>
        /// Returns the newest items in a Redis sorted set (highest score first). Any items with a
        /// score below <paramref name="minScore"/> are treated as expired and removed first.
        /// </summary>
        public static List<string> GetSortedSetByScoreDescending(string key, double minScore, int? maxCount = null)
        {
            var values = new List<string>();

            if (string.IsNullOrEmpty(ServerProperties.Properties.REDIS_URL) || string.IsNullOrEmpty(key))
            {
                return values;
            }

            try
            {
                EnsureConnection();

                _database.SortedSetRemoveRangeByScore(key, double.NegativeInfinity, minScore, Exclude.Stop);

                long stop = maxCount.HasValue && maxCount.Value > 0 ? maxCount.Value - 1 : -1;
                SortedSetEntry[] entries = _database.SortedSetRangeByRankWithScores(key, 0, stop, Order.Descending);
                foreach (SortedSetEntry entry in entries)
                {
                    values.Add(entry.Element.ToString());
                }

                return values;
            }
            catch (Exception ex)
            {
                log.Error($"Error reading Redis sorted set '{key}'", ex);
                return values;
            }
        }

        /// <summary>
        /// Trim a Redis list to keep only the specified range
        /// </summary>
        /// <param name="key">The Redis list key</param>
        /// <param name="start">Start index (0-based)</param>
        /// <param name="stop">Stop index</param>
        /// <returns>Task representing the operation</returns>
        public static async Task TrimListAsync(string key, long start, long stop)
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException("Key cannot be null or empty", nameof(key));

            try
            {
                EnsureConnection();

                await _database.ListTrimAsync(key, start, stop).ConfigureAwait(false);
                log.Debug($"Trimmed Redis list '{key}' to range {start}:{stop}");
            }
            catch (Exception ex)
            {
                log.Error($"Error trimming Redis list '{key}' ({start}:{stop})", ex);
                throw;
            }
        }

        /// <summary>
        /// Close the Redis connection
        /// </summary>
        public static void Dispose()
        {
            try
            {
                if (_connection != null)
                {
                    _connection.Close();
                    _connection.Dispose();
                    log.Info("Redis connection closed");
                }
            }
            catch (Exception ex)
            {
                log.Error("Error disposing Redis connection", ex);
            }
            finally
            {
                _connection = null;
                _database = null;
                _isInitialized = false;
            }
        }

        /// <summary>
        /// Check if Redis is connected
        /// </summary>
        /// <returns>True if connected, false otherwise</returns>
        public static bool IsConnected => _connection?.IsConnected ?? false;
    }
} 
