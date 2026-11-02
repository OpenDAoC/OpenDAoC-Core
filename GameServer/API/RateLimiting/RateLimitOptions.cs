using System;
using System.Collections.Generic;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Configuration options for the rate limiting middleware
    /// </summary>
    public class RateLimitOptions
    {
        /// <summary>
        /// Default rate limit per endpoint (requests per time window)
        /// </summary>
        public int DefaultLimit { get; set; } = 60;

        /// <summary>
        /// Default time window in seconds
        /// </summary>
        public int DefaultTimeWindowSeconds { get; set; } = 60;

        /// <summary>
        /// Paths to exclude from rate limiting
        /// </summary>
        public List<string> ExcludedPaths { get; set; } = new List<string>();

        /// <summary>
        /// Endpoint-specific rate limits
        /// </summary>
        public Dictionary<string, EndpointRateLimit> EndpointLimits { get; set; } = new Dictionary<string, EndpointRateLimit>();

        /// <summary>
        /// How long to keep rate limit data in memory (in seconds)
        /// </summary>
        // The longest configured request window is one minute. Keep inactive
        // counters for a few minutes so the store does not retain old clients
        // for an hour after a bot test or a player disconnects.
        public int DataExpirationSeconds { get; set; } = 300; // 5 minutes
    }

    /// <summary>
    /// Rate limit configuration for a specific endpoint
    /// </summary>
    public class EndpointRateLimit
    {
        /// <summary>
        /// Maximum number of requests allowed in the time window
        /// </summary>
        public int Limit { get; set; }

        /// <summary>
        /// Time window in seconds
        /// </summary>
        public int TimeWindowSeconds { get; set; }

        public EndpointRateLimit(int limit, int timeWindowSeconds)
        {
            Limit = limit;
            TimeWindowSeconds = timeWindowSeconds;
        }
    }
}
