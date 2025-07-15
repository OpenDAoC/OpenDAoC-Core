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
    [APIRoute(APIMethod.POST, "/launchererrors/report", "Get players for enhancement", runOnGameLoop: true)]
    public class LauncherErrorReport : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();


            LauncherErrorDto dto = JsonConvert.DeserializeObject<LauncherErrorDto>(body);

            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            log.Error($"LauncherError - tauriVersion:{dto.tauriVersion}\npage:{dto.page}\nplayer:{player.Name}\n.\n{dto.message}\n{dto.callstack}");
            await c.Response.WriteAsJsonAsync(new
            {
                success = true, 
            });
        }
    }
    public class LauncherErrorDto 
    {
        public string message
        {
            get;
            set;
        }
        public string callstack
        {
            get;
            set;
        }
        public string page
        {
            get;
            set;
        }
        public string tauriVersion
        {
            get;
            set;

        }
       
    }


}
