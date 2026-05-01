using System;
using System.IO;
using System.Linq;
using System.Reflection;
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
    [APIRoute(APIMethod.POST, "/map/request-dynamic", "Request dynamic map positions", runOnGameLoop: true)]
    public class RequestDynamicMapPositions : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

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

            player.LastTrackPositionChangeTime = GameLoop.GameLoopTime;
            RequestDynamicMapPositionsDto dto = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                dto = JsonConvert.DeserializeObject<RequestDynamicMapPositionsDto>(body);
            }

            if (dto?.IncludeMapObjects == true)
            {
                player.WebSocket.SendAllMapObjects();
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }

    public class RequestDynamicMapPositionsDto
    {
        public bool IncludeMapObjects { get; set; }
    }
}
