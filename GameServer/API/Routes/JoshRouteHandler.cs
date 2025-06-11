using System;
using System.Dynamic;
using System.IO;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;

namespace DOL.GS.API.Routes
{
    [APIRoute(APIMethod.GET, "/josh", "josh", runOnGameLoop:false)]
    public class JoshRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null) return; 
            await Task.Delay(500);


            GameLoopService.PostBeforeTick(static async state =>
            {
                var (httpContext, gamePlayer, taskCompletionSource) = state;

                await httpContext.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    error = $"ello {gamePlayer.Name}"
                });
                taskCompletionSource.SetResult();
            }, (context: c, Player: Player, taskCompletionSource)); 

            try
            {
                await taskCompletionSource.Task;  
            }
            catch (Exception ex) // Catches exceptions set on TCS by the lambda
            {
                Debug.WriteLine($"[JoshRouteHandler] Request failed as PostBeforeTick task failed: {ex.Message}");
                
                if (!c.Response.HasStarted)
                {
                    c.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    await c.Response.WriteAsync("An error occurred while processing your request.");
                }
            }
        }
    }
}
