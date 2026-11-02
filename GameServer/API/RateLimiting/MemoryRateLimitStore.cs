using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// In-memory implementation of the rate limit store
    /// </summary>
    public class MemoryRateLimitStore : IRateLimitStore, IDisposable
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly Task<bool> Allowed = Task.FromResult(true);
        private static readonly Task<bool> Denied = Task.FromResult(false);
        private readonly RateLimitOptions _options;
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, RateLimitCounter>> _counters;
        private readonly Timer _cleanupTimer;

        public MemoryRateLimitStore(RateLimitOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _counters = new ConcurrentDictionary<string, ConcurrentDictionary<string, RateLimitCounter>>();
            
            // Set up a timer to clean up expired entries
            _cleanupTimer = new Timer(CleanupExpiredEntries, null, 
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        }

        public Task<bool> IsAllowedAsync(string clientId, string path)
        {
            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(path))
            {
                return Allowed;
            }
            // Get or create client dictionary
            var clientDictionary = _counters.GetOrAdd(clientId, 
                _ => new ConcurrentDictionary<string, RateLimitCounter>());

            // Get or create counter for this path
            var counter = clientDictionary.GetOrAdd(path, _ => CreateCounter(path));

            // Check if we're within the rate limit
            return counter.TryIncrement() ? Allowed : Denied;
        }

        private RateLimitCounter CreateCounter(string path)
        {
            // Find endpoint-specific limits or use defaults
            int limit = _options.DefaultLimit;
            int timeWindowSeconds = _options.DefaultTimeWindowSeconds;

            int longestMatchLength = -1;

            // Use the most specific configured prefix. This makes
            // /internal/session/validate override the general /internal
            // policy regardless of dictionary insertion order.
            foreach (var kvp in _options.EndpointLimits)
            {
                if (path.StartsWith(kvp.Key, StringComparison.OrdinalIgnoreCase) && kvp.Key.Length > longestMatchLength)
                {
                    limit = kvp.Value.Limit;
                    timeWindowSeconds = kvp.Value.TimeWindowSeconds;
                    longestMatchLength = kvp.Key.Length;
                }
            }

            return new RateLimitCounter(limit, timeWindowSeconds);
        }

        private void CleanupExpiredEntries(object state)
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                int expirationTime = _options.DataExpirationSeconds;

                foreach (var clientEntry in _counters)
                {
                    foreach (var pathEntry in clientEntry.Value)
                    {
                        // If the counter is expired, remove it
                        if (now - pathEntry.Value.LastReset > expirationTime)
                        {
                            clientEntry.Value.TryRemove(pathEntry.Key, out _);
                        }
                    }

                    // If the client has no counters left, remove the client
                    if (clientEntry.Value.IsEmpty)
                    {
                        _counters.TryRemove(clientEntry.Key, out _);
                    }
                }
            }
            catch (Exception ex)
            {
                log.Error("Error cleaning up rate limit entries", ex);
            }
        }

        public void Dispose()
        {
            _cleanupTimer.Dispose();
        }

        /// <summary>
        /// Internal class to track rate limit counters
        /// </summary>
        private class RateLimitCounter
        {
            private readonly int _limit;
            private readonly int _timeWindowSeconds;
            private readonly object _sync = new object();
            private int _count;
            private long _resetTime;

            public long LastReset => _resetTime;

            public RateLimitCounter(int limit, int timeWindowSeconds)
            {
                _limit = limit;
                _timeWindowSeconds = timeWindowSeconds;
                _count = 0;
                _resetTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            public bool TryIncrement()
            {
                lock (_sync)
                {
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                    // Check if we need to reset the counter
                    if (now - _resetTime >= _timeWindowSeconds)
                    {
                        _count = 0;
                        _resetTime = now;
                    }

                    // Check if we're at the limit
                    if (_count >= _limit)
                    {
                        return false;
                    }

                    _count++;
                    return true;
                }
            }
        }
    }
}
