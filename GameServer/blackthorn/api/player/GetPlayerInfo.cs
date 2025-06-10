using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/{playerName}", "Get player information", runOnGameLoop: true)]
    public class GetPlayerInfo : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Player _player;
        
        public GetPlayerInfo()
        {
            _player = new Player();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string playerName = c.Request.RouteValues["playerName"]?.ToString();
            var playerInfo = _player.GetPlayerInfo(playerName);
            
            if (playerInfo == null)
            {
                c.Response.StatusCode = 404;
                await c.Response.WriteAsync("Not found");
                return;
            }
            
            await c.Response.WriteAsJsonAsync(playerInfo);
        }
    }
}
