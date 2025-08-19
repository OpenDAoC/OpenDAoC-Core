using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/{name}/gold-sources", "Get player's gold sources", runOnGameLoop: true)]
    public class GetPlayerGoldSources : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string name = c.Request.RouteValues["name"].ToString();
            GamePlayer player = ClientService.Instance.GetPlayerByExactName(name);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    error = "player not found"
                });
                return;
            }
            
            await c.Response.WriteAsJsonAsync(new
            {
                events = player.GoldEvents
            });
        }
    }
}
