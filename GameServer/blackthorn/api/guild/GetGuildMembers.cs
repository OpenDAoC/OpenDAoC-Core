using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/guild/{guildName}/members", "Get guild members", runOnGameLoop: true)]
    public class GetGuildMembers : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Player _player;
        
        public GetGuildMembers()
        {
            _player = new Player();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSourc)
        {
            string guildName = c.Request.RouteValues["guildName"]?.ToString();
            var guildMembers = _player.GetPlayersByGuild(guildName);
            
            if (guildMembers == null)
            {
                c.Response.StatusCode = 404;
                return;
            }
            
            await c.Response.WriteAsJsonAsync(guildMembers);
        }
    }
}
