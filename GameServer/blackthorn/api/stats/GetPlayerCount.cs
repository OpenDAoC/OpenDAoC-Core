using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using DOL.GS.API;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/stats", "Get realm population distribution as percentages")]
    public class GetPlayerCount : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Utils _utils;
        
        public GetPlayerCount()
        {
            _utils = new DOL.GS.API.Utils();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsync(_utils.GetPlayerCount());
        }
    }
}
