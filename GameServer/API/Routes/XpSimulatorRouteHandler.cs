using System;
using System.Threading.Tasks;
using DOL.GS.ServerRules;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API.Routes
{
    [APIRoute(APIMethod.POST, "/xp-simulator", "Simulates PvE experience rewards using live server rules")]
    public sealed class XpSimulatorRouteHandler : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            try
            {
                XpSimulationService.Request request = await context.Request.ReadFromJsonAsync<XpSimulationService.Request>();
                XpSimulationService.Result result = XpSimulationService.Simulate(request);
                await context.Response.WriteAsJsonAsync(result);
            }
            catch (ArgumentException exception)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = exception.Message });
            }
        }
    }
}
