using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/list", "List open craft orders grouped by player")]
    public class CraftOrderList : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        // The list is the same for everyone of a realm and craft skill, and every call read all of the
        // realm's open orders (thousands of rows, each one's stats JSON parsed) to build it: bot crafters
        // asking for it made it the largest read on the server. A few seconds' staleness is harmless,
        // since bidding and fulfilling check the order again.
        private const int CacheMilliseconds = 5000;
        private sealed record CachedList(string Json, long ExpiresAt);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Realm, eCraftingSkill? Skill), CachedList> _cachedLists = new();
        // Every craft skill's list is a filter of the same open orders of a realm. Loading them once per realm,
        // rather than once per (realm, skill), cut the repeated whole-realm selects that made this route 9% of
        // a server 10 GC trace (2026-11-07). The rows are only read here.
        private sealed record CachedRows(IList<DbCraftOrder> Orders, long ExpiresAt);
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, CachedRows> _cachedRows = new();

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

            int effectiveRealm = (int)player.Realm;
            eCraftingSkill? requestedCraftSkill = null;

            // Optional realm override from body.
            try
            {
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync();
                if (!string.IsNullOrWhiteSpace(body))
                {
                    var dto = JsonConvert.DeserializeObject<CraftOrderListDto>(body);
                    if (dto != null && dto.realm >= 1 && dto.realm <= 3)
                        effectiveRealm = dto.realm;
                    if (dto != null && dto.requiredCraftSkill > (int)eCraftingSkill.NoCrafting &&
                        dto.requiredCraftSkill <= (int)eCraftingSkill._Last)
                        requestedCraftSkill = (eCraftingSkill)dto.requiredCraftSkill;
                }
            }
            catch
            {
                // Body parsing failure is non-fatal; fall back to player realm.
            }

            var cacheKey = (effectiveRealm, requestedCraftSkill);
            long now = Environment.TickCount64;
            if (_cachedLists.TryGetValue(cacheKey, out var cached) && now < cached.ExpiresAt)
            {
                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(cached.Json);
                return;
            }

            try
            {
                if (!_cachedRows.TryGetValue(effectiveRealm, out CachedRows rows) || now >= rows.ExpiresAt)
                {
                    rows = new CachedRows(GameServer.Database.SelectObjects<DbCraftOrder>(
                        DB.Column("RealmId").IsEqualTo(effectiveRealm)
                        // Bid-locked orders are deliberately hidden: no further bids are accepted.
                        .And(DB.Column("Status").IsEqualTo(CraftOrderHelper.StatusOpen))
                    ), now + CacheMilliseconds);
                    _cachedRows[effectiveRealm] = rows;
                }
                var orders = rows.Orders;

                // Cap at 500.
                var capped = orders
                    .Where(o => !requestedCraftSkill.HasValue || CraftOrderHelper.IsVisibleForCraftSkill(o.ItemStats, requestedCraftSkill.Value))
                    .Take(500)
                    .ToList();

                var grouped = capped
                    .GroupBy(o => o.OrdererName)
                    .Select(g => new
                    {
                        playerName = g.Key,
                        orderCount = g.Count(),
                        orders = g.Select(o => new
                        {
                            id = o.ObjectId,
                            itemIdNb = o.ItemIdNb,
                            itemName = o.ItemName,
                            itemStats = DeserializeStats(o.ItemStats),
                            quantity = o.Quantity,
                            createdAt = o.CreatedAt.ToString("o"),
                        }).ToList(),
                    })
                    .OrderByDescending(g => g.orderCount)
                    .ToList();

                string json = JsonConvert.SerializeObject(new { success = true, players = grouped });
                // Expire with the rows it was built from, so a list is never older than one cache period.
                _cachedLists[cacheKey] = new CachedList(json, rows.ExpiresAt);
                c.Response.ContentType = "application/json";
                await c.Response.WriteAsync(json);
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderList error", ex);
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

        public sealed class CraftOrderListDto
        {
            public int realm { get; set; }
            public int requiredCraftSkill { get; set; }
        }
    }
}
