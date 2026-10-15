using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/list", "List an item for sale on the market")]
    public class ListItemForSale : InGameRouteHandler
    {

        public class ListItemForSaleDto
        {
            public string objectId
            {
                get;
                set;
            }
            public int price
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

            // As well as a bound model
            ListItemForSaleDto dto = JsonConvert.DeserializeObject<ListItemForSaleDto>(body);

            log.Info($"API list item {dto.objectId} for {dto.price}");
            if (string.IsNullOrEmpty(dto.objectId) || dto.price <= 0)
            {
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
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }
            

            DbInventoryItem item = player.Inventory.AllItems.Where(a => a.ObjectId == dto.objectId).FirstOrDefault();
            if (item == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Item not found",
                });
                return;
            }

            if (ItemLock.IsBlocked(player, item, "listed for sale"))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Quest items cannot be listed for sale",
                });
                return;
            }
            
            if (!item.IsTradable)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not sellable",
                });
                return;
            }
            
            if (item.OwnerID != player.ObjectId)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not your item",
                });
                return;
            }
            
            if (!player.Inventory.RemoveItemWithoutDbDeletion(item))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Something went wrong"
                });
                return;
            }
            
            item.SlotPosition = (int)eInventorySlot.Consignment_First;
            item.OwnerID = player.ObjectId + "-forsale";
            item.ListedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            item.Dirty = true;
            item.SellPrice = dto.price;

            MarketCache.AddItem(item);
            player.Inventory.SaveIntoDatabase(player.InternalID);

            item.Dirty = true;
            GameServer.Database.SaveObject(item);
            AuditLogService.Record(player, AuditLogService.MarketItemListed, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                item = AuditLogService.SnapshotItem(item),
                price = dto.price
            });
            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
}
