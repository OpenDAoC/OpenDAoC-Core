using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler.Client.v168;
using JWT.Builder;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/internal/account-info", "internal account-info", runOnGameLoop: false)]
    public class AccountInfoRouteHandler : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            if (c.Request.Headers["BTAPI_KEY"] != ServerProperties.Properties.BTAPI_KEY)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;

            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            // As well as a bound model
            dynamic request = JsonConvert.DeserializeObject<ExpandoObject>(body);
            string username = request.username;

            if (string.IsNullOrEmpty(username))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Enter a username",
                });
                return;

            }
            DbAccount playerAccount = GameServer.Database.FindObjectByKey<DbAccount>(username);
            if (playerAccount == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false
                });
                return;
            }
            DBAccountSettings accountSettings = GameServer.Database.SelectObject<DBAccountSettings>(DB.Column("AccountName").IsEqualTo(username));
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                discordId = accountSettings?.DiscordID,
                discordUsername = accountSettings?.DiscordUsername
            });
        }
    }
}
