using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/{playerName}/tradeskills", "Get player trade skills", runOnGameLoop: true)]
    public class GetPlayerTradeSkills : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Player _player;
        
        public GetPlayerTradeSkills()
        {
            _player = new Player();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string playerName = c.Request.RouteValues["playerName"]?.ToString();
            await c.Response.WriteAsJsonAsync(_player.GetPlayerTradeSkills(playerName));
        }
    }
}
