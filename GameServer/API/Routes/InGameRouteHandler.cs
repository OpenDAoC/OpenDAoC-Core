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
    public class InGameRouteHandler : IAPIRouteHandler
    {
        static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public BTPlayer Player
        {
            get;
            set;
        }
        public string AccountName
        {
            get;
            set;
        }
        public virtual async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            Player = await GetPlayer(c);
            if (Player == null)
                return;
        }

        async Task<BTPlayer> GetPlayer(HttpContext c)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return null;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            bool valid = BlackthornWebSocket.GetAccountNameByToken(btToken, out string accName);
            AccountName = accName;
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    isValid = valid,
                    error = "no player found"
                });
                return null;
            }
            return player;
        }
    }
}
