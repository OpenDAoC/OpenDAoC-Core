using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    [APIRoute(APIMethod.GET, "/realm/{realmName}", "Get keeps by realm", runOnGameLoop: true)]
    public class GetKeepsByRealm : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private readonly DOL.GS.API.Realm _realm;
        
        public GetKeepsByRealm()
        {
            _realm = new DOL.GS.API.Realm();
        }
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string realmName = c.Request.RouteValues["realmName"]?.ToString();
            if (realmName == null)
            {
                c.Response.StatusCode = 404;
                return;
            }

            eRealm realm = eRealm.None;
            switch (realmName.ToLower())
            {
                case "alb":
                case "albion":
                    realm = eRealm.Albion;
                    break;
                case "mid":
                case "midgard":
                    realm = eRealm.Midgard;
                    break;
                case "hib":
                case "hibernia":
                    realm = eRealm.Hibernia;
                    break;
            }

            List<Realm.KeepInfo> realmInfo = _realm.GetKeepsByRealm(realm);

            if (realmInfo == null)
            {
                c.Response.StatusCode = 404;
                await c.Response.WriteAsJsonAsync(new { error = $"Realm {realmName} not found" });
                return;
            }
            
            await c.Response.WriteAsJsonAsync(realmInfo);
        }
    }
}
