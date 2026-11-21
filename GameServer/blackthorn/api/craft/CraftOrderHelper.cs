using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    /// <summary>
    /// Shared utilities for the Craft Orders API endpoints.
    /// </summary>
    public static class CraftOrderHelper
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(
            System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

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
        /// Hours an order must sit in "assigned" before either party may cancel it.
        /// </summary>
        public const int AssignedCancelLockoutHours = 23;

        /// <summary>
        /// Hours after placement before the buyer may cancel an order that is still taking bids,
        /// so an order cannot be placed and pulled before crafters get a chance to bid.
        /// </summary>
        public const int BiddingCancelLockoutHours = 1;

        /// <summary>Bids an order accepts before it locks, at most one per account.</summary>
        public const int MaxBidsPerOrder = 3;

        /// <summary>Taking bids. Fewer than <see cref="MaxBidsPerOrder"/> bids stand.</summary>
        public const string StatusOpen = "open";

        /// <summary>Holding <see cref="MaxBidsPerOrder"/> bids: no new bids until the buyer decides.</summary>
        public const string StatusBidsFull = "bids_full";

        public const string StatusAssigned = "assigned";
        public const string StatusFulfilled = "fulfilled";
        public const string StatusCancelled = "cancelled";

        /// <summary>True while the buyer is still choosing a crafter, whether or not bidding is locked.</summary>
        public static bool IsBidding(DbCraftOrder order)
        {
            return order.Status == StatusOpen || order.Status == StatusBidsFull;
        }

        public static IList<DbCraftOrderBid> LoadBids(string orderId)
        {
            return GameServer.Database.SelectObjects<DbCraftOrderBid>(DB.Column("OrderId").IsEqualTo(orderId));
        }

        /// <summary>
        /// Bids on an order for display. Read-only: a pre-multi-bid order's PendingPrice columns
        /// are surfaced as a synthetic first bid rather than written, so read paths never race a
        /// concurrent bid. Mutating paths call <see cref="MigrateLegacyBid"/> instead.
        /// </summary>
        public static List<DbCraftOrderBid> GetBidsForDisplay(DbCraftOrder order)
        {
            return GetBidsForDisplay(order, LoadBids(order.ObjectId));
        }

        /// <summary>
        /// Bids on an order for display using bids already loaded by the caller. This allows list
        /// endpoints to bulk-load bids once while preserving legacy pending-price migration behavior.
        /// </summary>
        public static List<DbCraftOrderBid> GetBidsForDisplay(DbCraftOrder order, IList<DbCraftOrderBid> bids)
        {
            var result = new List<DbCraftOrderBid>(bids.Count + 1);

            foreach (DbCraftOrderBid bid in bids)
                result.Add(bid);

            if (order.PendingPrice > 0 && !string.IsNullOrWhiteSpace(order.PendingPriceCrafterId))
            {
                bool alreadyPresent = false;

                for (int i = 0; i < result.Count; i++)
                {
                    if (string.Equals(result[i].CrafterId, order.PendingPriceCrafterId, StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyPresent = true;
                        break;
                    }
                }

                if (!alreadyPresent)
                {
                    result.Add(new DbCraftOrderBid
                    {
                        OrderId = order.ObjectId,
                        CrafterId = order.PendingPriceCrafterId,
                        CrafterName = order.PendingPriceCrafterName,
                        PriceCopper = order.PendingPrice,
                        CreatedAt = order.UpdatedAt,
                    });
                }
            }

            return result;
        }

        /// <summary>
        /// Converts a pre-multi-bid order's PendingPrice columns into its first bid row, so quotes
        /// placed before multi-bid shipped survive as ordinary bids. No-op once converted.
        ///
        /// Call under the order lock, before reading bids, in any path that mutates them.
        /// </summary>
        public static void MigrateLegacyBid(DbCraftOrder order)
        {
            if (order.PendingPrice <= 0)
                return;

            long price = order.PendingPrice;
            string crafterId = order.PendingPriceCrafterId;
            string crafterName = order.PendingPriceCrafterName;

            order.PendingPrice = 0;
            order.PendingPriceCrafterId = null;
            order.PendingPriceCrafterName = null;
            GameServer.Database.SaveObject(order);

            if (string.IsNullOrWhiteSpace(crafterId))
                return;

            foreach (DbCraftOrderBid existing in LoadBids(order.ObjectId))
            {
                if (string.Equals(existing.CrafterId, crafterId, StringComparison.OrdinalIgnoreCase))
                    return;
            }

            string accountName = null;

            if (!string.IsNullOrWhiteSpace(crafterName))
            {
                accountName = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(crafterName))?.AccountName;
            }

            GameServer.Database.AddObject(new DbCraftOrderBid
            {
                OrderId = order.ObjectId,
                CrafterId = crafterId,
                CrafterName = crafterName,
                CrafterAccountName = accountName,
                PriceCopper = price,
                CreatedAt = order.UpdatedAt,
            });
        }

        /// <summary>
        /// Keeps Status in step with the bid count: an order locks at <see cref="MaxBidsPerOrder"/>
        /// bids and reopens as soon as a slot frees. Leaves non-bidding states alone.
        /// </summary>
        public static void SyncBiddingStatus(DbCraftOrder order, int bidCount)
        {
            if (!IsBidding(order))
                return;

            order.Status = bidCount >= MaxBidsPerOrder ? StatusBidsFull : StatusOpen;
        }

        public static void DeleteBids(IEnumerable<DbCraftOrderBid> bids)
        {
            foreach (DbCraftOrderBid bid in bids)
            {
                if (bid.IsPersisted)
                    GameServer.Database.DeleteObject(bid);
            }
        }

        /// <summary>Clears every bid on an order, including an unmigrated legacy quote.</summary>
        public static void ClearAllBids(DbCraftOrder order)
        {
            DeleteBids(LoadBids(order.ObjectId));

            order.PendingPrice = 0;
            order.PendingPriceCrafterId = null;
            order.PendingPriceCrafterName = null;
        }

        /// <summary>
        /// Time left before this order may be cancelled, or <see cref="TimeSpan.Zero"/> once it may.
        ///
        /// A bidding order counts from CreatedAt; an assigned one counts from AssignedAt rather
        /// than UpdatedAt, so later writes to the row never reset the clock.
        /// </summary>
        public static TimeSpan GetCancelLockoutRemaining(DbCraftOrder order, DateTime utcNow)
        {
            DateTime cancellableAt;

            if (IsBidding(order))
                cancellableAt = order.CreatedAt.AddHours(BiddingCancelLockoutHours);
            else if (order.Status == StatusAssigned && order.AssignedAt != DateTime.MinValue)
                cancellableAt = order.AssignedAt.AddHours(AssignedCancelLockoutHours);
            else
                return TimeSpan.Zero;

            TimeSpan remaining = cancellableAt - utcNow;
            return remaining <= TimeSpan.Zero ? TimeSpan.Zero : remaining;
        }

        /// <summary>
        /// Whole minutes remaining before the order may be cancelled, rounded up, so any non-zero
        /// result means "still locked". Minutes is the only unit stored or sent: hours are a
        /// display concern and are derived by <see cref="FormatCancelLockout"/>.
        /// </summary>
        public static int GetCancelLockoutMinutesRemaining(DbCraftOrder order, DateTime utcNow)
        {
            return (int) Math.Ceiling(GetCancelLockoutRemaining(order, utcNow).TotalMinutes);
        }

        /// <summary>
        /// Human-readable lockout for player-facing errors: whole hours plus the leftover minutes,
        /// so 88 minutes reads as "1 hour 28 minutes" and 28 minutes never rounds up to an hour.
        /// </summary>
        public static string FormatCancelLockout(int totalMinutes)
        {
            if (totalMinutes <= 0)
                return "0 minutes";

            int hours = totalMinutes / 60;
            int minutes = totalMinutes % 60;

            if (hours == 0)
                return $"{minutes} minute{(minutes == 1 ? "" : "s")}";

            string hoursText = $"{hours} hour{(hours == 1 ? "" : "s")}";

            if (minutes == 0)
                return hoursText;

            return $"{hoursText} {minutes} minute{(minutes == 1 ? "" : "s")}";
        }

        /// <summary>
        /// Credits copper to the character named <paramref name="characterName"/>.
        ///
        /// Money is pooled per account+realm in AccountXMoney, and an online character holds the
        /// live copy of that pool — its next save overwrites the row. So the credit goes to any
        /// online character on the same account and realm when one exists, and only falls back to
        /// a direct row write when the whole account+realm is offline.
        ///
        /// Must be called from the game loop: login, save, and this credit then all run on the
        /// same thread, so an offline write cannot race a login.
        /// </summary>
        /// <param name="creditedPlayer">
        /// The online character that received the money — the named character, or an alt sharing
        /// its account and realm. Null when the credit was written directly to the database.
        /// </param>
        /// <param name="characterObjectId">The named character's ObjectId, for queuing offline notifications.</param>
        /// <returns>False only when the named character does not exist.</returns>
        public static bool TryCreditPlayerMoney(string characterName, long amountCopper,
            out GamePlayer creditedPlayer, out string characterObjectId)
        {
            creditedPlayer = ClientService.Instance.GetPlayerByExactName(characterName);
            characterObjectId = null;

            if (creditedPlayer != null)
            {
                characterObjectId = creditedPlayer.InternalID;
                CreditOnlinePlayer(creditedPlayer, amountCopper);
                return true;
            }

            DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                DB.Column("Name").IsEqualTo(characterName));

            if (character == null)
                return false;

            characterObjectId = character.ObjectId;

            if (amountCopper <= 0)
                return true;

            // Race to 50 characters are walled off from the shared pool and keep money on the
            // character row (see GamePlayer.HandleMoney), so they skip the AccountXMoney path.
            bool isRaceTo50 = ((CharacterMode) character.CharacterModes & CharacterMode.RaceTo50) == CharacterMode.RaceTo50;

            if (!isRaceTo50)
            {
                DbAccount account = GameServer.Database.SelectObject<DbAccount>(
                    DB.Column("Name").IsEqualTo(character.AccountName));

                if (account != null)
                {
                    creditedPlayer = ClientService.Instance.GetPlayer(static (player, arg) =>
                        (int) player.Realm == arg.realm
                        && string.Equals(player.Client?.Account?.ObjectId, arg.accountId, StringComparison.OrdinalIgnoreCase),
                        (accountId: account.ObjectId, realm: character.Realm));

                    if (creditedPlayer != null)
                    {
                        CreditOnlinePlayer(creditedPlayer, amountCopper);
                        return true;
                    }

                    DbAccountXMoney realmMoney = GameServer.Database.SelectObject<DbAccountXMoney>(
                        DB.Column("AccountId").IsEqualTo(account.ObjectId)
                        .And(DB.Column("Realm").IsEqualTo(character.Realm)));

                    if (realmMoney != null)
                    {
                        long newRealmMoney = Money.GetMoney(
                            mithril: realmMoney.Mithril,
                            platinum: realmMoney.Platinum,
                            gold: realmMoney.Gold,
                            silver: realmMoney.Silver,
                            copper: realmMoney.Copper) + amountCopper;

                        realmMoney.Copper = Money.GetCopper(newRealmMoney);
                        realmMoney.Silver = Money.GetSilver(newRealmMoney);
                        realmMoney.Gold = Money.GetGold(newRealmMoney);
                        realmMoney.Platinum = Money.GetPlatinum(newRealmMoney);
                        realmMoney.Mithril = Money.GetMithril(newRealmMoney);
                        GameServer.Database.SaveObject(realmMoney);
                        MoneyAuditService.RecordOffline(character, "in", "CraftOrderSharedBalance", amountCopper,
                            newRealmMoney - amountCopper, newRealmMoney, new MoneyContext("SharedBalance", account.ObjectId, account.Name));

                        InventoryLogging.LogInventoryAction(characterName, characterName, eInventoryActionType.Other, amountCopper);
                        return true;
                    }
                }
            }

            // No pool row yet: the account has not logged into this realm since shared money went
            // in. Credit the character row instead — login seeds the pool by summing those rows.
            long newCharacterMoney = Money.GetMoney(
                mithril: character.Mithril,
                platinum: character.Platinum,
                gold: character.Gold,
                silver: character.Silver,
                copper: character.Copper) + amountCopper;

            character.Copper = Money.GetCopper(newCharacterMoney);
            character.Silver = Money.GetSilver(newCharacterMoney);
            character.Gold = Money.GetGold(newCharacterMoney);
            character.Platinum = Money.GetPlatinum(newCharacterMoney);
            character.Mithril = Money.GetMithril(newCharacterMoney);
            GameServer.Database.SaveObject(character);
            MoneyAuditService.RecordOffline(character, "in", "CraftOrder", amountCopper, newCharacterMoney - amountCopper, newCharacterMoney);

            InventoryLogging.LogInventoryAction(characterName, characterName, eInventoryActionType.Other, amountCopper);
            return true;
        }

        private static void CreditOnlinePlayer(GamePlayer player, long amountCopper)
        {
            if (amountCopper <= 0)
                return;

            player.AddMoney(EMoneySource.CraftOrder, amountCopper);
            InventoryLogging.LogInventoryAction(player, player, eInventoryActionType.Other, amountCopper);
        }

        /// <summary>
        /// Sends a message to a character, queuing it for login delivery when they are offline.
        /// </summary>
        public static void NotifyPlayer(GamePlayer onlinePlayer, string characterObjectId, string message)
        {
            if (onlinePlayer != null)
                onlinePlayer.Out.SendMessage(message, eChatType.CT_Send, eChatLoc.CL_ChatWindow);
            else if (!string.IsNullOrEmpty(characterObjectId))
            {
                PendingIngameMessageService.QueueSystemMessage(characterObjectId, CraftOrderMessageCategory, message);

                _ = TrySendDiscordNotificationAsync(characterObjectId, message);
            }
        }

        public const string CraftOrderMessageCategory = "craft_order";

        private static async Task TrySendDiscordNotificationAsync(string characterObjectId, string message)
        {
            if (!DiscordRuntimeSettings.NotificationsEnabled ||
                !DiscordNotificationBotService.IsInitialized ||
                string.IsNullOrWhiteSpace(characterObjectId) ||
                string.IsNullOrWhiteSpace(message))
                return;

            try
            {
                DbCoreCharacter character = await DOLDB<DbCoreCharacter>.SelectObjectAsync(
                    DB.Column("ObjectId").IsEqualTo(characterObjectId)).ConfigureAwait(false);
                if (character == null || string.IsNullOrWhiteSpace(character.AccountName))
                    return;

                DBAccountSettings accountSettings = await DOLDB<DBAccountSettings>.FindObjectByKeyAsync(
                    character.AccountName).ConfigureAwait(false);
                if (accountSettings == null || string.IsNullOrWhiteSpace(accountSettings.DiscordID))
                    return;

                DiscordNotificationBotService.TrySendCraftOrderNotification(
                    accountSettings.DiscordID,
                    (eRealm)character.Realm,
                    message);
            }
            catch (Exception ex)
            {
                log.Error("Craft order Discord notification lookup failed", ex);
            }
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

            // An order's stats never change, and the open-order list asks this of every order on every
            // rebuild: parsing the whole stats object each time was a top API allocation in a production
            // trace. Remember the answer per stats text.
            if (!RequiredCraftSkills.TryGetValue(orderStatsJson, out eCraftingSkill parsed))
            {
                parsed = ParseRequiredCraftSkill(orderStatsJson);
                if (RequiredCraftSkills.Count >= MaxRequiredCraftSkills)
                    RequiredCraftSkills.Clear();
                RequiredCraftSkills[orderStatsJson] = parsed;
            }

            skill = parsed;
            return parsed != eCraftingSkill.NoCrafting;
        }

        private const int MaxRequiredCraftSkills = 20_000;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, eCraftingSkill> RequiredCraftSkills = new(StringComparer.Ordinal);

        private static eCraftingSkill ParseRequiredCraftSkill(string orderStatsJson)
        {
            try
            {
                JToken token = JObject.Parse(orderStatsJson)["requiredCraftSkill"];
                if (token == null || !int.TryParse(token.ToString(), out int value) ||
                    value <= (int)eCraftingSkill.NoCrafting || value > (int)eCraftingSkill._Last)
                    return eCraftingSkill.NoCrafting;

                return (eCraftingSkill)value;
            }
            catch
            {
                return eCraftingSkill.NoCrafting;
            }
        }

        public static bool IsVisibleForCraftSkill(string orderStatsJson, eCraftingSkill requestedSkill)
        {
            return !TryGetRequiredCraftSkill(orderStatsJson, out eCraftingSkill required) || required == requestedSkill;
        }
    }
}
