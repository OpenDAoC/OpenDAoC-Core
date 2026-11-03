using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class MagicalBagVaultItem : GameInventoryItem
    {
        public MagicalBagVaultItem() : base() { }

        public MagicalBagVaultItem(DbItemTemplate template) : base(template) { }

        public MagicalBagVaultItem(DbItemUnique template) : base(template) { }

        public MagicalBagVaultItem(DbInventoryItem item) : base(item) { }

        public override bool Use(GamePlayer player)
        {
            if (player == null)
                return true;

            if (!HasBagInInventory(player))
            {
                player.Out.SendMessage("You must carry this bag in your inventory to open it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            MagicalBagVault vault = new(this);
            vault.Interact(player);
            return true;
        }

        public override void Delve(List<string> delve, GamePlayer player)
        {
            base.Delve(delve, player);
            List<string> bagDelve = ["Bag contents:"];

            if (player == null)
            {
                bagDelve.Add("- Unable to inspect contents.");
                bagDelve.Add(" ");
                delve.InsertRange(0, bagDelve);
                return;
            }

            MagicalBagVault vault = new(this);
            IEnumerable<DbInventoryItem> items = vault.GetDbItems(player);

            if (items == null)
            {
                bagDelve.Add("- Empty");
                bagDelve.Add(" ");
                delve.InsertRange(0, bagDelve);
                return;
            }

            List<DbInventoryItem> itemList = items
                .Where(x => x != null)
                .ToList();

            if (itemList.Count == 0)
            {
                bagDelve.Add("- Empty");
                bagDelve.Add(" ");
                delve.InsertRange(0, bagDelve);
                return;
            }

            foreach (IGrouping<string, DbInventoryItem> itemGroup in itemList
                         .GroupBy(x => x.Name)
                         .OrderBy(x => x.Key))
            {
                int totalCount = itemGroup.Sum(x => Math.Max(1, x.Count));
                bagDelve.Add($"- {itemGroup.Key}: {totalCount}");
            }

            bagDelve.Add(" ");
            delve.InsertRange(0, bagDelve);
        }

        private bool HasBagInInventory(GamePlayer player)
        {
            if (player == null)
                return false;

            if (ReferenceEquals(player.UseItem, this))
                return true;

            ICollection<DbInventoryItem> allItems = player.Inventory.GetItemRange(eInventorySlot.Min_Inv, eInventorySlot.Max_Inv);
            if (allItems == null)
                return false;

            return allItems.Any(x =>
                x != null &&
                (ReferenceEquals(x, this) ||
                 (!string.IsNullOrEmpty(ObjectId) && x.ObjectId == ObjectId) ||
                 (x.SlotPosition == SlotPosition && x.Id_nb == Id_nb && x.OwnerID == player.InternalID) ||
                 (x.Id_nb == Id_nb && x.OwnerID == player.InternalID)));
        }
    }

    public class MagicalBagVault : GameVault
    {
        private const int BAG_VAULT_SIZE = 40;
        private const int BAG_FIRST_DB_SLOT = 3000;
        private const string OWNER_PREFIX = "magical_bag_vault";
        private const eInventorySlot VISIBLE_FIRST_SLOT = eInventorySlot.FirstVault;

        private readonly string _bagObjectId;
        private readonly string _bagTemplateId;
        private readonly string _bagOwnerId;
        private readonly string _ownerId;

        public MagicalBagVault(GameInventoryItem bagItem)
        {
            ArgumentNullException.ThrowIfNull(bagItem);

            _bagObjectId = bagItem.ObjectId;
            _bagTemplateId = bagItem.Id_nb;
            _bagOwnerId = bagItem.OwnerID;
            _ownerId = BuildOwnerId(_bagObjectId);
            Name = bagItem.Name;
        }

        public override int VaultSize => BAG_VAULT_SIZE;

        public override eInventorySlot FirstClientSlot => VISIBLE_FIRST_SLOT;

        public override eInventorySlot LastClientSlot => VISIBLE_FIRST_SLOT + (BAG_VAULT_SIZE - 1);

        public override int FirstDbSlot => BAG_FIRST_DB_SLOT;

        public override int LastDbSlot => FirstDbSlot + (VaultSize - 1);

        public override bool Interact(GamePlayer player)
        {
            if (!CanView(player))
            {
                player.Out.SendMessage("You must carry this bag in your inventory to open it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            player.ActiveInventoryObject?.RemoveObserver(player);
            AddObserver(player);
            player.ActiveInventoryObject = this;
            player.Out.SendInventoryItemsUpdate(GetVisibleClientInventory(player), eInventoryWindowType.PlayerVault);
            return true;
        }

        public override bool CanHandleMove(GamePlayer player, eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            if (player == null || player.ActiveInventoryObject != this)
                return false;

            return IsVisibleBagSlot(fromSlot) || IsVisibleBagSlot(toSlot);
        }

        public override bool MoveItem(GamePlayer player, eInventorySlot fromSlot, eInventorySlot toSlot, ushort count)
        {
            if (GameInventoryObjectExtensions.IsCharacterInventorySlot(fromSlot) && IsVisibleBagSlot(toSlot))
            {
                DbInventoryItem item = player.Inventory.GetItem(fromSlot);
                if (item?.ObjectId == _bagObjectId)
                {
                    player.Out.SendMessage("You cannot store this magical bag inside itself.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
            }

            eInventorySlot mappedFromSlot = MapVisibleToInternal(fromSlot);
            eInventorySlot mappedToSlot = MapVisibleToInternal(toSlot);
            return base.MoveItem(player, mappedFromSlot, mappedToSlot, count);
        }

        public override Dictionary<int, DbInventoryItem> GetClientInventory(GamePlayer player)
        {
            return GetVisibleClientInventory(player);
        }

        public override bool TryGetItem(GamePlayer player, int slot, out DbInventoryItem item)
        {
            eInventorySlot mappedSlot = MapVisibleToInternal((eInventorySlot) slot);
            return base.TryGetItem(player, (int) mappedSlot, out item);
        }

        public override string GetOwner(GamePlayer player)
        {
            return _ownerId;
        }

        public override bool CanView(GamePlayer player)
        {
            return PlayerHasBag(player);
        }

        public override bool CanAddItems(GamePlayer player)
        {
            return PlayerHasBag(player);
        }

        public override bool CanRemoveItems(GamePlayer player)
        {
            return PlayerHasBag(player);
        }

        private static string BuildOwnerId(string bagObjectId)
        {
            return $"{OWNER_PREFIX}_{bagObjectId}";
        }

        private Dictionary<int, DbInventoryItem> GetVisibleClientInventory(GamePlayer player)
        {
            Dictionary<int, DbInventoryItem> internalSlots = base.GetClientInventory(player);
            Dictionary<int, DbInventoryItem> visibleSlots = new(internalSlots.Count);

            foreach (var pair in internalSlots)
            {
                eInventorySlot internalSlot = (eInventorySlot) pair.Key;
                if (!GameInventoryObjectExtensions.IsHousingInventorySlot(internalSlot))
                    continue;

                eInventorySlot visibleSlot = MapInternalToVisible(internalSlot);
                if (IsVisibleBagSlot(visibleSlot))
                    visibleSlots[(int) visibleSlot] = pair.Value;
            }

            return visibleSlots;
        }

        private static bool IsVisibleBagSlot(eInventorySlot slot)
        {
            return slot >= VISIBLE_FIRST_SLOT && slot < VISIBLE_FIRST_SLOT + BAG_VAULT_SIZE;
        }

        private static eInventorySlot MapVisibleToInternal(eInventorySlot slot)
        {
            if (slot == eInventorySlot.GeneralVault)
                return eInventorySlot.GeneralHousing;

            if (!IsVisibleBagSlot(slot))
                return slot;

            int offset = slot - VISIBLE_FIRST_SLOT;
            return eInventorySlot.HousingInventory_First + offset;
        }

        private static eInventorySlot MapInternalToVisible(eInventorySlot slot)
        {
            int offset = slot - eInventorySlot.HousingInventory_First;
            return VISIBLE_FIRST_SLOT + offset;
        }

        private bool PlayerHasBag(GamePlayer player)
        {
            if (player?.Inventory == null)
                return false;

            if (player.UseItem != null &&
                ((!string.IsNullOrEmpty(_bagObjectId) && player.UseItem.ObjectId == _bagObjectId) ||
                 (player.UseItem.Id_nb == _bagTemplateId && player.UseItem.OwnerID == player.InternalID)))
            {
                return true;
            }

            ICollection<DbInventoryItem> allItems = player.Inventory.GetItemRange(eInventorySlot.Min_Inv, eInventorySlot.Max_Inv);
            return allItems != null && allItems.Any(x =>
                x != null &&
                ((!string.IsNullOrEmpty(_bagObjectId) && x.ObjectId == _bagObjectId) ||
                 (x.Id_nb == _bagTemplateId && x.OwnerID == player.InternalID) ||
                 (x.Id_nb == _bagTemplateId && x.OwnerID == _bagOwnerId)));
        }
    }
}
