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

namespace DOL.GS.API.Routes
{
    [APIRoute(APIMethod.GET, "/josh", "josh", runOnGameLoop:true)]
    public class JoshRouteHandler : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c)
        {
            await base.HandleRequest(c);
            if (Player == null) return; 

            await Task.Delay(500);
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                error = $"ello {Player.Name}"
            });
        }
    }
}
