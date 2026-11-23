using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Services;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/craft/order/fulfill", "Fulfill an assigned craft order")]
    public class CraftOrderFulfill : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private const int AccountVaultFirstSlot = (int)eInventorySlot.AccountVault_First; // 2500
        private const int BackpackFirstSlot     = (int)eInventorySlot.FirstBackpack;      // 40
        private const int BackpackLastSlot      = (int)eInventorySlot.LastBackpack;       // 79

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

            CraftOrderFulfillDto dto;
            try { dto = JsonConvert.DeserializeObject<CraftOrderFulfillDto>(body); }
            catch { dto = null; }

            if (dto == null || string.IsNullOrWhiteSpace(dto.orderId))
            {
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Missing required fields" });
                return;
            }

            string orderId = dto.orderId;
            string crafterName = player.Name;

            var orderLock = CraftOrderHelper.GetOrderLock(orderId);
            await orderLock.WaitAsync();
            try
            {
                var responseCompletionSource = new TaskCompletionSource<object>();
                GameLoopService.Instance.Post(static state =>
                {
                    var (crafter, responseCompletionSource, orderId2, crafterName2, orderLock2) = state;
                    try
                    {
                        // Re-read and lock the order.
                        DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId2);

                        if (order == null
                            || order.Status != "assigned"
                            || !string.Equals(order.AssignedTo, crafterName2, StringComparison.OrdinalIgnoreCase))
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Order not found or not assigned to you" });
                            return;
                        }

                        if (TryGetRequiredGemKeys(order.ItemStats, out List<long> requiredGemKeys))
                        {
                            if (!TryCollectRequiredGems(crafter, requiredGemKeys, out List<DbInventoryItem> matchedGems))
                            {
                                responseCompletionSource.SetResult(new { success = false, error = "Required spellcraft gems not found in your backpack" });
                                return;
                            }

                            GamePlayer gemOrderer = ClientService.Instance.GetPlayerByExactName(order.OrdererName);
                            long gemPayout = order.TotalEscrowed;
                            if (!TrySettleDelivery(crafter, order, matchedGems, onePerEntry: true, gemOrderer,
                                out string gemOfflineOrdererObjectId, out string gemDeliveryLocation))
                            {
                                responseCompletionSource.SetResult(new { success = false, error = "Could not settle spellcraft delivery. Check vault and backpack space." });
                                return;
                            }

                            string gemItemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                                ? order.ItemName
                                : $"{order.ItemName} ({order.TemplateName})";

                            crafter.Out.SendMessage(
                                $"[Craft Orders] '{gemItemLabel}' delivered to {order.OrdererName}'s {gemDeliveryLocation}." +
                                (gemPayout > 0 ? $" You received {Money.GetString(gemPayout)}." : ""),
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);

                            string gemOrdererMsg = $"[Craft Orders] Your order for '{gemItemLabel}' from {crafter.Name} has been fulfilled! The items are in your {gemDeliveryLocation}.";
                            CraftOrderHelper.NotifyPlayer(gemOrderer, gemOfflineOrdererObjectId, gemOrdererMsg);

                            AwardCraftOrderStanding(crafter, order, gemOrderer);
                            responseCompletionSource.SetResult(new { success = true, copperEarned = gemPayout });
                            return;
                        }

                        // ── Step 1: Find matching item in crafter's backpack ──────────────
                        // Crafted unique items have id_nb = "{templateId}#{uniqueSuffix}".
                        // Match either exact equality or the prefix before '#'.
                        static bool IdNbMatches(string itemIdNb, string orderIdNb)
                        {
                            if (string.Equals(itemIdNb, orderIdNb, StringComparison.OrdinalIgnoreCase))
                                return true;
                            int h = itemIdNb.IndexOf('#');
                            return h > 0 && string.Equals(itemIdNb[..h], orderIdNb, StringComparison.OrdinalIgnoreCase);
                        }

                        // Single pass: find the first id_nb match and the first stats match.
                        DbInventoryItem byIdNb = null;
                        DbInventoryItem matchedItem = null;

                        foreach (DbInventoryItem candidate in crafter.Inventory
                            .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                        {
                            if (!IdNbMatches(candidate.Id_nb, order.ItemIdNb))
                                continue;

                            byIdNb ??= candidate;

                            if (CraftOrderHelper.ItemMatchesOrderStats(candidate, order.ItemStats))
                            {
                                matchedItem = candidate;
                                break;
                            }
                        }

                        if (byIdNb == null)
                        {
                            log.WarnFormat("CraftOrderFulfill: id_nb '{0}' not found in backpack of '{1}'. Backpack id_nbs: [{2}]",
                                order.ItemIdNb, crafterName2,
                                string.Join(", ", crafter.Inventory
                                    .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                                    .Select(i => i.Id_nb)));
                            responseCompletionSource.SetResult(new { success = false, error = $"Item '{order.ItemIdNb}' not found in your backpack" });
                            return;
                        }

                        if (matchedItem == null)
                        {
                            log.WarnFormat("CraftOrderFulfill: id_nb '{0}' found but stats do not match for crafter '{1}'. Item DPS_AF={2} Quality={3} Level={4} Bonuses=[{5}]",
                                order.ItemIdNb, crafterName2,
                                byIdNb.DPS_AF, byIdNb.Quality, byIdNb.Level,
                                string.Join(",", new[]
                                {
                                    $"({byIdNb.Bonus1Type},{byIdNb.Bonus1})",
                                    $"({byIdNb.Bonus2Type},{byIdNb.Bonus2})",
                                    $"({byIdNb.Bonus3Type},{byIdNb.Bonus3})",
                                    $"({byIdNb.Bonus4Type},{byIdNb.Bonus4})",
                                    $"({byIdNb.Bonus5Type},{byIdNb.Bonus5})",
                                    $"({byIdNb.Bonus6Type},{byIdNb.Bonus6})",
                                    $"({byIdNb.Bonus7Type},{byIdNb.Bonus7})",
                                    $"({byIdNb.Bonus8Type},{byIdNb.Bonus8})",
                                    $"({byIdNb.Bonus9Type},{byIdNb.Bonus9})",
                                    $"({byIdNb.Bonus10Type},{byIdNb.Bonus10})",
                                }));
                            responseCompletionSource.SetResult(new { success = false, error = "Item found but stats do not match the order requirements" });
                            return;
                        }

						if (ItemLock.IsBlocked(crafter, matchedItem, "delivered through a craft order"))
						{
							responseCompletionSource.SetResult(new { success = false, error = "Quest items cannot be delivered through craft orders" });
							return;
						}

                        GamePlayer onlineOrderer = ClientService.Instance.GetPlayerByExactName(order.OrdererName);
                        long payout = order.TotalEscrowed;
                        if (!TrySettleDelivery(crafter, order, [matchedItem], onePerEntry: false, onlineOrderer,
                            out string offlineOrdererObjectId, out string deliveryLocation))
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Could not settle delivery. Check vault and backpack space." });
                            return;
                        }

                        // ── Step 6: Notify crafter and orderer ───────────────────────────
                        string itemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                            ? order.ItemName
                            : $"{order.ItemName} ({order.TemplateName})";

                        crafter.Out.SendMessage(
                            $"[Craft Orders] '{itemLabel}' delivered to {order.OrdererName}'s {deliveryLocation}." +
                            (payout > 0 ? $" You received {Money.GetString(payout)}." : ""),
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        string ordererMsg = $"[Craft Orders] Your order for '{itemLabel}' from {crafter.Name} has been fulfilled! The item is in your {deliveryLocation}.";
                        CraftOrderHelper.NotifyPlayer(onlineOrderer, offlineOrdererObjectId, ordererMsg);

                        AwardCraftOrderStanding(crafter, order, onlineOrderer);
                        responseCompletionSource.SetResult(new { success = true, copperEarned = payout });
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderFulfill game-loop error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        CraftOrderHelper.ReleaseOrderLock(orderId2, orderLock2);
                    }
                }, (player, responseCompletionSource, orderId, crafterName, orderLock));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderFulfill outer error", ex);
                CraftOrderHelper.ReleaseOrderLock(orderId, orderLock);
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        /// <summary>
        /// Pays the crafter realm standing for an order that belongs to another account. An offline
        /// orderer is resolved the same way delivery resolves them, by character name.
        /// </summary>
        private static void AwardCraftOrderStanding(BTPlayer crafter, DbCraftOrder order, GamePlayer onlineOrderer)
        {
            if (crafter == null || order == null)
                return;

            string ordererAccount = onlineOrderer?.Client?.Account?.Name;

            if (string.IsNullOrEmpty(ordererAccount))
            {
                DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(order.OrdererName));
                ordererAccount = character?.AccountName;
            }

            if (string.IsNullOrEmpty(ordererAccount)
                || string.Equals(ordererAccount, crafter.AccountName, StringComparison.OrdinalIgnoreCase))
                return;

            RealmStandingService.AwardSource(crafter, EStandingSource.CraftOrderForOther);
        }

        /// <summary>
        /// Attempts to place the item into the orderer's account vault (pages 0–1) then backpack.
        /// Online orderers use live inventory data to avoid DB calls and keep server state consistent.
        /// Offline orderers are served via direct DB writes.
        /// Returns true on success.
        /// </summary>
        private static bool TryGetRequiredGemKeys(string orderStatsJson, out List<long> requiredGemKeys)
        {
            requiredGemKeys = null;

            if (string.IsNullOrWhiteSpace(orderStatsJson))
                return false;

            JObject spec;
            try { spec = JObject.Parse(orderStatsJson); }
            catch { return false; }

            JArray gems = spec["gems"] as JArray;
            if (gems == null || gems.Count == 0)
                return false;

            JObject armor = spec["armor"] as JObject;
            string armorItemIdNb = armor?["itemIdNb"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(armorItemIdNb))
                return false;

            requiredGemKeys = new List<long>(gems.Count);
            for (int i = 0; i < gems.Count; i++)
            {
                JObject gem = gems[i] as JObject;
                if (gem == null)
                    continue;

                JToken bonusTypeToken = gem["bonusType"];
                JToken bonusValueToken = gem["bonusValue"];
                if (bonusTypeToken == null || bonusValueToken == null)
                    continue;

                requiredGemKeys.Add(PackGemKey(bonusTypeToken.Value<int>(), bonusValueToken.Value<int>()));
            }

            return requiredGemKeys.Count > 0;
        }

        private static bool TryCollectRequiredGems(GamePlayer crafter, List<long> requiredGemKeys, out List<DbInventoryItem> matchedGems)
        {
            matchedGems = new List<DbInventoryItem>(requiredGemKeys.Count);
            var remaining = new Dictionary<long, int>(requiredGemKeys.Count);

            for (int i = 0; i < requiredGemKeys.Count; i++)
            {
                long key = requiredGemKeys[i];
                if (remaining.TryGetValue(key, out int count))
                    remaining[key] = count + 1;
                else
                    remaining[key] = 1;
            }

            foreach (DbInventoryItem candidate in crafter.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (QuestItemProtection.IsProtected(candidate))
                    continue;

                if (candidate.Object_Type != (int)eObjectType.SpellcraftGem)
                    continue;

                long key = PackGemKey(candidate.Bonus1Type, candidate.Bonus1);
                if (!remaining.TryGetValue(key, out int needed) || needed <= 0)
                    continue;

                int take = candidate.Count < needed ? candidate.Count : needed;
                for (int i = 0; i < take; i++)
                    matchedGems.Add(candidate);

                remaining[key] = needed - take;
            }

            foreach (KeyValuePair<long, int> entry in remaining)
            {
                if (entry.Value > 0)
                    return false;
            }

            return true;
        }

        private sealed record DeliveryItem(DbInventoryItem Source, DbInventoryItem Destination,
            eInventorySlot SourceSlot, int OriginalCount);

        private static bool TrySettleDelivery(GamePlayer crafter, DbCraftOrder order, List<DbInventoryItem> matched,
            bool onePerEntry, GamePlayer onlineOrderer, out string offlineOrdererObjectId, out string deliveryLocation)
        {
            offlineOrdererObjectId = null;
            deliveryLocation = null;
            if (order.TotalEscrowed < 0 || ReferenceEquals(crafter, onlineOrderer))
                return false;

            string recipientId;
            string accountName;
            eRealm realm;
            if (onlineOrderer != null)
            {
                recipientId = onlineOrderer.InternalID;
                accountName = onlineOrderer.Client.Account.Name;
                realm = onlineOrderer.Realm;
            }
            else
            {
                DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(order.OrdererName));
                if (character == null)
                    return false;
                recipientId = offlineOrdererObjectId = character.ObjectId;
                accountName = character.AccountName;
                realm = (eRealm)character.Realm;
            }

            lock (crafter.Inventory.Lock)
            lock (onlineOrderer?.Inventory.Lock ?? crafter.Inventory.Lock)
            {
                Dictionary<DbInventoryItem, int> quantities = new();
                foreach (DbInventoryItem item in matched)
                    quantities[item] = onePerEntry ? quantities.GetValueOrDefault(item) + 1 : item.Count;

                string vaultOwner = onlineOrderer?.AccountVault.GetOwner(null) ?? $"{accountName}_{realm}";
                int lastVaultSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(accountName, realm);
                List<int> vaultSlots = FindFreeSlots(vaultOwner, AccountVaultFirstSlot, lastVaultSlot, quantities.Count);
                int backpackCount = quantities.Count - vaultSlots.Count;
                List<int> backpackSlots = new(backpackCount);
                if (onlineOrderer == null)
                    backpackSlots = FindFreeSlots(recipientId, BackpackFirstSlot, BackpackLastSlot, backpackCount);
                else
                {
                    for (int slot = BackpackFirstSlot; slot <= BackpackLastSlot && backpackSlots.Count < backpackCount; slot++)
                    {
                        if (onlineOrderer.Inventory.GetItem((eInventorySlot)slot) == null)
                            backpackSlots.Add(slot);
                    }
                }
                if (backpackSlots.Count != backpackCount)
                    return false;

                crafter.Inventory.SaveIntoDatabase(crafter.InternalID);
                List<DeliveryItem> staged = new(quantities.Count);
                List<DataObject> updates = [order];
                List<DataObject> inserts = [];
                List<DbInventoryItem> inRecipientBackpack = [];
                long payout = order.TotalEscrowed;
                bool settled = false;
                try
                {
                    foreach ((DbInventoryItem item, int count) in quantities)
                    {
                        eInventorySlot originalSlot = (eInventorySlot)item.SlotPosition;
                        if (!item.IsPersisted || count <= 0 || count > item.Count
                            || !ReferenceEquals(crafter.Inventory.GetItem(originalSlot), item))
                            return false;

                        DbInventoryItem destination = item;
                        int originalCount = item.Count;
                        if (count == originalCount)
                        {
                            if (!crafter.Inventory.RemoveItemWithoutDbDeletion(item))
                                return false;
                        }
                        else
                        {
                            destination = (DbInventoryItem)item.Clone();
                            destination.Count = count;
                            item.Count -= count;
                            inserts.Add(destination);
                        }
                        updates.Add(item);
                        int index = staged.Count;
                        staged.Add(new(item, destination, originalSlot, originalCount));
                        if (index < vaultSlots.Count)
                        {
                            destination.OwnerID = vaultOwner;
                            destination.SlotPosition = vaultSlots[index];
                        }
                        else if (onlineOrderer == null)
                        {
                            destination.OwnerID = recipientId;
                            destination.SlotPosition = backpackSlots[index - vaultSlots.Count];
                        }
                        else
                        {
                            if (!onlineOrderer.Inventory.AddItemWithoutDbAddition((eInventorySlot)backpackSlots[index - vaultSlots.Count], destination))
                                return false;
                            inRecipientBackpack.Add(destination);
                        }
                    }

                    order.Status = "fulfilled";
                    order.TotalEscrowed = 0;
                    order.UpdatedAt = DateTime.UtcNow;
                    settled = crafter.TrySettleMoney(payout, EMoneySource.CraftOrder, default, null, updates, inserts);
                    if (!settled)
                        return false;
                }
                finally
                {
                    if (!settled)
                    {
                        foreach (DbInventoryItem item in inRecipientBackpack)
                            onlineOrderer.Inventory.RemoveItemWithoutDbDeletion(item);
                        foreach (DeliveryItem item in staged)
                        {
                            item.Source.Count = item.OriginalCount;
                            if (ReferenceEquals(item.Source, item.Destination))
                                crafter.Inventory.AddItemWithoutDbAddition(item.SourceSlot, item.Source);
                        }
                    }
                }

                if (onlineOrderer != null)
                {
                    for (int i = 0; i < vaultSlots.Count; i++)
                        AccountVaultDelivery.RefreshOnlineVaultDelivery(onlineOrderer, staged[i].Destination);
                }
                foreach (DeliveryItem item in staged)
                {
                    if (!ReferenceEquals(item.Source, item.Destination))
                        crafter.Out.SendInventorySlotsUpdate([item.SourceSlot]);
                }
                if (payout > 0)
                    InventoryLogging.LogInventoryAction(crafter, crafter, eInventoryActionType.Other, payout);

                deliveryLocation = vaultSlots.Count == 0 ? "backpack"
                    : backpackSlots.Count == 0 ? "account vault" : "account vault and backpack";
                return true;
            }
        }

        private static List<int> FindFreeSlots(string ownerId, int firstSlot, int lastSlot, int maxCount)
        {
            var occupied = GameServer.Database.SelectObjects<DbInventoryItem>(
                DB.Column("OwnerID").IsEqualTo(ownerId)
                .And(DB.Column("SlotPosition").IsGreaterOrEqualTo(firstSlot))
                .And(DB.Column("SlotPosition").IsLessOrEqualTo(lastSlot))
            );

            var occupiedSet = new HashSet<int>();
            for (int i = 0; i < occupied.Count; i++)
                occupiedSet.Add(occupied[i].SlotPosition);

            var freeSlots = new List<int>(maxCount);
            for (int slot = firstSlot; slot <= lastSlot && freeSlots.Count < maxCount; slot++)
            {
                if (!occupiedSet.Contains(slot))
                    freeSlots.Add(slot);
            }

            return freeSlots;
        }

        private static long PackGemKey(int bonusType, int bonusValue)
        {
            return ((long)bonusType << 32) | (uint)bonusValue;
        }

        public sealed class CraftOrderFulfillDto
        {
            public string orderId { get; set; }
        }
    }
}
