using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.GET, "/itemsForSale", "Get items for sale by the player")]
    public class GetItemsForSale : InGameRouteHandler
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

            log.Info($"items for sale");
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


            //     List<AppInventoryItem> items = MarketCache.Items.Where(A => A.OwnerID == player.ObjectId + "-forsale").Select(A => new AppInventoryItem(A)).OrderBy(a => a.secondsSinceList).ToList();

            List<AppInventoryItem> items = new();
            foreach (DbInventoryItem item in MarketCache.SearchItems(new ItemQuery(Owner: player.InternalID + "-forsale")))
                items.Add(new AppInventoryItem(item));
            log.Info($"Got {items.Count} items for sale by player");
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                items
            });
        }
    }
}
