using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/utils/query_clients/{password}", "Get all client statuses", runOnGameLoop: true)]
    public class GetClientStatuses : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Utils _utils;
        private readonly PasswordVerification _passwordVerification;
        
        public GetClientStatuses()
        {
            _utils = new DOL.GS.API.Utils();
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
            
            var activePlayers = _utils.GetAllClientStatuses();
            await c.Response.WriteAsJsonAsync(activePlayers);
        }
    }
}
