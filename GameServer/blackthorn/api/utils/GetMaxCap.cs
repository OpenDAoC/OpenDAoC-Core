using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/utils/query_max_cap", "Get maximum player capacity", runOnGameLoop: true)]
    public class GetMaxCap : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsJsonAsync(new { max_players = DOL.GS.ServerProperties.Properties.MAX_PLAYERS });
        }
    }
}
