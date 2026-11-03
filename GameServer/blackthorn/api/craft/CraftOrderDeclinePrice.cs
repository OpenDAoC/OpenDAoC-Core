using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Declines bids on an order. Pass a crafterId to decline that one bid, or omit it to decline
    /// every bid at once. Declining frees a slot, so a locked order goes straight back to taking
    /// bids rather than waiting until the buyer has cleared all three.
    /// </summary>
    [APIRoute(APIMethod.POST, "/craft/order/declinePrice", "Decline one bid, or all bids, on a craft order")]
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
            string declinedCrafterId = string.IsNullOrWhiteSpace(dto.crafterId) ? null : dto.crafterId;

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

                if (!CraftOrderHelper.IsBidding(order))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order is not open" });
                    return;
                }

                CraftOrderHelper.MigrateLegacyBid(order);
                IList<DbCraftOrderBid> bids = CraftOrderHelper.LoadBids(orderId);

                var declined = new List<DbCraftOrderBid>(bids.Count);
                int remainingBids = 0;

                for (int i = 0; i < bids.Count; i++)
                {
                    DbCraftOrderBid bid = bids[i];

                    if (declinedCrafterId == null
                        || string.Equals(bid.CrafterId, declinedCrafterId, StringComparison.OrdinalIgnoreCase))
                    {
                        declined.Add(bid);
                    }
                    else
                    {
                        remainingBids++;
                    }
                }

                if (declined.Count == 0)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "That bid is no longer available" });
                    return;
                }

                CraftOrderHelper.DeleteBids(declined);
                CraftOrderHelper.SyncBiddingStatus(order, remainingBids);
                order.UpdatedAt = DateTime.UtcNow;
                GameServer.Database.SaveObject(order);

                string itemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                    ? order.ItemName
                    : $"{order.ItemName} ({order.TemplateName})";

                var declinedCrafters = new List<(string Name, string ObjectId, long Price)>(declined.Count);
                for (int i = 0; i < declined.Count; i++)
                    declinedCrafters.Add((declined[i].CrafterName, declined[i].CrafterId, declined[i].PriceCopper));

                GameLoopService.Instance.Post(static state =>
                {
                    var (crafters, item) = state;
                    try
                    {
                        for (int i = 0; i < crafters.Count; i++)
                        {
                            var (name, objectId, price) = crafters[i];

                            if (string.IsNullOrWhiteSpace(name))
                                continue;

                            GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(name);
                            CraftOrderHelper.NotifyPlayer(crafterPlayer, objectId,
                                $"[Craft Orders] Your bid of {Money.GetString(price)} for '{item}' was declined.");
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderDeclinePrice notification error", ex);
                    }
                }, (declinedCrafters, itemLabel));

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    declinedCount = declined.Count,
                    bidCount = remainingBids,
                    maxBids = CraftOrderHelper.MaxBidsPerOrder,
                    status = order.Status,
                });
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

            /// <summary>Crafter character ObjectId to decline. Omit to decline every bid.</summary>
            public string crafterId { get; set; }
        }
    }
}
