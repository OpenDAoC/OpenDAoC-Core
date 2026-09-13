using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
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
            string clientId = GetClientIdentifier(context, path);
            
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
            if (!HasValidApiKey(context))
            {
                return false;
            }

            // The website uses the server-only API key for account-session
            // validation and password login. Those are trusted internal
            // calls; applying the public browser-IP login bucket to them
            // makes normal page loads consume the user's login attempts.
            if (string.Equals(context.Request.Path.Value, "/login", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return context.Request.Headers.TryGetValue("X-Blackthorn-Load-Test", out var loadTest)
                && string.Equals(loadTest, "true", StringComparison.OrdinalIgnoreCase);
        }

        private string GetClientIdentifier(HttpContext context, string path)
        {
            // Login and account creation can be proxied by the website. For
            // those endpoints, use the website-forwarded client IP only when
            // the request is authenticated with the server-only API key.
            // Direct clients without the key are keyed by their TCP peer IP.
            if (IsIpRateLimitedEndpoint(path))
            {
                return $"ip:{GetClientIpAddress(context)}";
            }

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

        private static bool IsIpRateLimitedEndpoint(string path)
        {
            return string.Equals(path, "/login", StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, "/account/create", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetClientIpAddress(HttpContext context)
        {
            string clientIp;

            if (HasValidApiKey(context))
            {
                string privateForwardedIp = GetFirstValidIp(context.Request.Headers["X-Blackthorn-Client-IP"].ToString());
                if (!string.IsNullOrEmpty(privateForwardedIp))
                {
                    clientIp = privateForwardedIp;
                    LogClientIpDiagnostics(context, clientIp);
                    return clientIp;
                }

                string forwardedIp = GetFirstValidIp(context.Request.Headers["X-Forwarded-For"].ToString());
                if (!string.IsNullOrEmpty(forwardedIp))
                {
                    clientIp = forwardedIp;
                    LogClientIpDiagnostics(context, clientIp);
                    return clientIp;
                }

                string realIp = GetFirstValidIp(context.Request.Headers["X-Real-IP"].ToString());
                if (!string.IsNullOrEmpty(realIp))
                {
                    clientIp = realIp;
                    LogClientIpDiagnostics(context, clientIp);
                    return clientIp;
                }
            }

            clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            LogClientIpDiagnostics(context, clientIp);
            return clientIp;
        }

        private static void LogClientIpDiagnostics(HttpContext context, string resolvedIp)
        {
            if (string.Equals(Environment.GetEnvironmentVariable("BLACKTHORN_DEBUG_CLIENT_IP"), "true", StringComparison.OrdinalIgnoreCase))
            {
                log.Info($"[client-ip] rate-limit request: path='{context.Request.Path}', resolved='{resolvedIp}', remote='{context.Connection.RemoteIpAddress}', x-blackthorn-client-ip='{context.Request.Headers["X-Blackthorn-Client-IP"].ToString()}', x-forwarded-for='{context.Request.Headers["X-Forwarded-For"].ToString()}', x-real-ip='{context.Request.Headers["X-Real-IP"].ToString()}'");
            }
        }

        private static bool HasValidApiKey(HttpContext context)
        {
            return context.Request.Headers.TryGetValue("BTAPI_KEY", out var btApiKey)
                && !string.IsNullOrEmpty(btApiKey)
                && string.Equals(btApiKey.ToString(), ServerProperties.Properties.BTAPI_KEY, StringComparison.Ordinal);
        }

        private static string GetFirstValidIp(string headerValue)
        {
            if (string.IsNullOrWhiteSpace(headerValue))
            {
                return null;
            }

            foreach (string value in headerValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (System.Net.IPAddress.TryParse(value, out System.Net.IPAddress address))
                {
                    return address.ToString();
                }
            }

            return null;
        }
    }
}
