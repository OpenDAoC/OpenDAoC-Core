using System;
using System.Threading.Tasks;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/internal_gen_rog/{realm}/{level}/{class}", "Generate ROG item", runOnGameLoop: true)]
    public class GenerateROG : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            Console.WriteLine($"gen rog level    {c.Request.RouteValues["level"].ToString()}");
            Console.WriteLine($"gen rog class {c.Request.RouteValues["class"].ToString()}");
            Console.WriteLine($"gen rog realm    {c.Request.RouteValues["realm"].ToString()}");
            eRealm realm = (eRealm)Enum.Parse(typeof(eRealm), c.Request.RouteValues["realm"].ToString());

            sbyte level = sbyte.Parse(c.Request.RouteValues["level"].ToString());
            
            if (level < 1)
            {
                level = 1;
            }
            int classid = int.Parse(c.Request.RouteValues["class"].ToString());
            Console.WriteLine($"level {level}");
            await c.Response.WriteAsJsonAsync(AtlasROGManager.GetROG(false, (byte)level, realm, (eCharacterClass)classid));
        }
    }
}
