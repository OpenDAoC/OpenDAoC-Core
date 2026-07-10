using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/declinePrice", "Decline a pending price quote")]
    public class CraftOrderDeclinePrice : InGameRouteHandler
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

            CraftOrderDeclinePriceDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderDeclinePriceDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;
            string ownerName = player.Name;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId);

                if (order == null || !string.Equals(order.OrdererName, ownerName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order not found" });
                    return;
                }

                if (order.Status != "open")
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order is not open" });
                    return;
                }

                string declinedCrafterName = order.PendingPriceCrafterName;

                order.PendingPrice = 0;
                order.PendingPriceCrafterId = null;
                order.PendingPriceCrafterName = null;
                order.UpdatedAt = DateTime.UtcNow;
                GameServer.Database.SaveObject(order);

                // Best-effort in-game notification to the crafter.
                if (!string.IsNullOrWhiteSpace(declinedCrafterName))
                {
                    string itemName = order.ItemName;
                    GameLoopService.Instance.Post(static state =>
                    {
                        var (crafter, item) = state;
                        try
                        {
                            GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafter);
                            if (crafterPlayer != null)
                            {
                                crafterPlayer.Out.SendMessage(
                                    $"[Craft Orders] Your price quote for '{item}' was declined.",
                                    eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            }
                        }
                        catch (Exception ex)
                        {
                            log.Error("CraftOrderDeclinePrice notification error", ex);
                        }
                    }, (declinedCrafterName, itemName));
                }

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderDeclinePrice error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
            finally
            {
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
            }
        }

        public sealed class CraftOrderDeclinePriceDto
        {
            public string orderId { get; set; }
        }
    }
}
