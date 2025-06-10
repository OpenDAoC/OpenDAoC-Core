using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class RequestDynamicMapPositions
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public static async Task Handle(HttpContext c)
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
            Console.WriteLine($"LastTrackPositionChangeTime updated!");
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
}
