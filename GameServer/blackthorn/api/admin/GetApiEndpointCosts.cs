using System;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/admin/diagnostics/api-costs", "Rank API endpoints by server cost")]
    public class GetApiEndpointCosts : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!GetPerfDiagnostics.IsAuthorized(c))
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            ApiCostReport report = ApiEndpointProfiler.GetReport();
            double requestsPerSecond = report.DurationSeconds <= 0
                ? 0
                : report.Endpoints.Sum(static endpoint => endpoint.RequestCount) / report.DurationSeconds;

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                enabled = ApiEndpointProfiler.IsEnabled,
                report = new
                {
                    report.StartedUtc,
                    report.GeneratedUtc,
                    report.DurationSeconds,
                    endpointCount = report.Endpoints.Count,
                    requestCount = report.Endpoints.Sum(static endpoint => endpoint.RequestCount),
                    requestsPerSecond = Math.Round(requestsPerSecond, 3),
                    rankings = new
                    {
                        report.TopByTotalMs,
                        report.TopByP95Ms,
                        report.TopByDatabaseMs,
                        report.TopByDatabaseCallsPerRequest,
                        report.TopByDatabaseMsPerRequest,
                        report.TopByGameServiceMs,
                        report.TopByGameServiceQueueMs,
                        report.TopByResponseBytes,
                        report.TopByAverageResponseBytes,
                        report.TopByServerErrors
                    },
                    report.Endpoints
                }
            });
        }
    }

    [APIRoute(APIMethod.POST, "/admin/diagnostics/api-costs/reset", "Reset API endpoint cost statistics")]
    public class ResetApiEndpointCosts : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (!GetPerfDiagnostics.IsAuthorized(c))
            {
                c.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            ApiEndpointProfiler.Reset();
            await c.Response.WriteAsJsonAsync(new { success = true, resetUtc = DateTime.UtcNow });
        }
    }
}
