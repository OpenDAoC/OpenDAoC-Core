using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/metrics/test", "Test endpoint for API metrics", runOnGameLoop: true)]
    public class TestEndpoint : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            // Simulate some processing time
            int delay = 0;
            if (c.Request.Query.TryGetValue("delay", out var delayValue) && int.TryParse(delayValue, out delay))
            {
                // Allow simulating different response times
                await Task.Delay(delay);
            }
            
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                message = "API metrics test endpoint",
                timestamp = DateTime.UtcNow,
                delay = delay
            });
        }
    }
}
