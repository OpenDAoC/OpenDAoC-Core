using DOL.Database;
using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// Shared utilities for the Craft Orders API endpoints.
    /// </summary>
    public static class CraftOrderHelper
    {
        private sealed class OrderLockEntry
        {
            public readonly SemaphoreSlim Semaphore = new(1, 1);
            public int RefCount = 1;
        }

        // Per-order application-level locks (equivalent to SELECT ... FOR UPDATE).
        private static readonly ConcurrentDictionary<string, OrderLockEntry> _orderLocks = new();

        /// <summary>Returns (or creates) the semaphore for the given order ID.</summary>
        public static SemaphoreSlim GetOrderLock(string orderId)
        {
            while (true)
            {
                if (_orderLocks.TryGetValue(orderId, out OrderLockEntry existing))
                {
                    while (true)
                    {
                        int currentRefCount = Volatile.Read(ref existing.RefCount);
                        if (currentRefCount == 0)
                            break;

                        if (Interlocked.CompareExchange(ref existing.RefCount, currentRefCount + 1, currentRefCount) == currentRefCount)
                            return existing.Semaphore;
                    }

                    continue;
                }

                var created = new OrderLockEntry();
                if (_orderLocks.TryAdd(orderId, created))
                    return created.Semaphore;

                created.Semaphore.Dispose();
            }
        }

        /// <summary>Releases an order lock and removes idle lock entries from the cache.</summary>
        public static void ReleaseOrderLock(string orderId, SemaphoreSlim orderLock)
        {
            orderLock.Release();

            if (!_orderLocks.TryGetValue(orderId, out OrderLockEntry entry))
                return;

            if (!ReferenceEquals(entry.Semaphore, orderLock))
                return;

            if (Interlocked.Decrement(ref entry.RefCount) != 0)
                return;

            if (_orderLocks.TryRemove(new KeyValuePair<string, OrderLockEntry>(orderId, entry)))
                entry.Semaphore.Dispose();
        }

        /// <summary>
        /// Checks whether a live inventory item satisfies the craft-order spec
        /// stored in <paramref name="orderStatsJson"/>.
        ///
        /// The JSON has the shape:
        /// <code>
        /// {
        ///   "slotName": "Arms",
        ///   "armor": { "itemIdNb": "...", "itemName": "...", "level": 51, "af": 51, "minQuality": 98 },
        ///   "gems":  [ { "bonusType": 1, "bonusValue": 13, ... }, ... ]
        /// }
        /// </code>
        ///
        /// Checks performed (order-independent):
        ///   • armor.af         → item.DPS_AF == af
        ///   • armor.level      → item.Level  == level
        ///   • armor.minQuality → item.Quality >= minQuality
        ///   • each gem         → some (BonusNType == bonusType AND BonusN == bonusValue) pair
        ///     exists on the item (any slot, order does not matter)
        ///
        /// Returns true when orderStatsJson is null/empty/"{}".
        /// </summary>
        public static bool ItemMatchesOrderStats(DbInventoryItem item, string orderStatsJson)
        {
            if (string.IsNullOrWhiteSpace(orderStatsJson))
                return true;

            JObject spec;
            try { spec = JObject.Parse(orderStatsJson); }
            catch { return true; }

            if (!spec.HasValues)
                return true;

            // ── Armor section ────────────────────────────────────────────────
            // Only minQuality is checked — af and level are template-determined
            // and already guaranteed by the id_nb prefix match.
            JObject armor = spec["armor"] as JObject;
            if (armor != null)
            {
                if (armor["minQuality"] != null && item.Quality < armor["minQuality"].Value<int>())
                    return false;
            }

            // Equipment requests use craftedItem instead of the legacy armor block.
            JObject craftedItem = spec["craftedItem"] as JObject;
            if (craftedItem != null &&
                craftedItem["minQuality"] != null &&
                item.Quality < craftedItem["minQuality"].Value<int>())
            {
                return false;
            }

            // ── Gems section (order-independent bonus matching) ───────────────
            JArray gems = spec["gems"] as JArray;
            if (gems != null && gems.Count > 0)
            {
                // Collect all (bonusType, bonusValue) pairs present on the item.
                var itemBonuses = new List<(int type, int value)>
                {
                    (item.Bonus1Type,  item.Bonus1),
                    (item.Bonus2Type,  item.Bonus2),
                    (item.Bonus3Type,  item.Bonus3),
                    (item.Bonus4Type,  item.Bonus4),
                    (item.Bonus5Type,  item.Bonus5),
                    (item.Bonus6Type,  item.Bonus6),
                    (item.Bonus7Type,  item.Bonus7),
                    (item.Bonus8Type,  item.Bonus8),
                    (item.Bonus9Type,  item.Bonus9),
                    (item.Bonus10Type, item.Bonus10),
                };

                // Work from a copy so each item bonus slot is consumed at most once.
                var remaining = new List<(int type, int value)>(itemBonuses);

                foreach (JToken gem in gems)
                {
                    JObject g = gem as JObject;
                    if (g == null) continue;

                    JToken btToken = g["bonusType"];
                    JToken bvToken = g["bonusValue"];
                    if (btToken == null || bvToken == null) continue;

                    int requiredType  = btToken.Value<int>();
                    int requiredValue = bvToken.Value<int>();

                    int idx = remaining.FindIndex(b => b.type == requiredType && b.value == requiredValue);
                    if (idx < 0)
                        return false;

                    remaining.RemoveAt(idx);
                }
            }

            return true;
        }

        public static bool TryGetRequiredCraftSkill(string orderStatsJson, out eCraftingSkill skill)
        {
            skill = eCraftingSkill.NoCrafting;
            if (string.IsNullOrWhiteSpace(orderStatsJson))
                return false;

            try
            {
                JToken token = JObject.Parse(orderStatsJson)["requiredCraftSkill"];
                if (token == null || !int.TryParse(token.ToString(), out int value) ||
                    value <= (int)eCraftingSkill.NoCrafting || value > (int)eCraftingSkill._Last)
                    return false;

                skill = (eCraftingSkill)value;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsVisibleForCraftSkill(string orderStatsJson, eCraftingSkill requestedSkill)
        {
            return !TryGetRequiredCraftSkill(orderStatsJson, out eCraftingSkill required) || required == requestedSkill;
        }
    }
}
