using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.ServerProperties;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/realm/loyalty", "Get realm loyalty state")]
    public class GetRealmLoyalty : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            await c.Response.WriteAsJsonAsync(new
            {
                success = Properties.ENABLE_REALM_LOYALTY,
                error = Properties.ENABLE_REALM_LOYALTY ? null : "Realm loyalty is currently disabled.",
                loyalty = RealmLoyaltyService.GetState(Player.Client)
            });
        }
    }
}
