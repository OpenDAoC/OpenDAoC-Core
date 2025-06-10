using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/admin/gameloop", "Get game loop status", runOnGameLoop: true)]
    public class GetGameLoopStatus : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly PasswordVerification _passwordVerification;

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {

            string password = c.Request.RouteValues["password"]?.ToString();

            if (!_passwordVerification.VerifyAPIPassword(password))
            {
                c.Response.StatusCode = 401;
                await c.Response.WriteAsJsonAsync(new { error = "No bread for you!" });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                tick = GameLoop.CurrentServiceTick
            });
        }
    }
}
