using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Services;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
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
        private const int AccountVaultLastSlot  = 2699;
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
                                eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
                            onlineOrderer.Out.SendMessage(ordererMsg, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        else if (!string.IsNullOrEmpty(offlineOrdererObjectId))
                            PendingIngameMessageService.QueueSystemMessage(offlineOrdererObjectId, "craft_order", ordererMsg);

                        responseCompletionSource.SetResult(new { success = true, copperEarned = payout });
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderFulfill game-loop error", ex);
                        responseCompletionSource.SetResult(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        orderLock2.Release();
                    }
                }, (player, responseCompletionSource, orderId, crafterName, orderLock));

                await c.Response.WriteAsJsonAsync(await responseCompletionSource.Task);
                taskCompletionSource.SetResult();
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderFulfill outer error", ex);
                orderLock.Release();
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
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
            string offlineBackpackOwnerId = null; // Only populated for offline orderers.

            if (onlineOrderer != null)
            {
                // Use live player data — no DB call needed.
                vaultOwnerId = onlineOrderer.AccountVault.GetOwner(null);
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
                offlineBackpackOwnerId = character.ObjectId;
                offlineOrdererObjectId = character.ObjectId;
            }

            // ── Try account vault (slots 2500–2699) ──────────────────────────
            int? freeVaultSlot = FindFreeSlot(vaultOwnerId, AccountVaultFirstSlot, AccountVaultLastSlot);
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
        }

        public sealed class CraftOrderFulfillDto
        {
            public string orderId { get; set; }
        }
    }
}
