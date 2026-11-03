using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using DOL.GS.Services;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Places a crafter's bid on an order.
    ///
    /// An order takes at most <see cref="CraftOrderHelper.MaxBidsPerOrder"/> bids, one per account:
    /// bidding again replaces that account's own bid instead of taking another slot. The order
    /// locks to "bids_full" on the last slot and reopens whenever the buyer declines one.
    /// </summary>
    [APIRoute(APIMethod.POST, "/craft/order/requestPrice", "Submit a price bid for a craft order")]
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
            string crafterAccountName = player.Client?.Account?.Name;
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

                if (order.Status == CraftOrderHelper.StatusBidsFull)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "This order already has the maximum number of bids" });
                    return;
                }

                if (order.Status != CraftOrderHelper.StatusOpen)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Order is not open" });
                    return;
                }

                if (string.Equals(order.OrdererName, crafterName, StringComparison.OrdinalIgnoreCase))
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Cannot bid on your own order" });
                    return;
                }

                if (CraftOrderHelper.TryGetRequiredCraftSkill(order.ItemStats, out eCraftingSkill requiredSkill) &&
                    player.GetCraftingSkillValue(requiredSkill) < 1)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = $"This order requires {requiredSkill}" });
                    return;
                }

                // Winning a bid is what assigns an order now, so the assignment cap is enforced
                // here rather than at assignment time.
                var currentAssignments = GameServer.Database.SelectObjects<DbCraftOrder>(
                    DB.Column("AssignedTo").IsEqualTo(crafterName)
                    .And(DB.Column("Status").IsEqualTo(CraftOrderHelper.StatusAssigned))
                );

                if (currentAssignments.Count >= 10)
                {
                    await c.Response.WriteAsJsonAsync(new { success = false, error = "Assignment limit reached (max 10)" });
                    return;
                }

                CraftOrderHelper.MigrateLegacyBid(order);
                IList<DbCraftOrderBid> bids = CraftOrderHelper.LoadBids(orderId);

                DbCraftOrderBid ownBid = FindOwnBid(bids, crafterId, crafterAccountName);
                bool isReplacement = ownBid != null;

                if (isReplacement)
                {
                    ownBid.CrafterId = crafterId;
                    ownBid.CrafterName = crafterName;
                    ownBid.PriceCopper = priceCopper;
                    ownBid.CreatedAt = DateTime.UtcNow;
                    GameServer.Database.SaveObject(ownBid);
                }
                else
                {
                    if (bids.Count >= CraftOrderHelper.MaxBidsPerOrder)
                    {
                        await c.Response.WriteAsJsonAsync(new { success = false, error = "This order already has the maximum number of bids" });
                        return;
                    }

                    GameServer.Database.AddObject(new DbCraftOrderBid
                    {
                        OrderId = orderId,
                        CrafterId = crafterId,
                        CrafterName = crafterName,
                        CrafterAccountName = crafterAccountName,
                        PriceCopper = priceCopper,
                        CreatedAt = DateTime.UtcNow,
                    });
                }

                int bidCount = isReplacement ? bids.Count : bids.Count + 1;
                CraftOrderHelper.SyncBiddingStatus(order, bidCount);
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
                    var (orderer, crafter, item, tmplName, price, ordererObjId, replaced, count) = state;
                    try
                    {
                        string orderLabel = string.IsNullOrWhiteSpace(tmplName) ? item : $"{item} ({tmplName})";
                        string verb = replaced ? "updated their bid to" : "bid";

                        string ordererMsg = $"[Craft Orders] {crafter} has {verb} {Money.GetString(price)} for your order: {orderLabel} " +
                            $"({count} of {CraftOrderHelper.MaxBidsPerOrder} bids). Accept/Decline in my orders in the template builder.";
                        GamePlayer ordererPlayer = ClientService.Instance.GetPlayerByExactName(orderer);
                        CraftOrderHelper.NotifyPlayer(ordererPlayer, ordererObjId, ordererMsg);

                        GamePlayer crafterPlayer = ClientService.Instance.GetPlayerByExactName(crafter);
                        if (crafterPlayer != null)
                        {
                            crafterPlayer.Out.SendMessage(
                                $"[Craft Orders] Your bid of {Money.GetString(price)} for '{orderLabel}' has been sent to {orderer}.",
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderRequestPrice notification error", ex);
                    }
                }, (ordererName, crafterName, itemName, templateName, priceCopper, ordererObjectId, isReplacement, bidCount));

                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    replacedOwnBid = isReplacement,
                    bidCount,
                    maxBids = CraftOrderHelper.MaxBidsPerOrder,
                    status = order.Status,
                });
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

        /// <summary>
        /// Finds this bidder's existing bid. Matched by account so alts cannot each take a slot,
        /// falling back to the character for legacy bids with no account recorded.
        /// </summary>
        private static DbCraftOrderBid FindOwnBid(IList<DbCraftOrderBid> bids, string crafterId, string crafterAccountName)
        {
            for (int i = 0; i < bids.Count; i++)
            {
                DbCraftOrderBid bid = bids[i];

                if (!string.IsNullOrWhiteSpace(crafterAccountName)
                    && string.Equals(bid.CrafterAccountName, crafterAccountName, StringComparison.OrdinalIgnoreCase))
                {
                    return bid;
                }

                if (string.Equals(bid.CrafterId, crafterId, StringComparison.OrdinalIgnoreCase))
                    return bid;
            }

            return null;
        }

        public sealed class CraftOrderRequestPriceDto
        {
            public string orderId { get; set; }
            public long priceCopper { get; set; }
        }
    }
}
