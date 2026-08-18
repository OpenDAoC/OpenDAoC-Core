using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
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
                    .And(DB.Column("Status").IsEqualTo(CraftOrderHelper.StatusAssigned))
                );

                // Query B: orders placed by this player that are still live.
                var myPlaced = GameServer.Database.SelectObjects<DbCraftOrder>(
                    DB.Column("OrdererName").IsEqualTo(playerName)
                    .And(DB.Column("Status").IsIn(new[]
                    {
                        CraftOrderHelper.StatusOpen,
                        CraftOrderHelper.StatusBidsFull,
                        CraftOrderHelper.StatusAssigned,
                    }))
                );

                DateTime now = DateTime.UtcNow;

                var assignedToMeResult = assignedToMe.Select(o => new
                {
                    id = o.ObjectId,
                    ordererName = o.OrdererName,
                    itemIdNb = o.ItemIdNb,
                    itemName = o.ItemName,
                    itemStats = DeserializeStats(o.ItemStats),
                    quantity = o.Quantity,
                    assignedAt = o.AssignedAt == DateTime.MinValue ? null : o.AssignedAt.ToString("o"),
                    cancelMinutesRemaining = CraftOrderHelper.GetCancelLockoutMinutesRemaining(o, now),
                }).ToList();

                // Exclude any order that also appears in assignedToMe (guard for the impossible
                // "placed-by and assigned-to same person" edge case).
                var assignedIds = assignedToMe.Select(o => o.ObjectId).ToHashSet();
                var myOpenOrders = myPlaced.Where(o => !assignedIds.Contains(o.ObjectId)).ToList();
                Dictionary<string, List<DbCraftOrderBid>> bidsByOrderId = LoadBidsByOrder(myOpenOrders);
                var myOpenResult = myOpenOrders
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
                        bids = SerializeBids(o, bidsByOrderId),
                        maxBids = CraftOrderHelper.MaxBidsPerOrder,
                        cancelMinutesRemaining = CraftOrderHelper.GetCancelLockoutMinutesRemaining(o, now),
                    }).ToList();

                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(JsonConvert.SerializeObject(new
                {
                    success = true,
                    assignedToMe = assignedToMeResult,
                    myOpenOrders = myOpenResult,
                    myBids = LoadMyOutstandingBids(player),
                }));
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderMyOrders error", ex);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        /// <summary>
        /// Bids this account still has standing on other players' orders.
        ///
        /// This is the crafter's source of truth for "I have bid on this order": a bid that was
        /// declined, accepted, or cancelled is simply absent here, so the client never has to
        /// remember bid state locally and cannot show a bid that no longer exists.
        /// </summary>
        private static List<object> LoadMyOutstandingBids(BTPlayer player)
        {
            string accountName = player.Client?.Account?.Name;
            WhereClause bidFilter = DB.Column("CrafterId").IsEqualTo(player.InternalID);

            // Matched on account as well as character, so a crafter sees bids placed by their alts
            // — the same scope as the one-bid-per-account rule.
            if (!string.IsNullOrWhiteSpace(accountName))
                bidFilter = bidFilter.Or(DB.Column("CrafterAccountName").IsEqualTo(accountName));

            var bids = GameServer.Database.SelectObjects<DbCraftOrderBid>(bidFilter);
            var result = new List<object>(bids.Count);

            if (bids.Count == 0)
                return result;

            var orderIds = new string[bids.Count];
            for (int i = 0; i < bids.Count; i++)
                orderIds[i] = bids[i].OrderId;

            var orders = GameServer.Database.SelectObjects<DbCraftOrder>(DB.Column("CraftOrders_ID").IsIn(orderIds));
            var ordersById = new Dictionary<string, DbCraftOrder>(orders.Count);

            foreach (DbCraftOrder order in orders)
                ordersById[order.ObjectId] = order;

            for (int i = 0; i < bids.Count; i++)
            {
                DbCraftOrderBid bid = bids[i];

                // Drop bids whose order has moved on: they are not actionable and would read as
                // a live bid to the client.
                if (!ordersById.TryGetValue(bid.OrderId, out DbCraftOrder order) || !CraftOrderHelper.IsBidding(order))
                    continue;

                result.Add(new
                {
                    orderId = order.ObjectId,
                    ordererName = order.OrdererName,
                    itemIdNb = order.ItemIdNb,
                    itemName = order.ItemName,
                    templateName = order.TemplateName,
                    itemStats = DeserializeStats(order.ItemStats),
                    quantity = order.Quantity,
                    orderStatus = order.Status,
                    crafterId = bid.CrafterId,
                    crafterName = bid.CrafterName,
                    priceCopper = bid.PriceCopper,
                    createdAt = bid.CreatedAt.ToString("o"),
                });
            }

            return result;
        }

        private static Dictionary<string, List<DbCraftOrderBid>> LoadBidsByOrder(IList<DbCraftOrder> orders)
        {
            var bidsByOrderId = new Dictionary<string, List<DbCraftOrderBid>>(orders.Count);

            if (orders.Count == 0)
                return bidsByOrderId;

            var orderIds = new string[orders.Count];
            for (int i = 0; i < orders.Count; i++)
                orderIds[i] = orders[i].ObjectId;

            var bids = GameServer.Database.SelectObjects<DbCraftOrderBid>(DB.Column("OrderId").IsIn(orderIds));
            for (int i = 0; i < bids.Count; i++)
            {
                DbCraftOrderBid bid = bids[i];
                if (!bidsByOrderId.TryGetValue(bid.OrderId, out List<DbCraftOrderBid> orderBids))
                {
                    orderBids = new List<DbCraftOrderBid>();
                    bidsByOrderId[bid.OrderId] = orderBids;
                }

                orderBids.Add(bid);
            }

            return bidsByOrderId;
        }

        /// <summary>
        /// The order's outstanding bids, cheapest first. crafterId is what the buyer passes back
        /// to /craft/order/acceptPrice or /craft/order/declinePrice to pick one out.
        /// </summary>
        private static List<object> SerializeBids(
            DbCraftOrder order,
            IReadOnlyDictionary<string, List<DbCraftOrderBid>> bidsByOrderId)
        {
            IList<DbCraftOrderBid> loadedBids = Array.Empty<DbCraftOrderBid>();
            if (bidsByOrderId.TryGetValue(order.ObjectId, out List<DbCraftOrderBid> orderBids))
                loadedBids = orderBids;

            List<DbCraftOrderBid> bids = CraftOrderHelper.GetBidsForDisplay(order, loadedBids);
            bids.Sort(static (first, second) => first.PriceCopper.CompareTo(second.PriceCopper));

            var result = new List<object>(bids.Count);

            for (int i = 0; i < bids.Count; i++)
            {
                DbCraftOrderBid bid = bids[i];
                result.Add(new
                {
                    crafterId = bid.CrafterId,
                    crafterName = bid.CrafterName,
                    priceCopper = bid.PriceCopper,
                    createdAt = bid.CreatedAt.ToString("o"),
                });
            }

            return result;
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
