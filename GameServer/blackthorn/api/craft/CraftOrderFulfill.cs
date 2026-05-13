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
                GameLoopService.Instance.Post(static async state =>
                {
                    var (context, crafter, tcs, orderId2, crafterName2, orderLock2) = state;
                    try
                    {
                        // Re-read and lock the order.
                        DbCraftOrder order = GameServer.Database.FindObjectByKey<DbCraftOrder>(orderId2);

                        if (order == null
                            || order.Status != "assigned"
                            || !string.Equals(order.AssignedTo, crafterName2, StringComparison.OrdinalIgnoreCase))
                        {
                            await context.Response.WriteAsJsonAsync(new { success = false, error = "Order not found or not assigned to you" });
                            tcs.SetResult();
                            orderLock2.Release();
                            return;
                        }

                        // ── Step 1: Find matching item in crafter's backpack ──────────────
                        // Match by id_nb first, then verify armor/gem stats (order-independent).
                        var backpackItems = crafter.Inventory
                            .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
                            .OrderBy(i => i.SlotPosition)
                            .Where(i => i != null)
                            .ToList();

                        // Crafted unique items have id_nb = "{templateId}#{uniqueSuffix}".
                        // Match either exact equality OR the prefix before '#'.
                        static bool IdNbMatches(string itemIdNb, string orderIdNb)
                        {
                            if (string.Equals(itemIdNb, orderIdNb, StringComparison.OrdinalIgnoreCase))
                                return true;
                            int hash = itemIdNb.IndexOf('#');
                            if (hash < 0) return false;
                            return string.Equals(itemIdNb.Substring(0, hash), orderIdNb, StringComparison.OrdinalIgnoreCase);
                        }

                        DbInventoryItem byIdNb = backpackItems
                            .FirstOrDefault(i => IdNbMatches(i.Id_nb, order.ItemIdNb));

                        if (byIdNb == null)
                        {
                            log.WarnFormat("CraftOrderFulfill: id_nb '{0}' not found in backpack of '{1}'. Backpack id_nbs: [{2}]",
                                order.ItemIdNb, crafterName2,
                                string.Join(", ", backpackItems.Select(i => i.Id_nb)));
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = $"Item '{order.ItemIdNb}' not found in your backpack"
                            });
                            tcs.SetResult();
                            orderLock2.Release();
                            return;
                        }

                        DbInventoryItem matchedItem = backpackItems
                            .Where(i => IdNbMatches(i.Id_nb, order.ItemIdNb))
                            .FirstOrDefault(i => CraftOrderHelper.ItemMatchesOrderStats(i, order.ItemStats));

                        if (matchedItem == null)
                        {
                            log.WarnFormat("CraftOrderFulfill: id_nb '{0}' found but stats do not match for crafter '{1}'. Item DPS_AF={2} Quality={3} Level={4} Bonuses=[{5}]",
                                order.ItemIdNb, crafterName2,
                                byIdNb.DPS_AF, byIdNb.Quality, byIdNb.Level,
                                string.Join(",", new[] {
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
                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = "Item found but stats do not match the order requirements"
                            });
                            tcs.SetResult();
                            orderLock2.Release();
                            return;
                        }

                        // ── Step 2: Remove item from crafter (keep DB row alive) ──────────
                        if (!crafter.Inventory.RemoveItemWithoutDbDeletion(matchedItem))
                        {
                            await context.Response.WriteAsJsonAsync(new { success = false, error = "Could not remove item from inventory" });
                            tcs.SetResult();
                            orderLock2.Release();
                            return;
                        }

                        // ── Step 3: Deliver item to orderer ───────────────────────────────
                        bool delivered = TryDeliverItem(matchedItem, order);

                        if (!delivered)
                        {
                            // Compensate: give item back to crafter.
                            eInventorySlot restoreSlot = crafter.Inventory.FindFirstEmptySlot(
                                eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);

                            if (restoreSlot != eInventorySlot.Invalid)
                                crafter.Inventory.AddItem(restoreSlot, matchedItem);
                            else
                                GameServer.Database.SaveObject(matchedItem); // at least persist

                            await context.Response.WriteAsJsonAsync(new
                            {
                                success = false,
                                error = "Cannot deliver item: orderer's vault and inventory are full"
                            });
                            tcs.SetResult();
                            orderLock2.Release();
                            return;
                        }

                        // ── Step 4: Transfer escrowed money to crafter ────────────────────
                        crafter.AddMoney(EMoneySource.Trade, order.TotalEscrowed);
                        InventoryLogging.LogInventoryAction(crafter, crafter, eInventoryActionType.Other, order.TotalEscrowed);

                        // ── Step 5: Mark order fulfilled ──────────────────────────────────
                        order.Status = "fulfilled";
                        order.UpdatedAt = DateTime.UtcNow;
                        GameServer.Database.SaveObject(order);

                        await context.Response.WriteAsJsonAsync(new
                        {
                            success = true,
                            copperEarned = order.TotalEscrowed,
                        });
                    }
                    catch (Exception ex)
                    {
                        log.Error("CraftOrderFulfill game-loop error", ex);
                        await context.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
                    }
                    finally
                    {
                        tcs.SetResult();
                        orderLock2.Release();
                    }
                }, (context: c, player, taskCompletionSource, orderId, crafterName, orderLock));

                await taskCompletionSource.Task;
            }
            catch (Exception ex)
            {
                log.Error("CraftOrderFulfill outer error", ex);
                orderLock.Release();
                await c.Response.WriteAsJsonAsync(new { success = false, error = "Internal server error" });
            }
        }

        /// <summary>
        /// Attempts to place <paramref name="item"/> into the orderer's account vault
        /// (all pages) then backpack.  Writes the item directly to the database so
        /// delivery works even when the orderer is offline.
        /// Returns <c>true</c> on success.
        /// </summary>
        private static bool TryDeliverItem(DbInventoryItem item, DbCraftOrder order)
        {
            // Look up orderer's character for accountName / internalId.
            DbCoreCharacter character = GameServer.Database.SelectObject<DbCoreCharacter>(
                DB.Column("Name").IsEqualTo(order.OrdererName));

            if (character == null)
            {
                log.WarnFormat("CraftOrderFulfill: cannot find character '{0}' to deliver item", order.OrdererName);
                return false;
            }
            // ── Try account vault (slots 2500–2699) ──────────────────────────
            string vaultOwnerId = $"{character.AccountName}_{(eRealm)character.Realm}";

            int? freeVaultSlot = FindFreeSlot(vaultOwnerId, AccountVaultFirstSlot, AccountVaultLastSlot);
            if (freeVaultSlot.HasValue)
            {
                PlaceItemInSlot(item, vaultOwnerId, freeVaultSlot.Value);
                return true;
            }

            // ── Try backpack (slots 40–79) ────────────────────────────────────
            int? freeBackpackSlot = FindFreeSlot(character.ObjectId, BackpackFirstSlot, BackpackLastSlot);
            if (freeBackpackSlot.HasValue)
            {
                PlaceItemInSlot(item, character.ObjectId, freeBackpackSlot.Value);

                // Notify online orderer of backpack delivery.
                GamePlayer ordererPlayer = ClientService.Instance.GetPlayerByExactName(order.OrdererName);
                ordererPlayer?.Out.SendInventoryItemsUpdate(new DbInventoryItem[] { item });
                return true;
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

        private static void PlaceItemInSlot(DbInventoryItem item, string ownerId, int slot)
        {
            item.OwnerID = ownerId;
            item.SlotPosition = slot;
            item.OwnerLot = 0;
            item.Dirty = true;
            GameServer.Database.SaveObject(item);
        }

        public sealed class CraftOrderFulfillDto
        {
            public string orderId { get; set; }
        }
    }
}
