using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    [APIRoute(APIMethod.GET, "/guild/{guildName}", "Get guild information", runOnGameLoop: true)]
    public class GetGuildInfo : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly Guild _guild;
        
        public GetGuildInfo()
        {
            _guild = new Guild();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string guildName = c.Request.RouteValues["guildName"]?.ToString();
            var guildInfo = _guild.GetGuildInfo(guildName);
            
            if (guildInfo == null)
            {
                c.Response.StatusCode = 404;
                await c.Response.WriteAsJsonAsync(new { error = $"Guild {guildName} not found" });
                return;
            }
            
            await c.Response.WriteAsJsonAsync(guildInfo);
        }
    }
}
