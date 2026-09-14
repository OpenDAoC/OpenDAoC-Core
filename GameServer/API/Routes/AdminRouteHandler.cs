using System.Threading.Tasks;
using BlackthornLauncher;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API.Routes;

/// <summary>Validates the current BT token and requires administrator privileges.</summary>
public abstract class AdminRouteHandler : IAPIRouteHandler
{
    public virtual async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
    {
        string token = c.Request.Headers["BT"];
        if (string.IsNullOrEmpty(token) || !BlackthornWebSocket.TryGetCurrentTokenClaims(token, out BlackthornJwtClaims claims))
        {
            c.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await c.Response.WriteAsJsonAsync(new { success = false, error = "Authentication required" });
            return;
        }
        if (claims.PrivLevel == null || claims.PrivLevel.Value < (int)ePrivLevel.Admin)
        {
            c.Response.StatusCode = StatusCodes.Status403Forbidden;
            await c.Response.WriteAsJsonAsync(new { success = false, error = "Administrator authorization required" });
        }
    }
}
