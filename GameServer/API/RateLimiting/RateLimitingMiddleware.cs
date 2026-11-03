using System;
using System.Threading.Tasks;
using BlackthornLauncher;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Net;
using DOL.GS.Metrics.Meters;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Middleware for rate limiting API requests
    /// </summary>
    public class RateLimitingMiddleware
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string RateLimitExceededResponse = "{\"success\":false,\"error\":\"Rate limit exceeded. Please try again later.\",\"errorCode\":\"rate_limit\"}";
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
            // Autonomous bots use the same authenticated API routes as players, but their
            // request volume is deliberately controlled by BotQuestClient's global transport
            // budget. Bypass the per-token gameplay API limiter only for a currently live bot
            // token; an expired or unknown token must still be rate limited normally.
            if (IsLiveBotRequest(context))
            {
                await _next(context);
                return;
            }

            // Tailscale clients in the requested 100.64.* range are trusted
            // team members and are not subject to API rate limiting.
            if (IsTailscaleUnlimitedClient(context))
            {
                await _next(context);
                return;
            }

            // Skip rate limiting for excluded paths
            string path = NormalizePath(context.Request.Path.Value);
            if (ShouldSkipRateLimiting(path))
            {
                await _next(context);
                return;
            }

            // Get client identifier (BT token or IP address)
            string clientId = GetClientIdentifier(context, path);
            string metricPath = GetMetricPath(context);
            
            // Check if the request is allowed
            if (!await _rateLimitStore.IsAllowedAsync(clientId, path))
            {
                // Never format or write the full bearer token. Apart from exposing
                // credentials in logs, doing so creates a large log allocation for
                // every rejected bot request.
                log.Warn($"Rate limit exceeded on path {path}");
                
                // Record rate limit hit in metrics
                ApiRateLimitMeter.RecordRateLimitHit(metricPath);
                
                context.Response.StatusCode = (int)HttpStatusCode.TooManyRequests;
                context.Response.ContentType = "application/json";
                
                await context.Response.WriteAsync(RateLimitExceededResponse);
                return;
            }
            
            // Record successful request in metrics
            ApiRateLimitMeter.RecordRequest(metricPath);
            
            // Continue with the request
            await _next(context);
        }

        private static bool IsLiveBotRequest(HttpContext context)
        {
            if (!context.Request.Headers.TryGetValue("BT", out var token) || token.Count != 1)
                return false;

            return BlackthornWebSocket.IsLiveBotToken(token[0]);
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

        private static string GetMetricPath(HttpContext context)
        {
            if (context.GetEndpoint() is RouteEndpoint endpoint
                && !string.IsNullOrWhiteSpace(endpoint.RoutePattern.RawText))
            {
                return endpoint.RoutePattern.RawText;
            }

            // Never use Request.Path as a metric key. It may contain an arbitrary
            // identifier and would turn one registered endpoint into unbounded state.
            return ApiRateLimitMeter.UnmatchedRoute;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return string.Empty;

            // API routes are normally already lowercase. Avoid allocating a
            // second string for every request while preserving the existing
            // case-insensitive rate-limit key behavior for unusual casing.
            for (int i = 0; i < path.Length; i++)
            {
                char c = path[i];
                if (c >= 'A' && c <= 'Z')
                    return path.ToLowerInvariant();
            }
            return path;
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
                    // Do not put the secret itself in logs or dictionary keys.
                    // Internal requests still receive the configured endpoint
                    // limit; the API key is only an authentication factor.
                    return "apikey:internal";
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
            string clientIp = ResolveClientIpAddress(context);
            LogClientIpDiagnostics(context, clientIp);
            return clientIp;
        }

        private static string ResolveClientIpAddress(HttpContext context)
        {
            if (HasValidApiKey(context))
            {
                string privateForwardedIp = GetFirstValidIp(context.Request.Headers["X-Blackthorn-Client-IP"].ToString());
                if (!string.IsNullOrEmpty(privateForwardedIp))
                {
                    return privateForwardedIp;
                }

                string forwardedIp = GetFirstValidIp(context.Request.Headers["X-Forwarded-For"].ToString());
                if (!string.IsNullOrEmpty(forwardedIp))
                {
                    return forwardedIp;
                }

                string realIp = GetFirstValidIp(context.Request.Headers["X-Real-IP"].ToString());
                if (!string.IsNullOrEmpty(realIp))
                {
                    return realIp;
                }
            }

            return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        }

        private static bool IsTailscaleUnlimitedClient(HttpContext context)
        {
            string clientIp = ResolveClientIpAddress(context);
            if (!IPAddress.TryParse(clientIp, out IPAddress address))
            {
                return false;
            }

            byte[] addressBytes = address.MapToIPv4().GetAddressBytes();
            return addressBytes.Length == 4
                && addressBytes[0] == 100
                && addressBytes[1] == 64;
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
