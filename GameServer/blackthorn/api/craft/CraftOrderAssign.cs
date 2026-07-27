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
    [APIRoute(APIMethod.POST, "/craft/order/assign", "Claim an open craft order")]
    public class CraftOrderAssign : InGameRouteHandler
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

            CraftOrderAssignDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderAssignDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            if (!Guid.TryParse(dto.orderId, out _) && dto.orderId.Length < 10)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Invalid orderId" });
                return;
            }

            string orderId = dto.orderId;
            string crafterName = player.Name;
            int crafterRealm = (int)player.Realm;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId);

                if (order == null)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order not found" });
                    return;
                }

                if (order.RealmId != crafterRealm)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order not found" });
                    return;
                }

                if (string.Equals(order.OrdererName, crafterName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Cannot assign your own order" });
                    return;
                }

                if (order.Status != "open")
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order already taken" });
                    return;
                }

                if (CraftOrderHelper.TryGetRequiredCraftSkill(order.ItemStats, out eCraftingSkill requiredSkill) &&
                    player.GetCraftingSkillValue(requiredSkill) < 1)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = $"This order requires {requiredSkill}" });
                    return;
                }

                // Check crafter's current assignment count (< 10).
                var currentAssignments = GameServer.Database.SelectObjects<DbCraftOrder>(
                    DB.Column("AssignedTo").IsEqualTo(crafterName)
                    .And(DB.Column("Status").IsEqualTo("assigned"))
                );

                if (currentAssignments.Count >= 10)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Assignment limit reached (max 10)" });
                    return;
                }

                var now = DateTime.UtcNow;
                order.Status = "assigned";
                order.AssignedTo = crafterName;
                order.AssignedAt = now;
                order.UpdatedAt = now;

                GameServer.Database.SaveObject(order);

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderAssign error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
            finally
            {
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
            }
        }

        public sealed class CraftOrderAssignDto
        {
            public string orderId { get; set; }
        }
    }
}
