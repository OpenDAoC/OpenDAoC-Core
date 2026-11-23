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
    /// Accepts one crafter's bid, escrows its price, and assigns the order to that crafter.
    /// The losing bidders are told their bid was not chosen, and every bid is cleared.
    /// </summary>
    [APIRoute(APIMethod.POST, "/craft/order/acceptPrice", "Accept a crafter's bid and escrow payment")]
    public class CraftOrderAcceptPrice : InGameRouteHandler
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

            CraftOrderAcceptPriceDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderAcceptPriceDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId) || string.IsNullOrWhiteSpace(dto.crafterId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;
            string crafterId = dto.crafterId;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (owner, responseCompletionSource, orderId2, crafterId2, orderLock2) = state;
                    try
                    {
                        responseCompletionSource.SetResult(Accept(owner, orderId2, crafterId2));
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderAcceptPrice error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        CraftOrderHelper.ReleaseOrderLock(orderId2, orderLock2);
                    }
                }, (player, responseCompletionSource, orderId, crafterId, orderLock));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderAcceptPrice outer error", ex);
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        /// <summary>Runs on the game loop with the order lock held.</summary>
        private static object Accept(BTPlayer owner, string orderId, string crafterId)
        {
            DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId);

            if (order == null || !string.Equals(order.OrdererName, owner.Name, StringComparison.OrdinalIgnoreCase))
                return new { success = false, error = "Order not found" };

            if (!CraftOrderHelper.IsBidding(order))
                return new { success = false, error = "Order is not open" };

            CraftOrderHelper.MigrateLegacyBid(order);
            IList<DbCraftOrderBid> bids = CraftOrderHelper.LoadBids(orderId);

            DbCraftOrderBid acceptedBid = null;

            for (int i = 0; i < bids.Count; i++)
            {
                if (string.Equals(bids[i].CrafterId, crafterId, StringComparison.OrdinalIgnoreCase))
                {
                    acceptedBid = bids[i];
                    break;
                }
            }

            if (acceptedBid == null)
                return new { success = false, error = "That bid is no longer available" };

            long price = acceptedBid.PriceCopper;

            if (price <= 0)
                return new { success = false, error = "That bid is no longer available" };

            if (owner.GetCurrentMoney() < price)
                return new { success = false, error = "Insufficient funds" };

            string crafterName = acceptedBid.CrafterName;
            var now = DateTime.UtcNow;
            order.TotalEscrowed = price;
            order.PricePerUnit = price;
            order.Status = CraftOrderHelper.StatusAssigned;
            order.AssignedTo = crafterName;
            order.AssignedAt = now;
            order.UpdatedAt = now;
            order.PendingPrice = 0;
            order.PendingPriceCrafterId = null;
            order.PendingPriceCrafterName = null;

            // Bidding is over: the winner is recorded on the order itself.
            if (!owner.TrySettleMoney(-price, default, EMoneySink.CraftOrder, null, [order], []))
                return new { success = false, error = "Could not fund order escrow" };

            CraftOrderHelper.ClearAllBids(order);
            InventoryLogging.LogInventoryAction(owner, owner, eInventoryActionType.Other, price);

            string itemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                ? order.ItemName
                : $"{order.ItemName} ({order.TemplateName})";

            GamePlayer winner = ClientService.Instance.GetPlayerByExactName(crafterName);
            CraftOrderHelper.NotifyPlayer(winner, acceptedBid.CrafterId,
                $"[Craft Orders] Your bid of {Money.GetString(price)} for '{itemLabel}' was accepted! Please craft and deliver the item.");

            for (int i = 0; i < bids.Count; i++)
            {
                DbCraftOrderBid losingBid = bids[i];

                if (ReferenceEquals(losingBid, acceptedBid))
                    continue;

                GamePlayer loser = ClientService.Instance.GetPlayerByExactName(losingBid.CrafterName);
                CraftOrderHelper.NotifyPlayer(loser, losingBid.CrafterId,
                    $"[Craft Orders] Your bid of {Money.GetString(losingBid.PriceCopper)} for '{itemLabel}' was not chosen. {owner.Name} accepted another crafter's bid.");
            }

            owner.Out.SendMessage(
                $"[Craft Orders] You accepted {crafterName}'s bid of {Money.GetString(price)} for '{itemLabel}'. {crafterName} will now craft and deliver the item.",
                eChatType.CT_System, eChatLoc.CL_SystemWindow);

            return new { success = true, crafterName, copperEscrowed = price };
        }

        public sealed class CraftOrderAcceptPriceDto
        {
            public string orderId { get; set; }

            /// <summary>Crafter character ObjectId, as returned in each bid by /craft/order/myOrders.</summary>
            public string crafterId { get; set; }
        }
    }
}
