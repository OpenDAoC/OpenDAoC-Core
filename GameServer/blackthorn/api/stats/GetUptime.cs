using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/stats/uptime", "Get server uptime", runOnGameLoop: true)]
    public class GetUptime : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Utils _utils;
        
        public GetUptime()
        {
            _utils = new DOL.GS.API.Utils();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsJsonAsync(_utils.GetUptime(GameServer.Instance.StartupTime));
        }
    }
}
