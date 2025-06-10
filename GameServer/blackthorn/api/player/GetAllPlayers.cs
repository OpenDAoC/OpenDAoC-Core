using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/player/getAll", "Get all players", runOnGameLoop: true)]
    public class GetAllPlayers : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Player _player;
        
        public GetAllPlayers()
        {
            _player = new Player();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsJsonAsync(_player.GetAllPlayers());
        }
    }
}
