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
    [APIRoute(APIMethod.POST, "/craft/order/requestPrice", "Submit a price quote for a craft order")]
    public class CraftOrderRequestPrice : InGameRouteHandler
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

            CraftOrderRequestPriceDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderRequestPriceDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId) || dto.priceCopper <= 0)
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;
            string crafterName = player.Name;
            string crafterId = player.InternalID;
            long priceCopper = dto.priceCopper;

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

                if (order.Status != "open")
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order is not open" });
                    return;
                }

                if (string.Equals(order.OrdererName, crafterName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Cannot quote your own order" });
                    return;
                }

                order.PendingPrice = priceCopper;
                order.PendingPriceCrafterId = crafterId;
                order.PendingPriceCrafterName = crafterName;
                order.UpdatedAt = DateTime.UtcNow;
                GameServer.Database.SaveObject(order);

                // Best-effort in-game notification to the order owner.
                string ordererName = order.OrdererName;
                string itemName = order.ItemName;
                string templateName = order.TemplateName;
                GameLoopService.Instance.Post(static async state =>
                {
                    var (orderer, crafter, item, tmplName, price) = state;
                    try
                    {
                        GamePlayer ordererPlayer = ClientService.Instance.GetPlayerByExactName(orderer);
                        if (ordererPlayer != null)
                        {
                            string orderLabel = string.IsNullOrWhiteSpace(tmplName) ? item : $"{item} ({tmplName})";
                            ordererPlayer.Out.SendMessage(
                                $"[Craft Orders] {crafter} has quoted {Money.GetString(price)} for your order: {orderLabel}. Accept/Decline in my orders in the template builder.",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderRequestPrice notification error", ex);
                    }
                }, (ordererName, crafterName, itemName, templateName, priceCopper));

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderRequestPrice error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
            finally
            {
                orderLock.Release();
            }
        }

        public sealed class CraftOrderRequestPriceDto
        {
            public string orderId { get; set; }
            public long priceCopper { get; set; }
        }
    }
}
