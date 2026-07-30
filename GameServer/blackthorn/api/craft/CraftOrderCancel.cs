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
    /// Cancels a craft order on behalf of either party.
    ///
    /// Buyer (OrdererName):
    ///   • "open"/"bids_full" → cancelled once BiddingCancelLockoutHours have passed since the
    ///     order was placed; outstanding bids are dropped and their crafters told.
    ///   • "assigned"         → cancelled once AssignedCancelLockoutHours have passed since it
    ///     was assigned.
    ///
    /// Seller (AssignedTo, "assigned" only):
    ///   • Allowed once the same assigned lockout has elapsed. The order returns to "open" so it
    ///     can be bid on again without the buyer re-entering the item spec, and the escrow goes
    ///     back to the buyer whether they are online or not.
    /// </summary>
    [APIRoute(APIMethod.POST, "/craft/order/cancel", "Cancel an open or assigned craft order and receive refund")]
    public class CraftOrderCancel : InGameRouteHandler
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

            CraftOrderCancelDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderCancelDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                // The whole mutation runs on the game loop: the refund may land on a live player,
                // and the order lock is held across it so no other handler can race the status.
                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (canceller, responseCompletionSource, orderId2, orderLock2) = state;
                    try
                    {
                        responseCompletionSource.SetResult(Cancel(canceller, orderId2));
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderCancel game-loop error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        CraftOrderHelper.ReleaseOrderLock(orderId2, orderLock2);
                    }
                }, (player, responseCompletionSource, orderId, orderLock));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderCancel error", ex);
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        /// <summary>Runs on the game loop with the order lock held.</summary>
        private static object Cancel(BTPlayer canceller, string orderId)
        {
            DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId);

            if (order == null)
                return new { success = false, error = "Order not found" };

            bool isBuyer = string.Equals(order.OrdererName, canceller.Name, StringComparison.OrdinalIgnoreCase);
            bool isSeller = !isBuyer
                && order.Status == CraftOrderHelper.StatusAssigned
                && string.Equals(order.AssignedTo, canceller.Name, StringComparison.OrdinalIgnoreCase);

            if (!isBuyer && !isSeller)
                return new { success = false, error = "Order not found" };

            DateTime now = DateTime.UtcNow;

            if (order.Status != CraftOrderHelper.StatusAssigned && (!isBuyer || !CraftOrderHelper.IsBidding(order)))
                return new { success = false, error = "Order cannot be cancelled" };

            int minutesRemaining = CraftOrderHelper.GetCancelLockoutMinutesRemaining(order, now);

            if (minutesRemaining > 0)
            {
                return new
                {
                    success = false,
                    error = $"This order cannot be cancelled for another {CraftOrderHelper.FormatCancelLockout(minutesRemaining)}.",
                    minutesRemaining,
                };
            }

            string itemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                ? order.ItemName
                : $"{order.ItemName} ({order.TemplateName})";

            long refundAmount = order.TotalEscrowed;
            string assignedCrafterName = order.AssignedTo;

            // Snapshot the bids before clearing them: everyone waiting on an answer gets told.
            List<DbCraftOrderBid> outstandingBids = CraftOrderHelper.GetBidsForDisplay(order);

            // Refund before the status write, so a failed credit leaves the order untouched.
            // The escrow is always the buyer's money, whichever party cancelled.
            if (!CraftOrderHelper.TryCreditPlayerMoney(order.OrdererName, refundAmount,
                    out GamePlayer buyerPlayer, out string buyerObjectId))
            {
                log.ErrorFormat("CraftOrderCancel: cannot refund {0} to orderer '{1}' on order {2} — character not found.",
                    refundAmount, order.OrdererName, orderId);
                return new { success = false, error = "Could not refund the buyer" };
            }

            // Escrow must be zeroed: a seller-cancelled order returns to "open" and can be
            // escrowed again, and a stale TotalEscrowed would pay out a second time.
            order.TotalEscrowed = 0;
            order.PricePerUnit = 0;
            order.UpdatedAt = now;
            CraftOrderHelper.ClearAllBids(order);

            if (isSeller)
            {
                // Back into the pool with a clean slate, so it can be bid on again.
                order.Status = CraftOrderHelper.StatusOpen;
                order.AssignedTo = null;
                order.AssignedAt = DateTime.MinValue;
            }
            else
            {
                order.Status = CraftOrderHelper.StatusCancelled;
            }

            GameServer.Database.SaveObject(order);

            string refundSuffix = refundAmount > 0
                ? $" Escrow of {Money.GetString(refundAmount)} was returned to the buyer."
                : "";

            if (isSeller)
            {
                canceller.Out.SendMessage(
                    $"[Craft Orders] You cancelled {order.OrdererName}'s order for '{itemLabel}'." + refundSuffix,
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                CraftOrderHelper.NotifyPlayer(buyerPlayer, buyerObjectId,
                    $"[Craft Orders] {canceller.Name} cancelled your order for '{itemLabel}'." +
                    (refundAmount > 0 ? $" {Money.GetString(refundAmount)} was refunded." : "") +
                    " The order is open again and can be quoted by another crafter.");
            }
            else if (!string.IsNullOrWhiteSpace(assignedCrafterName))
            {
                NotifyCrafterByName(assignedCrafterName,
                    $"[Craft Orders] {canceller.Name} cancelled the assigned order for '{itemLabel}'." + refundSuffix);
            }
            else
            {
                // Bidders are waiting on an answer that is never coming.
                for (int i = 0; i < outstandingBids.Count; i++)
                {
                    DbCraftOrderBid bid = outstandingBids[i];

                    if (string.IsNullOrWhiteSpace(bid.CrafterName))
                        continue;

                    GamePlayer bidder = ClientService.Instance.GetPlayerByExactName(bid.CrafterName);
                    CraftOrderHelper.NotifyPlayer(bidder, bid.CrafterId,
                        $"[Craft Orders] {canceller.Name} cancelled their order for '{itemLabel}'. Your bid of {Money.GetString(bid.PriceCopper)} no longer applies.");
                }
            }

            return new { success = true, copperRefunded = refundAmount, status = order.Status };
        }

        private static void NotifyCrafterByName(string crafterName, string message)
        {
            GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafterName);

            if (crafterPlayer != null)
            {
                crafterPlayer.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            string crafterObjectId = GameServer.Database.SelectObject<DbCoreCharacter>(
                DB.Column("Name").IsEqualTo(crafterName))?.ObjectId;

            CraftOrderHelper.NotifyPlayer(null, crafterObjectId, message);
        }

        public sealed class CraftOrderCancelDto
        {
            public string orderId { get; set; }
        }
    }
}
