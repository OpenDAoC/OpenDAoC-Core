using System;
using System.Threading.Tasks;
using DOL.GS.API;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    /// <summary>
    /// Public character-planner data endpoint. The API is mounted below /api
    /// by the deployment proxy, so the route template itself follows the
    /// convention used by the other API handlers.
    /// </summary>
    [APIRoute(APIMethod.GET, "/charplanner/{classId}/generate", "Generate character planner data for a class")]
    public sealed class GenerateCharPlanner : IAPIRouteHandler
    {
        public async Task HandleRequest(HttpContext context, TaskCompletionSource taskCompletionSource)
        {
            if (!int.TryParse(context.Request.RouteValues["classId"]?.ToString(), out int classId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = "Invalid classId" });
                return;
            }

            CharPlannerClassData data = CharPlannerDataGenerator.Generate(classId);
            if (data == null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                await context.Response.WriteAsJsonAsync(new { error = "Character class not found" });
                return;
            }

            await context.Response.WriteAsJsonAsync(data);
        }
    }
}
