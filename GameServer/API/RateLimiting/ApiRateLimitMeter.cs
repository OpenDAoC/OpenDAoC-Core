using System;
using System.Collections.Concurrent;
using DOL.GS.Metrics.Meters;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Meter for tracking API rate limiting metrics
    /// </summary>
    public static class ApiRateLimitMeter
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private static readonly ConcurrentDictionary<string, int> _rateLimitHits = new ConcurrentDictionary<string, int>();
        private static readonly ConcurrentDictionary<string, int> _requestCounts = new ConcurrentDictionary<string, int>();

        /// <summary>
        /// Metric key used when routing has not produced an endpoint. Request paths are
        /// deliberately never used as a fallback because they can contain arbitrary IDs.
        /// </summary>
        internal const string UnmatchedRoute = "<unmatched>";

        /// <summary>
        /// Record a rate limit hit for an endpoint
        /// </summary>
        internal static void RecordRateLimitHit(string routeTemplate)
        {
            try
            {
                _rateLimitHits.AddOrUpdate(routeTemplate ?? UnmatchedRoute, 1, (_, count) => count + 1);
            }
            catch (Exception ex)
            {
                log.Error("Error recording rate limit hit", ex);
            }
        }

        /// <summary>
        /// Record a successful request for an endpoint
        /// </summary>
        internal static void RecordRequest(string routeTemplate)
        {
            try
            {
                _requestCounts.AddOrUpdate(routeTemplate ?? UnmatchedRoute, 1, (_, count) => count + 1);
            }
            catch (Exception ex)
            {
                log.Error("Error recording request", ex);
            }
        }

        /// <summary>
        /// Get the rate limit hit count for an endpoint
        /// </summary>
        public static int GetRateLimitHits(string path)
        {
            return _rateLimitHits.TryGetValue(path, out var count) ? count : 0;
        }

        /// <summary>
        /// Get the request count for an endpoint
        /// </summary>
        public static int GetRequestCount(string path)
        {
            return _requestCounts.TryGetValue(path, out var count) ? count : 0;
        }

        /// <summary>
        /// Get all rate limit metrics
        /// </summary>
        public static ConcurrentDictionary<string, RateLimitMetrics> GetAllMetrics()
        {
            var metrics = new ConcurrentDictionary<string, RateLimitMetrics>();
            
            foreach (var path in _requestCounts.Keys)
            {
                int requests = GetRequestCount(path);
                int hits = GetRateLimitHits(path);
                
                metrics[path] = new RateLimitMetrics
                {
                    Path = path,
                    RequestCount = requests,
                    RateLimitHits = hits,
                    RateLimitPercentage = requests > 0 ? (double)hits / requests * 100 : 0
                };
            }
            
            return metrics;
        }
    }

    /// <summary>
    /// Rate limit metrics for an endpoint
    /// </summary>
    public class RateLimitMetrics
    {
        /// <summary>
        /// API endpoint path
        /// </summary>
        public string Path { get; set; }
        
        /// <summary>
        /// Total number of requests
        /// </summary>
        public int RequestCount { get; set; }
        
        /// <summary>
        /// Number of rate limit hits
        /// </summary>
        public int RateLimitHits { get; set; }
        
        /// <summary>
        /// Percentage of requests that were rate limited
        /// </summary>
        public double RateLimitPercentage { get; set; }
    }
}
