using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/{playerName}/specs", "Get player specializations", runOnGameLoop: true)]
    public class GetPlayerSpecs : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Player _player;
        
        public GetPlayerSpecs()
        {
            _player = new Player();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string playerName = c.Request.RouteValues["playerName"]?.ToString();
            await c.Response.WriteAsJsonAsync(_player.GetPlayerSpec(playerName));
        }
    }
}
