using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/utils/discordrequired", "Check if Discord is required", runOnGameLoop: true)]
    public class IsDiscordRequired : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Utils _utils;
        
        public IsDiscordRequired()
        {
            _utils = new DOL.GS.API.Utils();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await c.Response.WriteAsync(_utils.IsDiscordRequired());
        }
    }
}
