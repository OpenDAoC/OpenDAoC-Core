using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/agent/version", "Report the running server build identity")]
    public class AgentVersionStatus : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource completion)
        {
            Assembly assembly = typeof(GameServer).Assembly;
            string commit = Environment.GetEnvironmentVariable("BLACKTHORN_BUILD_COMMIT") ??
                assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            await context.Response.WriteAsJsonAsync(new
            {
                service = "blackthorn-core",
                version = assembly.GetName().Version?.ToString(),
                commit,
                builtAt = Environment.GetEnvironmentVariable("BLACKTHORN_BUILD_TIMESTAMP"),
                runtime = RuntimeInformation.FrameworkDescription
            });
        }
    }

    [APIRoute(APIMethod.GET, "/agent/runtime", "Report a bounded live server runtime snapshot")]
    public class AgentRuntimeStatus : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource completion)
        {
            if (!GetPerfDiagnostics.IsAuthorized(context))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            ThreadPool.GetAvailableThreads(out int workerAvailable, out int ioAvailable);
            ThreadPool.GetMaxThreads(out int workerMax, out int ioMax);
            GCMemoryInfo gc = GC.GetGCMemoryInfo();
            var tps = GameLoop.GetAverageTps().Select(value => new { intervalMs = value.Item1, average = Math.Round(value.Item2, 3) }).ToArray();
            await context.Response.WriteAsJsonAsync(new
            {
                success = true,
                observedAt = DateTime.UtcNow,
                uptimeSeconds = Math.Max(0, (DateTime.Now - GameServer.Instance.StartupTime).TotalSeconds),
                clients = ClientService.Instance?.ClientCount ?? 0,
                gameLoop = new { targetTickMs = GameLoop.TickDuration, tps },
                memory = new { managedBytes = GC.GetTotalMemory(false), committedBytes = gc.TotalCommittedBytes, heapBytes = gc.HeapSizeBytes, fragmentedBytes = gc.FragmentedBytes },
                gc = new { gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2) },
                threadPool = new { workerBusy = workerMax - workerAvailable, workerMax, ioBusy = ioMax - ioAvailable, ioMax }
            });
        }
    }
}
