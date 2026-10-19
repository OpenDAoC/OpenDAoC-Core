using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/move-item-from-inventory", "Move one or more inventory items to another slot")]
    public class MoveItemFromInventory : InGameRouteHandler
    {
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            await base.HandleRequest(c, taskCompletionSource);
            if (Player == null)
                return;

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            List<MoveItemFromInventoryDto> moves = JsonConvert.DeserializeObject<List<MoveItemFromInventoryDto>>(body);

            if (moves == null || moves.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "missing data"
                });
                return;
            }

            foreach (MoveItemFromInventoryDto move in moves)
            {
                if (move == null || string.IsNullOrEmpty(move.objectId))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "missing data"
                    });
                    return;
                }

                // A zero or negative count would split a negative stack off the source and inflate it.
                if (move.count is <= 0)
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "invalid count"
                    });
                    return;
                }
            }

            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, moves, completionSource) = state;

                try
                {
                    var results = new List<object>(moves.Count);

                    // Resolve each keeper at most once for the whole batch. All moves come from the same
                    // player standing in one spot, so the proximity result can't change between items.
                    GameVaultKeeper personalVaultKeeper = null;
                    bool personalVaultKeeperResolved = false;
                    AccountVaultKeeper accountVaultKeeper = null;
                    bool accountVaultKeeperResolved = false;

                    string CheckVaultProximity(bool needPersonalVault, bool needAccountVault)
                    {
                        if (needPersonalVault)
                        {
                            if (!personalVaultKeeperResolved)
                            {
                                personalVaultKeeper = GetNearbyNpc<GameVaultKeeper>(player);
                                personalVaultKeeperResolved = true;
                            }

                            if (personalVaultKeeper == null)
                                return "You must be near a vault keeper to move personal vault items.";
                        }

                        if (needAccountVault)
                        {
                            if (!accountVaultKeeperResolved)
                            {
                                accountVaultKeeper = GetNearbyNpc<AccountVaultKeeper>(player);
                                accountVaultKeeperResolved = true;
                            }

                            if (accountVaultKeeper == null)
                                return "You must be near an account vault keeper to move account vault items.";
                        }

                        return null;
                    }

                    foreach (MoveItemFromInventoryDto move in moves)
                    {
                        DbInventoryItem item = null;

                        lock (player.Inventory.Lock)
                        {
                            foreach (DbInventoryItem inventoryItem in player.Inventory.AllItems)
                            {
                                if (inventoryItem.ObjectId == move.objectId)
                                {
                                    item = inventoryItem;
                                    break;
                                }
                            }
                        }

                        bool moved = false;

                        if (item != null)
                        {
                            // Source is the player's own inventory (backpack, equipment, personal vault).
                            bool needPersonalVault = IsPersonalVaultSlot(item.SlotPosition) || IsPersonalVaultSlot(move.slot);
                            bool needAccountVault = IsAccountVaultSlot(item.SlotPosition) || IsAccountVaultSlot(move.slot);

                            string proximityError = CheckVaultProximity(needPersonalVault, needAccountVault);
                            if (proximityError != null)
                            {
                                results.Add(new
                                {
                                    objectId = move.objectId,
                                    success = false,
                                    error = proximityError
                                });
                                player.Out.SendMessage(proximityError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                break;
                            }

                            int sourceSlot = item.SlotPosition;

                            // A move that names how many items to take is a deposit rather than a drag onto one
                            // specific slot, so it should top up the matching stacks already in the vault instead
                            // of always creating a separate stack next to them.
                            bool isDeposit = move.count is > 0 && item.IsStackable && GameInventoryObjectExtensions.IsBackpackSlot((eInventorySlot)sourceSlot);

                            if (IsAccountVaultSlot(move.slot))
                            {
                                // Account vaults are owned by "{account}_{realm}" and aren't part of the player's
                                // inventory, so they can't be moved with player.Inventory.MoveItem. Route the move
                                // through the vault's own machinery (cache + DB) instead.
                                AccountVault accountVault = GetAccountVaultForSlot(player, move.slot);

                                // A page the player no longer has the standing for still gives its
                                // items back, but takes nothing new. Say so here rather than letting
                                // the vault reject the move without a reason.
                                string lockedError = AccountVaultPolicy.GetDepositDenial(player, accountVault.Index);

                                if (lockedError != null)
                                {
                                    results.Add(new
                                    {
                                        objectId = move.objectId,
                                        success = false,
                                        error = lockedError
                                    });
                                    player.Out.SendMessage(lockedError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    continue;
                                }

                                List<int> changedDbSlots = new(2);

                                if (!isDeposit || !TryDepositIntoVault(player, accountVault, item, move.slot, move.count.Value, changedDbSlots, out moved))
                                    moved = MoveThroughVault(player, accountVault, (eInventorySlot)sourceSlot, (eInventorySlot)ToVaultClientSlot(accountVault, move.slot), (ushort)(move.count ?? 0));

                                // The vault slot is refreshed via AccountVault.OnAddItem, which stack merges don't
                                // go through, hence the explicit slot list. The vault-mediated move also bypasses
                                // the normal changed-slot flush, so refresh the emptied player slot too.
                                if (moved)
                                {
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)sourceSlot });
                                    player.WebSocket.SendAccountVaultUpdate(accountVault, changedDbSlots);
                                }
                            }
                            else if (IsHouseVaultSlot(move.slot))
                            {
                                // House vaults are identified by the player's target (their DB slots repeat across
                                // houses), so validate the target vault and that the slot belongs to it.
                                GameHouseVault houseVault = player.TargetObject as GameHouseVault;
                                if (houseVault == null || !IsSlotInVault(houseVault, move.slot) || !houseVault.CanView(player))
                                {
                                    string error = "You must target the house vault to move items into it.";
                                    results.Add(new
                                    {
                                        objectId = move.objectId,
                                        success = false,
                                        error
                                    });
                                    player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                    continue;
                                }

                                // Every vault slot touched here is pushed to all viewers by VaultItemCache.MoveItem,
                                // so no slot list is collected.
                                if (!isDeposit || !TryDepositIntoVault(player, houseVault, item, move.slot, move.count.Value, changedDbSlots: null, out moved))
                                    moved = MoveThroughVault(player, houseVault, (eInventorySlot)sourceSlot, (eInventorySlot)ToVaultClientSlot(houseVault, move.slot), (ushort)(move.count ?? 0));

                                // The vault-mediated move bypasses the normal changed-slot flush, so refresh the
                                // acting player's emptied inventory slot here.
                                if (moved)
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)sourceSlot });
                            }
                            else
                            {
                                if (!isDeposit || !IsPersonalVaultSlot(move.slot) || !TryDepositIntoPersonalVault(player, item, move.slot, move.count.Value, out moved))
                                    moved = player.Inventory.MoveItem((eInventorySlot)sourceSlot, (eInventorySlot)move.slot, move.count ?? item.Count);
                            }
                        }
                        else if (TryFindAccountVaultItem(player, move.objectId, out AccountVault vault, out DbInventoryItem vaultItem))
                        {
                            // Source is an account vault. We support moving into the player's inventory, or
                            // rearranging within the same vault page. Cross-vault moves fall through to the vault
                            // machinery, which safely rejects them.
                            string proximityError = CheckVaultProximity(IsPersonalVaultSlot(move.slot), needAccountVault: true);
                            if (proximityError != null)
                            {
                                results.Add(new
                                {
                                    objectId = move.objectId,
                                    success = false,
                                    error = proximityError
                                });
                                player.Out.SendMessage(proximityError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                break;
                            }

                            int vaultSourceSlot = vaultItem.SlotPosition;
                            bool withinSameVault = IsSlotInVault(vault, move.slot);

                            // Taking items out of a locked page is the whole point of leaving it
                            // open, but shuffling them around inside it is still a deposit.
                            if (withinSameVault && AccountVaultPolicy.GetDepositDenial(player, vault.Index) is string rearrangeError)
                            {
                                results.Add(new
                                {
                                    objectId = move.objectId,
                                    success = false,
                                    error = rearrangeError
                                });
                                player.Out.SendMessage(rearrangeError, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                continue;
                            }

                            moved = MoveVaultItem(player, vault, vaultItem, move.slot, (ushort)(move.count ?? 0));

                            if (moved)
                            {
                                if (withinSameVault)
                                {
                                    // Refresh both vault slots (covers moves, swaps, splits, and stacks).
                                    player.WebSocket.SendAccountVaultUpdate(vault, new[] { vaultSourceSlot, move.slot });
                                }
                                else
                                {
                                    // Refresh the filled player slot, plus the vault source slot (covers partial
                                    // stack splits, which don't fire the vault's OnRemoveItem hook).
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)move.slot });
                                    player.WebSocket.SendAccountVaultUpdate(vault, new[] { vaultSourceSlot });
                                }
                            }
                        }
                        else if (TryFindTargetedHouseVaultItem(player, move.objectId, out GameHouseVault houseVault, out DbInventoryItem houseItem))
                        {
                            // Source is the targeted house vault. Support moving into the player's inventory, or
                            // rearranging within the same vault. Cross-vault moves fall through to the vault
                            // machinery, which safely rejects them.
                            bool withinSameVault = IsSlotInVault(houseVault, move.slot);
                            moved = MoveVaultItem(player, houseVault, houseItem, move.slot, (ushort)(move.count ?? 0));

                            // The vault side (both slots, all sub-cases) is pushed to every viewer by
                            // VaultItemCache.MoveItem. Only the move-out case also changes the acting
                            // player's own inventory, which the centralized vault push doesn't cover.
                            if (moved && !withinSameVault)
                                player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)move.slot });
                        }
                        else
                        {
                            results.Add(new
                            {
                                objectId = move.objectId,
                                success = false,
                                error = "item not found"
                            });
                            continue;
                        }

                        results.Add(new
                        {
                            objectId = move.objectId,
                            success = moved
                        });
                    }

                    completionSource.SetResult(new
                    {
                        success = true,
                        results
                    });
                }
                catch (Exception e)
                {
                    completionSource.SetException(e);
                }
            }, (Player, moves, completionSource));

            await c.Response.WriteAsJsonAsync(await completionSource.Task);
            taskCompletionSource.SetResult();
        }

        private static bool IsAccountVaultSlot(int slot)
        {
            return slot >= (int)eInventorySlot.AccountVault_First && slot <= (int)eInventorySlot.AccountVault_Last;
        }

        private static bool IsPersonalVaultSlot(int slot)
        {
            return slot >= (int)eInventorySlot.FirstVault && slot <= (int)eInventorySlot.LastVault;
        }

        private static bool IsHouseVaultSlot(int slot)
        {
            return slot >= (int)eInventorySlot.HouseVault_First && slot <= (int)eInventorySlot.HouseVault_Last;
        }

        // House vault access is gated by the player's target: they must be targeting the vault they're
        // moving items in/out of, and be able to view it.
        private static bool TryFindTargetedHouseVaultItem(GamePlayer player, string objectId, out GameHouseVault vault, out DbInventoryItem item)
        {
            vault = player.TargetObject as GameHouseVault;
            item = null;

            if (vault == null || !vault.CanView(player))
                return false;
            //TODO: May need to send player a message

            foreach (DbInventoryItem candidate in vault.GetClientInventory(player).Values)
            {
                if (candidate.ObjectId == objectId)
                {
                    item = candidate;
                    return true;
                }
            }

            return false;
        }

        // Personal vault moves require standing next to a GameVaultKeeper, and account vault moves
        // require an AccountVaultKeeper, mirroring the merchant proximity check used when selling items.
        private static T GetNearbyNpc<T>(GamePlayer player) where T : GameNPC
        {
            foreach (GameNPC npc in player.GetNPCsInRadius(ServerProperties.Properties.WORLD_PICKUP_DISTANCE))
            {
                if (npc is T match)
                    return match;
            }

            return null;
        }

        private static AccountVault GetAccountVault(GamePlayer player, int index)
        {
            return AccountVault.ForPage(player, index);
        }

        // Vault moves operate on client (housing) slots, not DB slots.
        private static int ToVaultClientSlot(GameVault vault, int dbSlot)
        {
            return dbSlot - vault.FirstDbSlot + (int)vault.FirstClientSlot;
        }

        private static int ToVaultDbSlot(GameVault vault, int clientSlot)
        {
            return clientSlot - (int)vault.FirstClientSlot + vault.FirstDbSlot;
        }

        private static AccountVault GetAccountVaultForSlot(GamePlayer player, int targetDbSlot)
        {
            int index = (targetDbSlot - (int)eInventorySlot.AccountVault_First) / HousingConstants.VaultSize;
            return GetAccountVault(player, index);
        }

        // Mirrors the condition the vault and the player inventory use to decide between stacking and
        // swapping: only a partially full stack of the same stackable item can absorb more of it.
        private static bool CanStackTogether(DbInventoryItem target, DbInventoryItem source)
        {
            return target != null && target.IsStackable && target.Count < target.MaxCount && target.Name.Equals(source.Name);
        }

        // Deposits `count` items into a vault, filling the matching stacks that are already there before
        // leaving the rest in a slot of its own. The items are landed in a free slot first and then merged
        // into the partially full stacks, which keeps the whole operation on the vault's own move machinery.
        // Returns false when this isn't a plain deposit, so the caller can fall back to the default move.
        private static bool TryDepositIntoVault(GamePlayer player, GameVault vault, DbInventoryItem item, int targetDbSlot, int count, ICollection<int> changedDbSlots, out bool moved)
        {
            moved = false;
            Dictionary<int, DbInventoryItem> contents = vault.GetClientInventory(player);

            if (contents == null)
                return false;

            int targetClientSlot = ToVaultClientSlot(vault, targetDbSlot);
            contents.TryGetValue(targetClientSlot, out DbInventoryItem targetItem);

            // Anything other than a deposit into a free slot or onto a matching stack (a swap, a split onto
            // an unrelated item, ...) keeps the vault's default handling.
            if (targetItem != null && !CanStackTogether(targetItem, item))
                return false;

            int landingClientSlot = targetItem == null ? targetClientSlot : (int)eInventorySlot.Invalid;
            bool hasStackToFill = false;

            for (int clientSlot = (int)vault.FirstClientSlot; clientSlot <= (int)vault.LastClientSlot; clientSlot++)
            {
                if (!contents.TryGetValue(clientSlot, out DbInventoryItem other))
                {
                    if (landingClientSlot == (int)eInventorySlot.Invalid)
                        landingClientSlot = clientSlot;

                    continue;
                }

                if (!hasStackToFill && CanStackTogether(other, item))
                {
                    hasStackToFill = true;

                    if (landingClientSlot != (int)eInventorySlot.Invalid)
                        break;
                }
            }

            // Nothing to merge with, so the plain move the caller would do is already the right one.
            if (!hasStackToFill)
                return false;

            int sourceSlot = item.SlotPosition;

            if (landingClientSlot == (int)eInventorySlot.Invalid)
            {
                // The vault is full, so the deposit can only top up the destination stack. Splitting the
                // source stack isn't possible without a free slot to hold the leftovers.
                if (targetItem == null || count < item.Count)
                    return false;

                moved = MoveThroughVault(player, vault, (eInventorySlot)sourceSlot, (eInventorySlot)targetClientSlot, 0);
                changedDbSlots?.Add(targetDbSlot);
                return true;
            }

            if (!MoveThroughVault(player, vault, (eInventorySlot)sourceSlot, (eInventorySlot)landingClientSlot, (ushort)Math.Min(count, item.Count)))
                return true;

            changedDbSlots?.Add(ToVaultDbSlot(vault, landingClientSlot));
            MergeIntoVaultStacks(player, vault, landingClientSlot, changedDbSlots);
            moved = true;
            return true;
        }

        private static void MergeIntoVaultStacks(GamePlayer player, GameVault vault, int landingClientSlot, ICollection<int> changedDbSlots)
        {
            if (!vault.TryGetItem(player, landingClientSlot, out DbInventoryItem landingItem) || !landingItem.IsStackable)
                return;

            // A full stack can't be packed any tighter, and the vault would swap the two slots instead of
            // merging them.
            if (landingItem.Count >= landingItem.MaxCount)
                return;

            for (int clientSlot = (int)vault.FirstClientSlot; clientSlot <= (int)vault.LastClientSlot; clientSlot++)
            {
                if (clientSlot == landingClientSlot ||
                    !vault.TryGetItem(player, clientSlot, out DbInventoryItem other) ||
                    !CanStackTogether(other, landingItem))
                {
                    continue;
                }

                if (!MoveThroughVault(player, vault, (eInventorySlot)landingClientSlot, (eInventorySlot)clientSlot, 0))
                    return;

                changedDbSlots?.Add(ToVaultDbSlot(vault, clientSlot));

                // The landing stack is gone from its slot once it has been fully absorbed.
                if (!vault.TryGetItem(player, landingClientSlot, out DbInventoryItem remaining) || remaining != landingItem)
                    return;
            }
        }

        // Same as `TryDepositIntoVault`, for the character's own vault, which is part of the player's
        // inventory rather than a `GameVault`.
        private static bool TryDepositIntoPersonalVault(GamePlayer player, DbInventoryItem item, int targetSlot, int count, out bool moved)
        {
            moved = false;
            int sourceSlot = item.SlotPosition;

            lock (player.Inventory.Lock)
            {
                DbInventoryItem targetItem = player.Inventory.GetItem((eInventorySlot)targetSlot);

                if (targetItem != null && !CanStackTogether(targetItem, item))
                    return false;

                if (!HasPersonalVaultStackToFill(player, item))
                    return false;

                int landingSlot = targetItem == null
                    ? targetSlot
                    : (int)player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstVault, eInventorySlot.LastVault);

                if (landingSlot == (int)eInventorySlot.Invalid)
                {
                    if (count < item.Count)
                        return false;

                    moved = player.Inventory.MoveItem((eInventorySlot)sourceSlot, (eInventorySlot)targetSlot, 0);
                    return true;
                }

                if (!player.Inventory.MoveItem((eInventorySlot)sourceSlot, (eInventorySlot)landingSlot, Math.Min(count, item.Count)))
                    return true;

                MergeIntoPersonalVaultStacks(player, landingSlot);
                moved = true;
                return true;
            }
        }

        private static bool HasPersonalVaultStackToFill(GamePlayer player, DbInventoryItem item)
        {
            for (eInventorySlot slot = eInventorySlot.FirstVault; slot <= eInventorySlot.LastVault; slot++)
            {
                if (CanStackTogether(player.Inventory.GetItem(slot), item))
                    return true;
            }

            return false;
        }

        private static void MergeIntoPersonalVaultStacks(GamePlayer player, int landingSlot)
        {
            DbInventoryItem landingItem = player.Inventory.GetItem((eInventorySlot)landingSlot);

            if (landingItem == null || !landingItem.IsStackable || landingItem.Count >= landingItem.MaxCount)
                return;

            for (eInventorySlot slot = eInventorySlot.FirstVault; slot <= eInventorySlot.LastVault; slot++)
            {
                if ((int)slot == landingSlot || !CanStackTogether(player.Inventory.GetItem(slot), landingItem))
                    continue;

                if (!player.Inventory.MoveItem((eInventorySlot)landingSlot, slot, 0))
                    return;

                // The landing stack is gone from its slot once it has been fully absorbed.
                if (player.Inventory.GetItem((eInventorySlot)landingSlot) != landingItem)
                    return;
            }
        }

        private static bool TryFindAccountVaultItem(GamePlayer player, string objectId, out AccountVault vault, out DbInventoryItem item)
        {
            for (int index = 0; index <= 1; index++)
            {
                AccountVault candidateVault = GetAccountVault(player, index);

                foreach (DbInventoryItem candidate in candidateVault.GetClientInventory(player).Values)
                {
                    if (candidate.ObjectId == objectId)
                    {
                        vault = candidateVault;
                        item = candidate;
                        return true;
                    }
                }
            }

            vault = null;
            item = null;
            return false;
        }

        private static bool IsSlotInVault(GameVault vault, int dbSlot)
        {
            return dbSlot >= vault.FirstDbSlot && dbSlot <= vault.LastDbSlot;
        }

        private static bool MoveVaultItem(GamePlayer player, GameVault vault, DbInventoryItem item, int targetSlot, ushort count)
        {
            eInventorySlot fromClientSlot = (eInventorySlot)ToVaultClientSlot(vault, item.SlotPosition);

            // A target within the same vault must also be a client slot so the vault handles it as a
            // housing-to-housing move; a backpack target is passed through unchanged. Cross-vault targets
            // pass through as-is and are safely rejected by the vault machinery.
            eInventorySlot toSlot = IsSlotInVault(vault, targetSlot)
                ? (eInventorySlot)ToVaultClientSlot(vault, targetSlot)
                : (eInventorySlot)targetSlot;

            return MoveThroughVault(player, vault, fromClientSlot, toSlot, count);
        }

        private static bool MoveThroughVault(GamePlayer player, GameVault vault, eInventorySlot fromSlot, eInventorySlot toSlot, ushort count)
        {
            // The vault's move path requires the vault to be the player's active inventory object.
            // Swap it in for the duration of the move and restore it afterward so we don't disturb
            // any vault the player may actually have open.
            IGameInventoryObject previousActive = player.ActiveInventoryObject;
            player.ActiveInventoryObject = vault;

            try
            {
                return vault.MoveItem(player, fromSlot, toSlot, count);
            }
            finally
            {
                player.ActiveInventoryObject = previousActive;
            }
        }
    }

    public class MoveItemFromInventoryDto
    {
        public string objectId
        {
            get;
            set;
        }

        public int slot
        {
            get;
            set;
        }

        public int? count
        {
            get;
            set;
        }
    }
}
