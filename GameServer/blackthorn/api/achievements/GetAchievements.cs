using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/achievements/get", "Get player achievements", runOnGameLoop: true)]
    public class GetAchievements : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
           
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
            if (player == null || player.Client == null || player.Client.Account == null)
            {   
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            // Using logic from AchievementUtils reference
            var achievements = player.Client.Account.Achievements.ToList() ?? new List<DbAchievement>();

            // We can return the raw list or format it. Returning the list is simplest and flexible.
            // DbAchievement likely has: AchievementName, Realm, Count, etc.

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                achievements = achievements
            });
        }
    }
}
