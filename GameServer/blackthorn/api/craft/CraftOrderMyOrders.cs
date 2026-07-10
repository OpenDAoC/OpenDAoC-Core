using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/myOrders", "Get orders assigned to me and my placed orders")]
    public class CraftOrderMyOrders : InGameRouteHandler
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

            string playerName = player.Name;

            try
            {
                // Query A: orders assigned to this crafter.
                var assignedToMe = GameServer.Database.SelectObjects<DbCraftOrder>(
                    DB.Column("AssignedTo").IsEqualTo(playerName)
                    .And(DB.Column("Status").IsEqualTo("assigned"))
                );

                // Query B: orders placed by this player (open or assigned).
                var myPlaced = GameServer.Database.SelectObjects<DbCraftOrder>(
                    DB.Column("OrdererName").IsEqualTo(playerName)
                    .And(DB.Column("Status").IsIn(new[] { "open", "assigned" }))
                );

                var assignedToMeResult = assignedToMe.Select(o => new
                {
                    id = o.ObjectId,
                    ordererName = o.OrdererName,
                    itemIdNb = o.ItemIdNb,
                    itemName = o.ItemName,
                    itemStats = DeserializeStats(o.ItemStats),
                    quantity = o.Quantity,
                    assignedAt = o.AssignedAt == DateTime.MinValue ? null : o.AssignedAt.ToString("o"),
                }).ToList();

                // Exclude any order that also appears in assignedToMe (guard for the impossible
                // "placed-by and assigned-to same person" edge case).
                var assignedIds = assignedToMe.Select(o => o.ObjectId).ToHashSet();
                var myOpenResult = myPlaced
                    .Where(o => !assignedIds.Contains(o.ObjectId))
                    .Select(o => new
                    {
                        id = o.ObjectId,
                        itemIdNb = o.ItemIdNb,
                        itemName = o.ItemName,
                        templateName = o.TemplateName,
                        itemStats = DeserializeStats(o.ItemStats),
                        quantity = o.Quantity,
                        status = o.Status,
                        assignedTo = o.AssignedTo,
                        assignedAt = o.AssignedAt == DateTime.MinValue ? null : o.AssignedAt.ToString("o"),
                        createdAt = o.CreatedAt.ToString("o"),
                        pendingPrice = o.PendingPrice > 0 ? (long?)o.PendingPrice : null,
                        pendingPriceCrafterName = o.PendingPrice > 0 ? o.PendingPriceCrafterName : null,
                    }).ToList();

                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(JsonConvert.SerializeObject(new
                {
                    success = true,
                    assignedToMe = assignedToMeResult,
                    myOpenOrders = myOpenResult,
                }));
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderMyOrders error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        private static JToken DeserializeStats(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return new JObject();
            try { return JToken.Parse(json); }
            catch { return new JObject(); }
        }
    }
}
