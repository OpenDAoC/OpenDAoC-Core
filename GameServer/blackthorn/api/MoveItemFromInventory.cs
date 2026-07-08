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

                        bool moved;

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

                            if (IsAccountVaultSlot(move.slot))
                            {
                                // Account vaults are owned by "{account}_{realm}" and aren't part of the player's
                                // inventory, so they can't be moved with player.Inventory.MoveItem. Route the move
                                // through the vault's own machinery (cache + DB) instead.
                                int sourceSlot = item.SlotPosition;
                                moved = MoveIntoAccountVault(player, item, move.slot, (ushort)(move.count ?? 0));

                                // The vault slot is refreshed via AccountVault.OnAddItem; the vault-mediated move
                                // bypasses the normal changed-slot flush, so refresh the emptied player slot too.
                                if (moved)
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)sourceSlot });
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

                                int sourceSlot = item.SlotPosition;
                                moved = MoveThroughVault(player, houseVault, (eInventorySlot)item.SlotPosition, (eInventorySlot)ToVaultClientSlot(houseVault, move.slot), (ushort)(move.count ?? 0));

                                if (moved)
                                {
                                    // House vaults have no OnAddItem push hook, and the vault-mediated move bypasses
                                    // the normal changed-slot flush, so refresh both sides here.
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)sourceSlot });
                                    player.WebSocket.SendHouseVaultUpdate(houseVault, new[] { move.slot });
                                }
                            }
                            else
                            {
                                int moveCount = move.count ?? item.Count;
                                moved = player.Inventory.MoveItem((eInventorySlot)item.SlotPosition, (eInventorySlot)move.slot, moveCount);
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
                            int vaultSourceSlot = houseItem.SlotPosition;
                            bool withinSameVault = IsSlotInVault(houseVault, move.slot);
                            moved = MoveVaultItem(player, houseVault, houseItem, move.slot, (ushort)(move.count ?? 0));

                            if (moved)
                            {
                                if (withinSameVault)
                                {
                                    // Refresh both vault slots (covers moves, swaps, splits, and stacks).
                                    player.WebSocket.SendHouseVaultUpdate(houseVault, new[] { vaultSourceSlot, move.slot });
                                }
                                else
                                {
                                    // Refresh the filled player slot, plus the vault source slot.
                                    player.WebSocket.SendUpdateInventorySlots(new[] { (eInventorySlot)move.slot });
                                    player.WebSocket.SendHouseVaultUpdate(houseVault, new[] { vaultSourceSlot });
                                }
                            }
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

        private static bool MoveIntoAccountVault(GamePlayer player, DbInventoryItem item, int targetDbSlot, ushort count)
        {
            int index = (targetDbSlot - (int)eInventorySlot.AccountVault_First) / HousingConstants.VaultSize;
            AccountVault vault = GetAccountVault(player, index);
            return MoveThroughVault(player, vault, (eInventorySlot)item.SlotPosition, (eInventorySlot)ToVaultClientSlot(vault, targetDbSlot), count);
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
