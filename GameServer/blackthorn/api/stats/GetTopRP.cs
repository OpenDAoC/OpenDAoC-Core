using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/stats/rp", "Get top RP players", runOnGameLoop: true)]
    public class GetTopRP : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Utils _utils;
        
        public GetTopRP()
        {
            _utils = new DOL.GS.API.Utils();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string guildName = c.Request.Query["guildName"];
            var topRpPlayers = _utils.GetTopRP();
            
            if (topRpPlayers == null)
            {
                c.Response.StatusCode = 404;
                return;
            }
            
            await c.Response.WriteAsJsonAsync(topRpPlayers);
        }
    }
}
