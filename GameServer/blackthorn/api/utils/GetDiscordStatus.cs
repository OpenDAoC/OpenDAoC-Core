using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    [APIRoute(APIMethod.GET, "/utils/discordstatus/{accountName}", "Get Discord status for an account", runOnGameLoop: true)]
    public class GetDiscordStatus : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string accountName = c.Request.RouteValues["accountName"]?.ToString();
            var discordStatus = DOL.GS.API.Player.GetDiscord(accountName);
            await c.Response.WriteAsJsonAsync(discordStatus);
        }
    }
}
