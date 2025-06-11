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
using System.Collections.Generic;
using DOL.GS.API;
using DOL.GS.API.Routes;
namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/market/sold-items", "market", runOnGameLoop: true)]
    public class SoldItems : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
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

            log.Info($"API sold items request");
            GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            List<DBMail> mails = GameServer.Database.SelectObjects<DBMail>(DB.Column("OwnerID").IsEqualTo(player.ObjectId)).ToList();

            var retObjs = mails.Select(a => new
            {
                id = a.ObjectId,
                money = a.Money,
                text = a.Text,
                isClaimed = a.IsClaimed
            }).ToList();

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                items = retObjs
            });
        }
    }
}
