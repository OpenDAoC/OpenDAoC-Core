using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/place", "Place a craft buy-order")]
    public class CraftOrderPlace : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Unauthorized" });
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            CraftOrderPlaceDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<CraftOrderPlaceDto>(body);
            }
            catch
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            if (dto == null
                || string.IsNullOrWhiteSpace(dto.itemIdNb)
                || string.IsNullOrWhiteSpace(dto.itemName)
                || dto.price <= 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string trimmedIdNb = dto.itemIdNb.Trim();
            string trimmedName = dto.itemName.Trim();
            string itemStatsJson = JsonConvert.SerializeObject(dto.itemStats ?? new object());
            int realmId = (int)player.Realm;

            GameLoopService.Instance.Post(static async state =>
            {
                var (context, p, tcs, idNb, name, statsJson, realmId2, price) = state;
                try
                {
                    // Count open + assigned orders for this player.
                    var activeOrders = GameServer.Database.SelectObjects<DbCraftOrder>(
                        DB.Column("OrdererName").IsEqualTo(p.Name)
                        .And(DB.Column("Status").IsIn(new[] { "open", "assigned" }))
                    );

                    if (activeOrders.Count >= 20)
                    {
                        await context.Response.WriteAsJsonAsync(new { success = false, error = "Order limit reached (max 20)" });
                        tcs.SetResult();
                        return;
                    }

                    if (p.GetCurrentMoney() < price)
                    {
                        await context.Response.WriteAsJsonAsync(new { success = false, error = "Insufficient funds" });
                        tcs.SetResult();
                        return;
                    }

                    if (!p.RemoveMoney(price))
                    {
                        await context.Response.WriteAsJsonAsync(new { success = false, error = "Insufficient funds" });
                        tcs.SetResult();
                        return;
                    }

                    var now = DateTime.UtcNow;
                    var order = new DbCraftOrder
                    {
                        OrdererName = p.Name,
                        RealmId = realmId2,
                        ItemIdNb = idNb,
                        ItemName = name,
                        ItemStats = statsJson,
                        Quantity = 1,
                        PricePerUnit = price,
                        TotalEscrowed = price,
                        Status = "open",
                        AssignedTo = null,
                        AssignedAt = DateTime.MinValue,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };

                    GameServer.Database.AddObject(order);

                    await context.Response.WriteAsJsonAsync(new { success = true, orderId = order.ObjectId });
                }
                catch (Exception ex)
                {
                    log.Error("CraftOrderPlace error", ex);
                    await context.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
                }
                finally
                {
                    tcs.SetResult();
                }
            }, (context: c, player, taskCompletionSource, trimmedIdNb, trimmedName, itemStatsJson, realmId, dto.price));

            await taskCompletionSource.Task;
        }

        public sealed class CraftOrderPlaceDto
        {
            public string itemIdNb { get; set; }
            public string itemName { get; set; }
            public object itemStats { get; set; }
            public long price { get; set; }
        }
    }
}
