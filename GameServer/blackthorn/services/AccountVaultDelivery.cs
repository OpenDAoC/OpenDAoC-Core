using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Puts an item straight into an account vault by writing its row, for a delivery made without
    /// the player standing at a vault keeper: a fulfilled craft order, an objective reward.
    /// </summary>
    public static class AccountVaultDelivery
    {
        public const int FirstSlot = (int) eInventorySlot.AccountVault_First;

        /// <summary>
        /// Places the item in the first free slot of the online player's account vault, on the pages
        /// they may add to, and refreshes whatever they have open. False when every slot is taken
        /// or the write fails.
        /// </summary>
        public static bool TryDeliverOnline(GamePlayer player, DbInventoryItem item)
        {
            string ownerId = player.AccountVault.GetOwner(null);
            int lastSlot = AccountVaultPolicy.GetLastDeliverableDbSlot(player.Client.Account.Name, player.Realm);
            int? slot = FindFreeSlot(ownerId, FirstSlot, lastSlot);

            if (!slot.HasValue || !PlaceItemInSlot(item, ownerId, slot.Value))
                return false;

            RefreshOnlineVaultDelivery(player, item);
            return true;
        }

        public static int? FindFreeSlot(string ownerId, int firstSlot, int lastSlot)
        {
            List<DbInventoryItem> occupied = GameServer.Database.SelectObjects<DbInventoryItem>(
                DB.Column("OwnerID").IsEqualTo(ownerId)
                .And(DB.Column("SlotPosition").IsGreaterOrEqualTo(firstSlot))
                .And(DB.Column("SlotPosition").IsLessOrEqualTo(lastSlot)));

            HashSet<int> occupiedSlots = new(occupied.Count);

            for (int index = 0; index < occupied.Count; index++)
                occupiedSlots.Add(occupied[index].SlotPosition);

            for (int slot = firstSlot; slot <= lastSlot; slot++)
            {
                if (!occupiedSlots.Contains(slot))
                    return slot;
            }

            return null;
        }

        /// <summary>
        /// Updates the item's owner and slot, then persists it to the database.
        /// Uses AddObject (INSERT) when the item has not yet been written (IsPersisted == false),
        /// otherwise SaveObject (UPDATE). Returns false if the database operation fails.
        /// </summary>
        public static bool PlaceItemInSlot(DbInventoryItem item, string ownerId, int slot)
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
        /// then sends a live packet if the player is currently viewing that vault page.
        /// </summary>
        public static void RefreshOnlineVaultDelivery(GamePlayer player, DbInventoryItem item)
        {
            int pageIndex = (item.SlotPosition - FirstSlot) / 100;
            if (pageIndex is < 0 or > 1)
                return;

            // Invalidate the cache so it reloads from DB on next access.
            // OnAddItem cannot be used here because PlaceItemInSlot already persisted the item —
            // ValidateCacheInternal would load it during cache rebuild, then TryAdd would fail
            // on the duplicate slot.
            int pageFirstDbSlot = FirstSlot + pageIndex * 100;
            string cacheOwnerId = player.AccountVault.GetOwner(null);
            VaultItemCacheManager.GetCache(new VaultItemCacheManager.VaultItemCacheKey(cacheOwnerId, pageFirstDbSlot))?.TryInjectItem(item);

            // Push a live refresh if the player is currently viewing this vault page.
            if (player.ActiveInventoryObject is GameVault activeVault
                && item.SlotPosition >= activeVault.FirstDbSlot
                && item.SlotPosition <= activeVault.LastDbSlot)
            {
                player.Out.SendInventoryItemsUpdate(activeVault.GetClientInventory(player), eInventoryWindowType.HouseVault);
            }

            // Push a BTUI account vault update. This path bypasses the vault's OnAddItem hook (see above),
            // so notify the web client here instead so the vault panel stays in sync.
            if (player is BTPlayer btp)
                btp.WebSocket.SendAccountVaultUpdate(AccountVault.ForPage(player, pageIndex), new[] { item.SlotPosition });
        }
    }
}
