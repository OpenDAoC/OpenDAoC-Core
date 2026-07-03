using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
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

            if (!CharacterModeRules.CanUseSharedCrafting(player, true))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Race to 50 characters cannot use craft orders" });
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
                // Resolve orderer ObjectId on the API thread so the game-loop lambda needs no DB call.
                string ordererObjectId = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(ordererName))?.ObjectId;
                GameLoopService.Instance.Post(static state =>
                {
                    var (orderer, crafter, item, tmplName, price, ordererObjId) = state;
                    try
                    {
                        string orderLabel = string.IsNullOrWhiteSpace(tmplName) ? item : $"{item} ({tmplName})";

                        string ordererMsg = $"[Craft Orders] {crafter} has quoted {Money.GetString(price)} for your order: {orderLabel}. Accept/Decline in my orders in the template builder.";
                        GamePlayer ordererPlayer = ClientService.Instance.GetPlayerByExactName(orderer);
                        if (ordererPlayer != null)
                        {
                            ordererPlayer.Out.SendMessage(ordererMsg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else if (!string.IsNullOrEmpty(ordererObjId))
                        {
                            PendingIngameMessageService.QueueSystemMessage(ordererObjId, "craft_order", ordererMsg);
                        }

                        // Confirm to the crafter that their quote was sent
                        GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafter);
                        if (crafterPlayer != null)
                        {
                            crafterPlayer.Out.SendMessage(
                                $"[Craft Orders] Your price quote of {Money.GetString(price)} for '{orderLabel}' has been sent to {orderer}.",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderRequestPrice notification error", ex);
                    }
                }, (ordererName, crafterName, itemName, templateName, priceCopper, ordererObjectId));

                await c.Response.WriteAsJsonAsync(new { success = true });
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderRequestPrice error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
            finally
            {
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
            }
        }

        public sealed class CraftOrderRequestPriceDto
        {
            public string orderId { get; set; }
            public long priceCopper { get; set; }
        }
    }
}
