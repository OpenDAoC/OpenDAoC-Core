using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "char-select-mempatches", "Get memory  addresses", runOnGameLoop: true)]
    public class LauncherMemoryAddresses : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {

            List<string> charSelectCombos = new List<string>()
            {
                "0x1B2612", // thane frostalf
                "0x1B2638", //thane valkyn
                "0x1B28BE", // zerker kobold 
                "0x1B2BBA", //sm frostalf 
                "0x1B2C76", //rm rfrostalf 
                "0x1B2DE1", //hunter frostalf 
                "0x1B2EAE", // sb frostalf 
                "0x1B2F7B", // hunter frostalf 
                "0x1B3042", //bd frostalf 
                "0x1B3102", //sham frostalf
               // "0x1B30CD" // sham dwaf, disabled for now
            };

            List<string> classButtons = new List<string>()
            {
                "0x1B2D60", "0x1B2B35"
            };

            await c.Response.WriteAsJsonAsync(new
            {
                charSelectCombos = charSelectCombos,
                classButtons =classButtons

            }); 
        }
    } 
}
