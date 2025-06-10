using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    [APIRoute(APIMethod.GET, "/guild/topRP", "Get top RP guilds", runOnGameLoop: true)]
    public class GetTopRPGuilds : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Guild _guild;
        
        public GetTopRPGuilds()
        {
            _guild = new Guild();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsJsonAsync(_guild.GetTopRPGuilds());
        }
    }
}
