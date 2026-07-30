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

            if (!CharacterModeRules.CanUseSharedCrafting(player, true))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Race to 50 characters cannot use craft orders" });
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
                || string.IsNullOrWhiteSpace(dto.itemName))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string trimmedIdNb = dto.itemIdNb.Trim();
            string trimmedName = dto.itemName.Trim();
            string itemStatsJson = JsonConvert.SerializeObject(dto.itemStats ?? new object());
            string templateName = string.IsNullOrWhiteSpace(dto.templateName) ? null : dto.templateName.Trim();
            int realmId = (int)player.Realm;

            var responseCompletionSource = new TaskCompletionSource<object>();
            GameLoopService.Instance.Post(static state =>
            {
                var (p, responseCompletionSource, idNb, name, statsJson, tmplName, realmId2) = state;
                try
                {
                    // Count every live order for this player, bid-locked ones included.
                    var activeOrders = GameServer.Database.SelectObjects<DbCraftOrder>(
                        DB.Column("OrdererName").IsEqualTo(p.Name)
                        .And(DB.Column("Status").IsIn(new[]
                        {
                            CraftOrderHelper.StatusOpen,
                            CraftOrderHelper.StatusBidsFull,
                            CraftOrderHelper.StatusAssigned,
                        }))
                    );

                    if (activeOrders.Count >= 20)
                    {
                        responseCompletionSource.SetResult(new { success = false, error = "Order limit reached (max 20)" });
                        return;
                    }

                    var now = DateTime.UtcNow;
                    var order = new DbCraftOrder
                    {
                        OrdererName = p.Name,
                        RealmId = realmId2,
                        ItemIdNb = idNb,
                        ItemName = name,
                        TemplateName = tmplName,
                        ItemStats = statsJson,
                        Quantity = 1,
                        PricePerUnit = 0,
                        TotalEscrowed = 0,
                        Status = CraftOrderHelper.StatusOpen,
                        AssignedTo = null,
                        AssignedAt = DateTime.MinValue,
                        CreatedAt = now,
                        UpdatedAt = now,
                    };

                    GameServer.Database.AddObject(order);

                    responseCompletionSource.SetResult(new { success = true, orderId = order.ObjectId });
                }
                catch (Exception ex)
                {
                    log.Error("CraftOrderPlace error", ex);
                    responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                }
            }, (player, responseCompletionSource, trimmedIdNb, trimmedName, itemStatsJson, templateName, realmId));

            await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
            taskCompletionSource.SetResult();
            await taskCompletionSource.Task;
        }

        public sealed class CraftOrderPlaceDto
        {
            public string itemIdNb { get; set; }
            public string itemName { get; set; }
            public string templateName { get; set; }
            public object itemStats { get; set; }
        }
    }
}
