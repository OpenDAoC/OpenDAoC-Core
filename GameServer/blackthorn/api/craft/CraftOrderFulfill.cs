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

                            var deliveredGems = new List<DbInventoryItem>(matchedGems.Count);
                            for (int i = 0; i < matchedGems.Count; i++)
                                deliveredGems.Add(CreateDeliveredGem(matchedGems[i]));

                            if (!TryRemoveMatchedGems(crafter, matchedGems))
                            {
                                responseCompletionSource.SetResult(new { success = false, error = "Could not remove spellcraft gems from inventory" });
                                return;
                            }

                            GamePlayer gemOrderer = ClientService.Instance.GetPlayerByExactName(order.OrdererName);
                            bool gemsDelivered = TryDeliverItems(deliveredGems, order, gemOrderer, out string gemOfflineOrdererObjectId, out string gemDeliveryLocation);
                            if (!gemsDelivered)
                            {
                                RestoreRemovedGems(crafter, matchedGems);

                                const string fullError = "Cannot deliver gems: orderer's vault and inventory are full.";
                                crafter.Out.SendMessage(fullError, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                                gemOrderer?.Out.SendMessage(
                                    $"A crafter tried to fulfill your order for '{order.ItemName}' but your vault and backpack are full. Please make room and ask them to try again.",
                                    eChatType.CT_Send, eChatLoc.CL_ChatWindow);
                                responseCompletionSource.SetResult(new { success = false, error = fullError });
                                return;
                            }

                            long gemPayout = order.TotalEscrowed;
                            if (gemPayout > 0)
                            {
                                crafter.AddMoney(EMoneySource.Trade, gemPayout);
                                InventoryLogging.LogInventoryAction(crafter, crafter, eInventoryActionType.Other, gemPayout);
                            }

                            order.Status = "fulfilled";
                            order.UpdatedAt = DateTime.UtcNow;
                            GameServer.Database.SaveObject(order);

                            string gemItemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                                ? order.ItemName
                                : $"{order.ItemName} ({order.TemplateName})";

                            crafter.Out.SendMessage(
                                $"[Craft Orders] '{gemItemLabel}' delivered to {order.OrdererName}'s {gemDeliveryLocation}." +
                                (gemPayout > 0 ? $" You received {Money.GetString(gemPayout)}." : ""),
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);

                            string gemOrdererMsg = $"[Craft Orders] Your order for '{gemItemLabel}' from {crafter.Name} has been fulfilled! The items are in your {gemDeliveryLocation}.";
                            if (gemOrderer != null)
                                gemOrderer.Out.SendMessage(gemOrdererMsg, eChatType.CT_Send, eChatLoc.CL_ChatWindow);
                            else if (!string.IsNullOrEmpty(gemOfflineOrdererObjectId))
                                PendingIngameMessageService.QueueSystemMessage(gemOfflineOrdererObjectId, "craft_order", gemOrdererMsg);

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

                        // ── Step 2: Remove item from crafter (keep DB row alive) ──────────
                        if (!crafter.Inventory.RemoveItemWithoutDbDeletion(matchedItem))
                        {
                            responseCompletionSource.SetResult(new { success = false, error = "Could not remove item from inventory" });
                            return;
                        }

                        // ── Step 3: Deliver item to orderer ───────────────────────────────
                        GamePlayer onlineOrderer = ClientService.Instance.GetPlayerByExactName(order.OrdererName);
                        bool delivered = TryDeliverItem(matchedItem, order, onlineOrderer, out string offlineOrdererObjectId, out string deliveryLocation);

                        if (!delivered)
                        {
                            // Restore item to crafter. We just freed a slot so this must succeed.
                            eInventorySlot restoreSlot = crafter.Inventory.FindFirstEmptySlot(
                                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                            if (restoreSlot != eInventorySlot.Invalid)
                            {
                                crafter.Inventory.AddItem(restoreSlot, matchedItem);
                            }
                            else
                            {
                                // Should be unreachable: we just freed a slot by removing the item.
                                log.ErrorFormat("CraftOrderFulfill: cannot restore '{0}' to '{1}' — backpack full after removal.", matchedItem.Id_nb, crafter.Name);
                                matchedItem.OwnerID = crafter.InternalID;
                                matchedItem.Dirty = true;
                                if (matchedItem.IsPersisted)
                                    GameServer.Database.SaveObject(matchedItem);
                                else
                                    GameServer.Database.AddObject(matchedItem);
                            }

                            const string fullError = "Cannot deliver item: orderer's vault and inventory are full.";
                            crafter.Out.SendMessage(fullError, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            onlineOrderer?.Out.SendMessage(
                                $"A crafter tried to fulfill your order for '{order.ItemIdNb}' but your vault and backpack are full. Please make room and ask them to try again.",
                                eChatType.CT_Send, eChatLoc.CL_ChatWindow);
                            responseCompletionSource.SetResult(new { success = false, error = fullError });
                            return;
                        }

                        // ── Step 4: Transfer escrowed money to crafter (if any) ──────────
                        long payout = order.TotalEscrowed;
                        if (payout > 0)
                        {
                            crafter.AddMoney(EMoneySource.Trade, payout);
                            InventoryLogging.LogInventoryAction(crafter, crafter, eInventoryActionType.Other, payout);
                        }

                        // ── Step 5: Mark order fulfilled ──────────────────────────────────
                        order.Status = "fulfilled";
                        order.UpdatedAt = DateTime.UtcNow;
                        GameServer.Database.SaveObject(order);

                        // ── Step 6: Notify crafter and orderer ───────────────────────────
                        string itemLabel = string.IsNullOrWhiteSpace(order.TemplateName)
                            ? order.ItemName
                            : $"{order.ItemName} ({order.TemplateName})";

                        crafter.Out.SendMessage(
                            $"[Craft Orders] '{itemLabel}' delivered to {order.OrdererName}'s {deliveryLocation}." +
                            (payout > 0 ? $" You received {Money.GetString(payout)}." : ""),
                            eChatType.CT_System, eChatLoc.CL_SystemWindow);

                        string ordererMsg = $"[Craft Orders] Your order for '{itemLabel}' from {crafter.Name} has been fulfilled! The item is in your {deliveryLocation}.";
                        if (onlineOrderer != null)
                            onlineOrderer.Out.SendMessage(ordererMsg, eChatType.CT_Send, eChatLoc.CL_ChatWindow);
                        else if (!string.IsNullOrEmpty(offlineOrdererObjectId))
                            PendingIngameMessageService.QueueSystemMessage(offlineOrdererObjectId, "craft_order", ordererMsg);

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
        private static bool TryDeliverItem(DbInventoryItem item, DbCraftOrder order, GamePlayer onlineOrderer,
            out string offlineOrdererObjectId, out string deliveryLocation)
        {
            offlineOrdererObjectId = null;
            deliveryLocation = null;
            string vaultOwnerId;
            int vaultLastSlot;
            string offlineBackpackOwnerId = null; // Only populated for offline orderers.

            if (onlineOrderer != null)
            {
                // Use live player data — no DB call needed.
                vaultOwnerId = onlineOrderer.AccountVault.GetOwner(null);
                vaultLastSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(onlineOrderer.Client.Account.Name, onlineOrderer.Realm);
            }
            else
            {
                DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(order.OrdererName));

                if (character == null)
                {
                    log.WarnFormat("CraftOrderFulfill: cannot find character '{0}' to deliver item.", order.OrdererName);
                    return false;
                }

                vaultOwnerId = $"{character.AccountName}_{(eRealm)character.Realm}";
                vaultLastSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(character.AccountName, (eRealm)character.Realm);
                offlineBackpackOwnerId = character.ObjectId;
                offlineOrdererObjectId = character.ObjectId;
            }

            // ── Try account vault (slots 2500–2699) ──────────────────────────
            int? freeVaultSlot = FindFreeSlot(vaultOwnerId, AccountVaultFirstSlot, vaultLastSlot);
            if (freeVaultSlot.HasValue)
            {
                if (!PlaceItemInSlot(item, vaultOwnerId, freeVaultSlot.Value))
                    return false;

                if (onlineOrderer != null)
                    RefreshOnlineVaultDelivery(onlineOrderer, item);

                deliveryLocation = "account vault";
                return true;
            }

            // ── Try backpack (slots 40–79) ────────────────────────────────────
            if (onlineOrderer != null)
            {
                // Use live inventory: no DB round-trip and keeps server-side m_items consistent.
                eInventorySlot freeSlot = onlineOrderer.Inventory.FindFirstEmptySlot(
                    eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                if (freeSlot != eInventorySlot.Invalid && onlineOrderer.Inventory.AddItem(freeSlot, item))
                {
                    deliveryLocation = "backpack";
                    return true;
                }
            }
            else
            {
                int? freeBackpackSlot = FindFreeSlot(offlineBackpackOwnerId, BackpackFirstSlot, BackpackLastSlot);

                if (freeBackpackSlot.HasValue && PlaceItemInSlot(item, offlineBackpackOwnerId, freeBackpackSlot.Value))
                {
                    deliveryLocation = "backpack";
                    return true;
                }
            }

            return false;
        }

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

        private static bool TryRemoveMatchedGems(GamePlayer crafter, List<DbInventoryItem> matchedGems)
        {
            var removedGems = new List<DbInventoryItem>(matchedGems.Count);
            crafter.Inventory.BeginChanges();
            try
            {
                for (int i = 0; i < matchedGems.Count; i++)
                {
                    if (!crafter.Inventory.RemoveCountFromStack(matchedGems[i], 1))
                    {
                        RestoreRemovedGems(crafter, removedGems);
                        return false;
                    }

                    removedGems.Add(matchedGems[i]);
                }

                return true;
            }
            finally
            {
                crafter.Inventory.CommitChanges();
            }
        }

        private static void RestoreRemovedGems(GamePlayer crafter, List<DbInventoryItem> matchedGems)
        {
            crafter.Inventory.BeginChanges();
            try
            {
                for (int i = 0; i < matchedGems.Count; i++)
                {
                    DbInventoryItem sourceGem = matchedGems[i];
                    if (sourceGem.OwnerID == crafter.InternalID && sourceGem.Count > 0)
                    {
                        crafter.Inventory.AddCountToStack(sourceGem, 1);
                        continue;
                    }

                    eInventorySlot restoreSlot = crafter.Inventory.FindFirstEmptySlot(
                        eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (restoreSlot == eInventorySlot.Invalid)
                        continue;

                    DbInventoryItem restoredGem = CreateDeliveredGem(sourceGem);
                    crafter.Inventory.AddItem(restoreSlot, restoredGem);
                }
            }
            finally
            {
                crafter.Inventory.CommitChanges();
            }
        }

        private static DbInventoryItem CreateDeliveredGem(DbInventoryItem sourceGem)
        {
            DbInventoryItem deliveredGem = GameInventoryItem.Create(sourceGem.Template);
            deliveredGem.Count = 1;
            deliveredGem.IsCrafted = sourceGem.IsCrafted;
            deliveredGem.Creator = sourceGem.Creator;
            return deliveredGem;
        }

        private static bool TryDeliverItems(List<DbInventoryItem> items, DbCraftOrder order, GamePlayer onlineOrderer,
            out string offlineOrdererObjectId, out string deliveryLocation)
        {
            offlineOrdererObjectId = null;
            deliveryLocation = null;
            string vaultOwnerId;
            int vaultLastSlot;
            string offlineBackpackOwnerId = null;

            if (onlineOrderer != null)
            {
                vaultOwnerId = onlineOrderer.AccountVault.GetOwner(null);
                vaultLastSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(onlineOrderer.Client.Account.Name, onlineOrderer.Realm);
            }
            else
            {
                DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                    DB.Column("Name").IsEqualTo(order.OrdererName));

                if (character == null)
                {
                    log.WarnFormat("CraftOrderFulfill: cannot find character '{0}' to deliver items.", order.OrdererName);
                    return false;
                }

                vaultOwnerId = $"{character.AccountName}_{(eRealm)character.Realm}";
                vaultLastSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(character.AccountName, (eRealm)character.Realm);
                offlineBackpackOwnerId = character.ObjectId;
                offlineOrdererObjectId = character.ObjectId;
            }

            List<int> freeVaultSlots = FindFreeSlots(vaultOwnerId, AccountVaultFirstSlot, vaultLastSlot, items.Count);
            int requiredBackpackSlots = items.Count - freeVaultSlots.Count;
            if (requiredBackpackSlots < 0)
                requiredBackpackSlots = 0;

            List<int> freeBackpackSlots = null;
            int freeBackpackSlotCount;
            if (onlineOrderer != null)
            {
                freeBackpackSlotCount = onlineOrderer.Inventory.CountSlots(false, eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            }
            else
            {
                freeBackpackSlots = FindFreeSlots(offlineBackpackOwnerId, BackpackFirstSlot, BackpackLastSlot, requiredBackpackSlots);
                freeBackpackSlotCount = freeBackpackSlots.Count;
            }

            if (freeVaultSlots.Count + freeBackpackSlotCount < items.Count)
                return false;

            int deliveredCount = 0;
            bool usedVault = false;
            bool usedBackpack = false;

            for (int i = 0; i < freeVaultSlots.Count && deliveredCount < items.Count; i++)
            {
                if (!PlaceItemInSlot(items[deliveredCount], vaultOwnerId, freeVaultSlots[i]))
                    return false;

                if (onlineOrderer != null)
                    RefreshOnlineVaultDelivery(onlineOrderer, items[deliveredCount]);

                deliveredCount++;
                usedVault = true;
            }

            if (deliveredCount == items.Count)
            {
                deliveryLocation = "account vault";
                return true;
            }

            if (onlineOrderer != null)
            {
                while (deliveredCount < items.Count)
                {
                    eInventorySlot freeSlot = onlineOrderer.Inventory.FindFirstEmptySlot(
                        eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    if (freeSlot == eInventorySlot.Invalid || !onlineOrderer.Inventory.AddItem(freeSlot, items[deliveredCount]))
                        return false;

                    deliveredCount++;
                    usedBackpack = true;
                }
            }
            else
            {
                for (int i = 0; deliveredCount < items.Count; i++, deliveredCount++)
                {
                    if (!PlaceItemInSlot(items[deliveredCount], offlineBackpackOwnerId, freeBackpackSlots[i]))
                        return false;

                    usedBackpack = true;
                }
            }

            deliveryLocation = usedVault && usedBackpack
                ? "account vault and backpack"
                : usedVault ? "account vault" : "backpack";
            return true;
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

        private static int? FindFreeSlot(string ownerId, int firstSlot, int lastSlot)
        {
            var occupied = GameServer.Database.SelectObjects<DbInventoryItem>(
                DB.Column("OwnerID").IsEqualTo(ownerId)
                .And(DB.Column("SlotPosition").IsGreaterOrEqualTo(firstSlot))
                .And(DB.Column("SlotPosition").IsLessOrEqualTo(lastSlot))
            );

            var occupiedSet = new HashSet<int>(occupied.Select(i => i.SlotPosition));

            for (int slot = firstSlot; slot <= lastSlot; slot++)
            {
                if (!occupiedSet.Contains(slot))
                    return slot;
            }

            return null;
        }

        /// <summary>
        /// Updates the item's owner and slot, then persists it to the database.
        /// Uses AddObject (INSERT) when the item has not yet been written (IsPersisted == false),
        /// otherwise SaveObject (UPDATE). Returns false if the database operation fails.
        /// </summary>
        private static bool PlaceItemInSlot(DbInventoryItem item, string ownerId, int slot)
        {
            item.OwnerID      = ownerId;
            item.SlotPosition = slot;
            item.OwnerLot     = 0;
            item.Dirty        = true;

            return item.IsPersisted
                ? GameServer.Database.SaveObject(item)
                : GameServer.Database.AddObject(item);
        }

        /// <summary>
        /// Invalidates the vault cache for the delivered slot so it reloads from DB on next access,
        /// then sends a live packet if the orderer is currently viewing that vault page.
        /// </summary>
        private static void RefreshOnlineVaultDelivery(GamePlayer ordererPlayer, DbInventoryItem item)
        {
            int pageIndex = (item.SlotPosition - AccountVaultFirstSlot) / 100;
            if (pageIndex is < 0 or > 1)
                return;

            // Invalidate the cache so it reloads from DB on next access.
            // OnAddItem cannot be used here because PlaceItemInSlot already persisted the item —
            // ValidateCacheInternal would load it during cache rebuild, then TryAdd would fail
            // on the duplicate slot.
            int pageFirstDbSlot = AccountVaultFirstSlot + pageIndex * 100;
            string cacheOwnerId = ordererPlayer.AccountVault.GetOwner(null);
            VaultItemCacheManager.GetCache(new VaultItemCacheManager.VaultItemCacheKey(cacheOwnerId, pageFirstDbSlot))?.TryInjectItem(item);

            // Push a live refresh if the player is currently viewing this vault page.
            if (ordererPlayer.ActiveInventoryObject is GameVault activeVault
                && item.SlotPosition >= activeVault.FirstDbSlot
                && item.SlotPosition <= activeVault.LastDbSlot)
            {
                ordererPlayer.Out.SendInventoryItemsUpdate(activeVault.GetClientInventory(ordererPlayer), eInventoryWindowType.HouseVault);
            }

            // Push a BTUI account vault update. This path bypasses the vault's OnAddItem hook (see above),
            // so notify the web client here instead so the vault panel stays in sync.
            if (ordererPlayer is BTPlayer btp)
                btp.WebSocket.SendAccountVaultUpdate(AccountVault.ForPage(ordererPlayer, pageIndex), new[] { item.SlotPosition });
        }

        public sealed class CraftOrderFulfillDto
        {
            public string orderId { get; set; }
        }
    }
}
