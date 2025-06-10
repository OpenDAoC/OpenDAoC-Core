using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/utils/shutdown/{password}", "Shutdown the server", runOnGameLoop: true)]
    public class ShutdownServer : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Shutdown _shutdown;
        private readonly PasswordVerification _passwordVerification;
        
        public ShutdownServer()
        {
            _shutdown = new Shutdown();
            _passwordVerification = new PasswordVerification();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string password = c.Request.RouteValues["password"]?.ToString();
            
            if (!_passwordVerification.VerifyAPIPassword(password))
            {
                c.Response.StatusCode = 401;
                await c.Response.WriteAsJsonAsync(new { error = "No bread for you!" });
                return;
            }
            
            var shutdownStatus = _shutdown.ShutdownServer();
            await c.Response.WriteAsJsonAsync(shutdownStatus);
        }
    }
}
