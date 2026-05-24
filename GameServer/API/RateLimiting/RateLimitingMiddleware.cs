using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using log4net;
using System.Net;
using Newtonsoft.Json;
using DOL.GS.Metrics.Meters;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Middleware for rate limiting API requests
    /// </summary>
    public class RateLimitingMiddleware
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly RequestDelegate _next;
        private readonly IRateLimitStore _rateLimitStore;
        private readonly RateLimitOptions _options;

        public RateLimitingMiddleware(RequestDelegate next, IRateLimitStore rateLimitStore, RateLimitOptions options)
        {
            _next = next ?? throw new ArgumentNullException(nameof(next));
            _rateLimitStore = rateLimitStore ?? throw new ArgumentNullException(nameof(rateLimitStore));
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (ShouldBypassRateLimiting(context))
            {
                await _next(context);
                return;
            }

            // Skip rate limiting for excluded paths
            string path = context.Request.Path.Value.ToLowerInvariant();
            if (ShouldSkipRateLimiting(path))
            {
                await _next(context);
                return;
            }

            // Get client identifier (BT token or IP address)
            string clientId = GetClientIdentifier(context);
            
            // Check if the request is allowed
            if (!await _rateLimitStore.IsAllowedAsync(clientId, path))
            {
                log.Warn($"Rate limit exceeded for client {clientId} on path {path}");
                
                // Record rate limit hit in metrics
                ApiRateLimitMeter.RecordRateLimitHit(path);
                
                context.Response.StatusCode = (int)HttpStatusCode.TooManyRequests;
                context.Response.ContentType = "application/json";
                
                var response = new 
                {
                    success = false,
                    error = "Rate limit exceeded. Please try again later.",
                    errorCode = "rate_limit"
                };
                
                await context.Response.WriteAsync(JsonConvert.SerializeObject(response));
                return;
            }
            
            // Record successful request in metrics
            ApiRateLimitMeter.RecordRequest(path);
            
            // Continue with the request
            await _next(context);
        }

        private bool ShouldSkipRateLimiting(string path)
        {
            // Skip static content and documentation
            if (path.StartsWith("/docs") || path.StartsWith("/static"))
                return true;

            // Skip paths explicitly excluded in options
            foreach (var excludedPath in _options.ExcludedPaths)
            {
                if (path.StartsWith(excludedPath, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool ShouldBypassRateLimiting(HttpContext context)
        {
            if (!context.Request.Headers.TryGetValue("BTAPI_KEY", out var btApiKey)
                || string.IsNullOrEmpty(btApiKey)
                || btApiKey != ServerProperties.Properties.BTAPI_KEY)
            {
                return false;
            }

            return context.Request.Headers.TryGetValue("X-Blackthorn-Load-Test", out var loadTest)
                && string.Equals(loadTest, "true", StringComparison.OrdinalIgnoreCase);
        }

        private string GetClientIdentifier(HttpContext context)
        {
            // Try to get BT token from header
            if (context.Request.Headers.TryGetValue("BT", out var btToken) && !string.IsNullOrEmpty(btToken))
            {
                return $"token:{btToken}";
            }
            if (context.Request.Headers.TryGetValue("BTAPI_KEY", out var btApiKey))
            {
                if (!string.IsNullOrEmpty(btApiKey) && btApiKey == ServerProperties.Properties.BTAPI_KEY) {
                    return $"apikey:{btApiKey}";
                }
            }
            // Try to get account from JWT claims if authenticated
            var user = context.User;
            if (user?.Identity?.IsAuthenticated == true)
            {
                var accountClaim = user.FindFirst("account");
                if (accountClaim != null)
                {
                    return $"account:{accountClaim.Value}";
                }
            }
            
            // Fall back to IP address
            return $"ip:{context.Connection.RemoteIpAddress}";
        }
    }
}
