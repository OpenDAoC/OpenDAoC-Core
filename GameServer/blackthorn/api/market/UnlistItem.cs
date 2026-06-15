using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Services;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/market/unlist", "Unlist item from market")]
    public class UnlistItem : InGameRouteHandler
    {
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

            UnlistItemDto dto = JsonConvert.DeserializeObject<UnlistItemDto>(body);

            log.Info($"API unlist item {dto.objectId}");
            if (string.IsNullOrEmpty(dto.objectId))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no objectid"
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

            DbInventoryItem item = DOL.GS.GameServer.Database.SelectObject<DbInventoryItem>(DB.Column("Inventory_ID").IsEqualTo(dto.objectId));
            if (item == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Item not found",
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
            if (item.OwnerID.StartsWith(player.ObjectId) == false)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not your item",
                });
                return;
            }
            if (!item.OwnerID.EndsWith("-forsale"))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"This is not for sale"
                });
                return;
            }

            var emptySlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (emptySlot == eInventorySlot.Invalid)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = $"Inventory full"
                });
                return;
            }

            int listedPrice = item.SellPrice;
            object listedItemSnapshot = AuditLogService.SnapshotItem(item);
            item.SlotPosition = (int)emptySlot;
            item.OwnerID = player.ObjectId;
            item.SellPrice = 0;
            player.Inventory.AddItem(emptySlot, item);

            MarketCache.RemoveItem(item);
            DOL.GS.GameServer.Database.SaveObject(item);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            AuditLogService.Record(player, AuditLogService.MarketItemUnlisted, new
            {
                player = AuditLogService.SnapshotPlayer(player),
                item = listedItemSnapshot,
                listedPrice
            });

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
            });
        }
    }
    public class UnlistItemDto
    {
        public string objectId
        {
            get;
            set;
        }
    }
}
