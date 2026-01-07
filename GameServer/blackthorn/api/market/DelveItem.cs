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
    [APIRoute(APIMethod.POST, "/delveItem", "Delve an item from market search results", runOnGameLoop: true)]
    public class DelveItem : InGameRouteHandler
    {

        public class DelveItemDto
        {
            public string objectId
            {
                get;
                set;
            }
        }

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

            DelveItemDto dto = JsonConvert.DeserializeObject<DelveItemDto>(body);

            log.Info($"API delve item");
            if (string.IsNullOrEmpty(dto.objectId))
            {
                log.Info($"No dto objectId");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no objectid"
                });
                return;
            }
            
            GamePlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                log.Info($"No player");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            List<string> delveList = new List<string>();
            List<DbInventoryItem> items = player.TempProperties.GetProperty<List<DbInventoryItem>>("MARKET_SEARCH_RESULTS");
            if (items == null)
            {
                log.Info($"No market search results for {dto.objectId}");

                DbItemTemplate itemtemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(dto.objectId);
                if (itemtemplate != null)
                {
                    var fakeItem = new GameInventoryItem(itemtemplate);
                    player.DelveItem(fakeItem, delveList);
                    if (delveList.Count > 0)
                        player.Out.SendCustomTextWindow(fakeItem.Name, delveList);

                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = true,
                    });
                    return;
                }
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no market results"
                });
                return;
            }
            
            log.Info($"Got {items.Count} items for market");
            DbInventoryItem item = items.Where(A => A.ObjectId == dto.objectId).FirstOrDefault();
            if (item == null)
            {
                log.Info($"No item");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no item found"
                });
                return;
            }
             
            player.DelveItem(item, delveList);
            if (delveList.Count > 0)
                player.Out.SendCustomTextWindow(item.Name, delveList);
                
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
}
