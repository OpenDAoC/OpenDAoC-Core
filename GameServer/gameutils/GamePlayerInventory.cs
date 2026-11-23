using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public sealed class PatternVisualOverride
    {
        public int ModelId { get; set; }
        public int EffectId { get; set; }

        /// <summary>
        /// Armor renders as a model plus an extension. A catalog skin has no extension of its
        /// own and leaves the item's alone; an extracted skin carries the one it was cut with, and
        /// a preview without it shows the wrong variant of the right model.
        /// </summary>
        public byte? Extension { get; set; }
    }

    internal sealed class PatternVisualInventoryItem : DbInventoryItem
    {
        private readonly int _model;
        private readonly int _effect;
        private readonly byte _extension;

        public PatternVisualInventoryItem(DbInventoryItem sourceItem, PatternVisualOverride visualOverride)
            : base(sourceItem)
        {
            _model = visualOverride.ModelId > 0 ? visualOverride.ModelId : sourceItem.Model;
            _effect = visualOverride.EffectId > 0 ? visualOverride.EffectId : sourceItem.Effect;
            _extension = visualOverride.Extension ?? sourceItem.Extension;
        }

        public override int Model
        {
            get => _model;
            set { }
        }

        public override int Effect
        {
            get => _effect;
            set { }
        }

        public override byte Extension
        {
            get => _extension;
            set { }
        }
    }

    /// <summary>
    /// This class represents a full player inventory
    /// and contains functions that can be used to
    /// add and remove items from the player
    /// </summary>
    public class GamePlayerInventory : GameLivingInventory
    {
        private static readonly Logging.Logger Log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        #region Constructor/Declaration/LoadDatabase/SaveDatabase

        /// <summary>
        /// Holds the player that owns
        /// this inventory
        /// </summary>
        protected readonly GamePlayer m_player;

        /// <summary>
        /// Constructs a new empty inventory for player
        /// </summary>
        /// <param name="player">GamePlayer to create the inventory for</param>
        public GamePlayerInventory(GamePlayer player)
        {
            m_player = player;
        }

        public override bool LoadFromDatabase(string inventoryId)
        {
            var items = GameLoopAsyncHelper.GetResult(StartLoadFromDatabaseTask(inventoryId));
            return LoadInventory(inventoryId, items);
        }

        public override Task<IList> StartLoadFromDatabaseTask(string inventoryId)
        {
            // We only want to cache items in the players personal inventory and personal vault.
            // If we cache ALL items them all vault code must make sure to update cache, which is not ideal
            // in addition, a player with a housing vault may still have an item in cache that may have been
            // removed by another player with the appropriate house permission.

            WhereClause whereClause = DB.Column("SlotPosition").IsLessOrEqualTo((int) eInventorySlot.LastVault).Or(DB.Column("SlotPosition").IsGreaterOrEqualTo(500).And(DB.Column("SlotPosition").IsLessThan(600)));
            return DOLDB<DbInventoryItem>.SelectObjectsAsync(DB.Column("OwnerID").IsEqualTo(inventoryId).And(whereClause)).ContinueWith(task => task.Result as IList);
        }

        public override bool LoadInventory(string inventoryId, IList items)
        {
            lock (Lock)
            {
                try
                {
                    m_items.Clear();

                    foreach (DbInventoryItem item in items)
                    {
                        try
                        {
                            // Protect rows created before the server-side quest-item marker existed.
                            // Unlock ordinary items an older rule marked (bought Battlegrounds Medallions).
                            QuestItemProtection.UnmarkOrdinary(item);
                            QuestItemProtection.Mark(item);
                            eInventorySlot itemSlot = (eInventorySlot) item.SlotPosition;

                            if (item.CanUseEvery > 0)
                                item.SetCooldown();

                            if (GetValidInventorySlot((eInventorySlot) item.SlotPosition) is eInventorySlot.Invalid)
                            {
                                if (Log.IsErrorEnabled)
                                    Log.Error($"Tried to load an item in invalid slot, ignored. Item id={item.ObjectId}");

                                continue;
                            }

                            if (m_items.ContainsKey(itemSlot))
                            {
                                DbInventoryItem currentItem = m_items[itemSlot];
                                if (Log.IsErrorEnabled)
                                    Log.Error($"Error loading {m_player.Name}'s ({inventoryId}) inventory!\nDuplicate item {currentItem.Name} found in slot {itemSlot} when trying to add {item.Name}; Skipping!");

                                continue;
                            }

                            // Depending on whether or not the item is an artifact we will
                            // create different types of inventory items. That way we can speed
                            // up item type checks and implement item delve information in
                            // a natural way, i.e. through inheritance.
                            GameInventoryItem playerItem = GameInventoryItem.Create(item);

                            // Since the `DbInventoryItem` has just been loaded and we had to recreate one because of poo poo design, we need to take a new snapshot.
                            // The snapshot is used to ensure we're not saving every column on the next save.
                            playerItem.Dirty = false;
                            playerItem.TakeSnapshot();

                            if (!playerItem.CheckValid(m_player))
                            {
                                if (Log.IsErrorEnabled)
                                    Log.ErrorFormat($"Item '{item.Name}', ClassType '{item.ClassType}' failed valid test for player '{m_player.Name}'!");

                                continue;
                            }

                            m_items.Add(itemSlot, playerItem);
                        }
                        catch (Exception ex)
                        {
                            if (Log.IsErrorEnabled)
                                Log.Error($"Error loading player inventory ({inventoryId}), Inventory_ID: {item.ObjectId} ({item.ITemplate_Id ?? ""}, {item.UTemplate_Id ?? ""}), slot: {item.SlotPosition}", ex);
                        }
                    }

                    foreach (eInventorySlot slot in EquipmentSlots)
                    {
                        if (slot is >= eInventorySlot.RightHandWeapon and <= eInventorySlot.DistanceWeapon)
                            continue;

                        if (m_items.TryGetValue(slot, out DbInventoryItem item))
                            m_player.OnItemEquipped(item, slot);
                    }

                    UpdateInventoryWeight();
                    return true;
                }
                catch (Exception e)
                {
                    if (Log.IsErrorEnabled)
                        Log.Error($"Error loading player inventory ({inventoryId}). Load aborted!", e);

                    return false;
                }
            }
        }

        public override bool SaveIntoDatabase(string inventoryID)
        {
            List<DbInventoryItem> itemsToDelete = new();
            List<DbInventoryItem> itemsToUpdate = new();
            List<DbInventoryItem> itemsToAdd = new();

            lock (Lock)
            {
                // Collect items to be deleted.
                foreach (DbInventoryItem item in _itemsAwaitingDeletion)
                {
                    bool canPersist = item is not GameInventoryItem gameItem || gameItem.CanPersist;

                    if (canPersist)
                        itemsToDelete.Add(item);
                }

                _itemsAwaitingDeletion.Clear();

                // Collect items to be updated or added.
                foreach (var pair in m_items)
                {
                    DbInventoryItem item = pair.Value;

                    if (item == null)
                        continue;

                    bool canPersist = item is not GameInventoryItem gameItem || gameItem.CanPersist;

                    if (!canPersist)
                        continue;

                    int slot = (int) pair.Key;

                    if (item.SlotPosition != slot)
                    {
                        if (Log.IsErrorEnabled)
                            Log.Error($"Item's slot doesn't match. Changing it to InventorySlot. (SlotPosition: {item.SlotPosition}) (InventorySlot: {slot}) (ObjectId: {item.ObjectId}");

                        item.SlotPosition = slot;
                    }

                    if (GetValidInventorySlot((eInventorySlot) item.SlotPosition) is eInventorySlot.Invalid)
                    {
                        if (Log.IsErrorEnabled)
                            Log.Error($"Item's slot position is invalid. (SlotPosition: {item.SlotPosition}) (ObjectId: {item.ObjectId})");

                        continue;
                    }

                    if (item.OwnerID != m_player.InternalID)
                    {
                        if (Log.IsErrorEnabled)
                            Log.Error($"Item's owner ID doesn't equal inventory owner's ID. (ItemOwner: {item.OwnerID}) (InventoryOwner: {m_player.InternalID}) (ObjectId: {item.ObjectId}");

                        continue;
                    }

                    if (item.IsStackable && item.Count == 0) // Failsafe in case count wasn't properly tracked.
                        itemsToDelete.Add(item);
                    else if (item.IsPersisted)
                        itemsToUpdate.Add(item);
                    else
                        itemsToAdd.Add(item);
                }
            }

            if (itemsToDelete.Count > 0)
            {
                try
                {
                    GameServer.Database.DeleteObject(itemsToDelete);
                }
                catch (Exception e)
                {
                    if (Log.IsErrorEnabled)
                        Log.Error($"Error during batch deleting items. (Item count: {itemsToDelete.Count}) (Player: {m_player})", e);
                }
            }

            if (itemsToUpdate.Count > 0)
            {
                try
                {
                    GameServer.Database.SaveObject(itemsToUpdate);
                }
                catch (Exception e)
                {
                    if (Log.IsErrorEnabled)
                        Log.Error($"Error during batch saving (updating) items. (Item count: {itemsToUpdate.Count}) (Player: {m_player})", e);
                }
            }

            if (itemsToAdd.Count > 0)
            {
                try
                {
                    GameServer.Database.AddObject(itemsToAdd);
                    foreach (DbInventoryItem item in itemsToAdd)
                    {
                        if (item.IsPersisted)
                            item.TakeSnapshot();
                    }
                }
                catch (Exception e)
                {
                    if (Log.IsErrorEnabled)
                        Log.Error($"Error during batch adding (inserting) items. (Item count: {itemsToAdd.Count}) (Player: {m_player})", e);
                }
            }

            return true;
        }

        #endregion Constructor/Declaration/LoadDatabase/SaveDatabase

        #region Add/Remove

        public override bool AddItem(eInventorySlot slot, DbInventoryItem item)
        {
            return AddItem(slot, item, true);
        }

        public override bool AddItemWithoutDbAddition(eInventorySlot slot, DbInventoryItem item)
        {
            return AddItem(slot, item, false);
        }

        private bool AddItem(eInventorySlot slot, DbInventoryItem item, bool markForAddition)
        {
            if (WouldExceedFrontierResourceCarryCap(item, Math.Max(1, item?.Count ?? 0), slot))
                return false;

            if (!base.AddItem(slot, item))
                return false;

            item.OwnerID = m_player.InternalID;

            if (markForAddition)
            {
                bool canPersist = true;

                if (item is GameInventoryItem gameItem)
                    canPersist = gameItem.CanPersist;

                if (canPersist)
                {
                    for (int i = _itemsAwaitingDeletion.Count - 1; i >= 0; i--)
                    {
                        DbInventoryItem _itemAwaitingDeletion = _itemsAwaitingDeletion[i];

                        if (_itemAwaitingDeletion == item)
                        {
                            _itemsAwaitingDeletion.SwapRemoveAt(i);
                            break;
                        }
                    }
                }
            }

            if (IsEquippedSlot((eInventorySlot) item.SlotPosition))
            {
                m_player.OnItemEquipped(item, eInventorySlot.Invalid);

                if (IsWeaponSlot((eInventorySlot) item.SlotPosition))
                    m_player.RefreshActiveWeapons();
            }

            m_player.Notify(PlayerInventoryEvent.ItemAdded, this, new ItemAddedArgs(item));
            if (m_player is BTPlayer btp)
            {
                 btp.OnDoAction(EPlayerAction.ItemAdded, new ItemAddedArgs(item));
            }

            (item as IGameInventoryItem)?.OnReceive(m_player);
            return true;
        }

        public override bool AddTemplate(DbInventoryItem sourceItem, int count, eInventorySlot minSlot, eInventorySlot maxSlot)
        {
            if (WouldExceedFrontierResourceCarryCap(sourceItem, count, minSlot))
                return false;

            bool added = base.AddTemplate(sourceItem, count, minSlot, maxSlot);
            if (added)
            {
            }
            return added;
        }

        public override bool RemoveItem(DbInventoryItem item)
        {
            return RemoveItem(item, true);
        }

        public override bool RemoveItemWithoutDbDeletion(DbInventoryItem item)
        {
            return RemoveItem(item, false);
        }

        private bool RemoveItem(DbInventoryItem item, bool markForDeletion)
        {
            if (item == null)
                return false;

            if (item.OwnerID != m_player.InternalID)
            {
                if (Log.IsErrorEnabled)
                    Log.Error($"{m_player.Name} tried to remove item with wrong owner ({item})\n{Environment.StackTrace}");

                return false;
            }

            eInventorySlot oldSlot = (eInventorySlot) item.SlotPosition;

            if (!base.RemoveItem(item))
                return false;

            if (markForDeletion)
            {
                bool canPersist = true;

                if (item is GameInventoryItem gameItem)
                    canPersist = gameItem.CanPersist;

                // Only add the item to our items awaiting deletion list if it was actually added to the database.
                if (canPersist && item.IsPersisted)
                    _itemsAwaitingDeletion.Add(item);

                // Unique items have generated Id_nb values. Do not retain a cooldown
                // property for an item that has permanently left this inventory.
                if (item.Id_nb != null &&
                    (item.Id_nb.StartsWith("Unique_", StringComparison.Ordinal) ||
                     item.Id_nb.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal) >= 0))
                {
                    m_player.TempProperties.RemoveProperty(GamePlayer.ITEM_REUSE_DELAY_PREFIX + item.Id_nb);
                }
            }

            m_player.TradeWindow?.RemoveItemToTrade(item);

            // Check if it's a quiver first, since `IsEquippedSlot` would return true.
            if (oldSlot is >= eInventorySlot.FirstQuiver and <= eInventorySlot.FourthQuiver)
                m_player.SwitchQuiver(eActiveQuiverSlot.None, true);
            else if (IsEquippedSlot(oldSlot))
            {
                m_player.OnItemUnequipped(item, oldSlot);

                if (IsWeaponSlot(oldSlot))
                    m_player.RefreshActiveWeapons();
            }

            (item as IGameInventoryItem)?.OnLose(m_player);
            return true;
        }

        public override bool AddCountToStack(DbInventoryItem item, int count)
        {
            if (item != null && item.OwnerID != m_player.InternalID)
            {
                if (Log.IsErrorEnabled)
                    Log.Error("Item owner not equals inventory owner.\n" + Environment.StackTrace);

                return false;
            }

            if (item != null && WouldExceedFrontierResourceCarryCap(item, count, (eInventorySlot)item.SlotPosition))
                return false;

            return base.AddCountToStack(item, count);
        }

        /// <summary>
        /// The frontier resource cap limits what a player can carry, and is counted over the
        /// backpack alone. Enforcing it on a destination outside the backpack — a vault slot, say —
        /// would block storage the rule was never meant to restrict.
        /// </summary>
        private static bool IsCarriedSlot(eInventorySlot slot)
        {
            return slot >= eInventorySlot.FirstBackpack && slot <= eInventorySlot.LastBackpack;
        }

        private bool WouldExceedFrontierResourceCarryCap(DbInventoryItem item, int count, eInventorySlot destination)
        {
            return IsCarriedSlot(destination) && WouldExceedFrontierResourceCarryCap(item, count);
        }

        private bool WouldExceedFrontierResourceCarryCap(DbInventoryItem item, int count)
        {
            if (item == null || count <= 0 || !KeepReforgeService.IsFrontierResource(item))
                return false;

            DbInventoryItem incoming = new()
            {
                Id_nb = item.Id_nb,
                Count = count,
            };

            return !KeepReforgeService.CanCarryFrontierResource(m_player, incoming, count);
        }

        public override bool RemoveCountFromStack(DbInventoryItem item, int count)
        {
            if (item != null && item.OwnerID != m_player.InternalID)
            {
                if (Log.IsErrorEnabled)
                    Log.Error("Item owner not equals inventory owner.\n" + Environment.StackTrace);

                return false;
            }

            return base.RemoveCountFromStack(item, count);
        }

        #endregion Add/Remove

        #region Get Inventory Informations

        /// <summary>
        /// Check if the slot is valid in this inventory
        /// </summary>
        /// <param name="slot">SlotPosition to check</param>
        /// <returns>the slot if it's valid or eInventorySlot.Invalid if not</returns>
        protected override eInventorySlot GetValidInventorySlot(eInventorySlot slot)
        {
            switch (slot)
            {
                case eInventorySlot.LastEmptyQuiver:
                    slot = FindLastEmptySlot(eInventorySlot.FirstQuiver, eInventorySlot.FourthQuiver);
                    break;
                case eInventorySlot.FirstEmptyQuiver:
                    slot = FindFirstEmptySlot(eInventorySlot.FirstQuiver, eInventorySlot.FourthQuiver);
                    break;
                case eInventorySlot.LastEmptyVault:
                    slot = FindLastEmptySlot(eInventorySlot.FirstVault, eInventorySlot.LastVault);
                    break;
                case eInventorySlot.FirstEmptyVault:
                    slot = FindFirstEmptySlot(eInventorySlot.FirstVault, eInventorySlot.LastVault);
                    break;
                case eInventorySlot.LastEmptyBackpack:
                    slot = FindLastEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    break;
                case eInventorySlot.FirstEmptyBackpack:
                    slot = FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
                    break;
                    // INVENTAIRE DES CHEVAUX
                case eInventorySlot.LastEmptyBagHorse:
                    slot = FindLastEmptySlot(eInventorySlot.FirstBagHorse, eInventorySlot.LastBagHorse);
                    break;
                case eInventorySlot.FirstEmptyBagHorse:
                    slot = FindFirstEmptySlot(eInventorySlot.FirstBagHorse, eInventorySlot.LastBagHorse);
                    break;
            }

            if ((slot >= eInventorySlot.FirstBackpack && slot <= eInventorySlot.LastBackpack)
                //				|| ( slot >= eInventorySlot.Mithril && slot <= eInventorySlot.Copper ) // can't place items in money slots, is it?
                || (slot >= eInventorySlot.HorseArmor && slot <= eInventorySlot.Horse)
                || (slot >= eInventorySlot.FirstVault && slot <= eInventorySlot.LastVault)
                || (slot >= eInventorySlot.HouseVault_First && slot <= eInventorySlot.HouseVault_Last)
                || (slot >= eInventorySlot.Consignment_First && slot <= eInventorySlot.Consignment_Last)
                || (slot == eInventorySlot.Mythical)
                // INVENTAIRE DES CHEVAUX
                || (slot >= eInventorySlot.FirstBagHorse && slot <= eInventorySlot.LastBagHorse))
                return slot;


            return base.GetValidInventorySlot(slot);
        }

        #endregion Get Inventory Informations

        #region Move Item

        public override bool MoveItem(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
        {
            if (!CheckPlayerState())
                return false;

            DbInventoryItem fromItem;
            DbInventoryItem toItem;
            bool moved;

            lock (Lock)
            {
                if (!GetValidInventorySlot(ref fromSlot) || !GetValidInventorySlot(ref toSlot))
                    return false;

                // Just change active weapon if placed in same slot.
                if (fromSlot == toSlot)
                {
                    switch (toSlot)
                    {
                        case eInventorySlot.RightHandWeapon:
                        case eInventorySlot.LeftHandWeapon:
                        {
                            m_player.SwitchWeapon(eActiveWeaponSlot.Standard);
                            return false;
                        }
                        case eInventorySlot.TwoHandWeapon:
                        {
                            m_player.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                            return false;
                        }
                        case eInventorySlot.DistanceWeapon:
                        {
                            m_player.SwitchWeapon(eActiveWeaponSlot.Distance);
                            return false;
                        }
                    }
                }

                m_items.TryGetValue(fromSlot, out fromItem);
                m_items.TryGetValue(toSlot, out toItem);

                if (fromItem == toItem || fromItem == null)
                {
                    m_player.Out.SendInventorySlotsUpdate(null);
                    return false;
                }

                if (!CheckHorseInventoryRestrictions(fromSlot, toSlot))
                    return false;

                if (!CheckPoisonApplication(fromItem, toItem))
                    return false;

                if (!CheckItemsRestrictions(fromItem, toItem, fromSlot, toSlot))
                    return false;

                bool resourceStacking = toItem != null && toItem.IsStackable && toItem.Name.Equals(fromItem.Name);
                if (!IsCarriedSlot(fromSlot) && IsCarriedSlot(toSlot))
                {
                    int incomingCount = resourceStacking ? Math.Min(fromItem.Count, toItem.MaxCount - toItem.Count)
                        : toItem != null || itemCount == 0 ? fromItem.Count : Math.Min(itemCount, fromItem.Count);
                    if (!KeepReforgeService.CanReceiveFrontierResourcesFromVault(m_player, fromItem, incomingCount,
                        resourceStacking ? null : toItem))
                        return false;
                }
                else if (IsCarriedSlot(fromSlot) && !IsCarriedSlot(toSlot) && toItem != null && !resourceStacking
                    && !KeepReforgeService.CanReceiveFrontierResourcesFromVault(m_player, toItem, toItem.Count, fromItem))
                    return false;

                moved = base.MoveItem(fromSlot, toSlot, itemCount);
            }

            if (!moved)
                return false;

            OnItemMove(fromItem, toItem, fromSlot, toSlot);
            return true;
        }

        public override bool CheckItemsBeforeMovingFromOrToExternalInventory(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot externalSlot, eInventorySlot playerInventorySlot, int itemCount)
        {
            if (!CheckPlayerState())
                return false;

            lock (Lock)
            {
                if (!GetValidInventorySlot(ref playerInventorySlot))
                    return false;

                if (!CheckHorseInventoryRestrictions(externalSlot, playerInventorySlot))
                    return false;

                if (!CheckPoisonApplication(fromItem, toItem))
                    return false;

                if (!CheckItemsRestrictions(fromItem, toItem, externalSlot, playerInventorySlot))
                    return false;
            }

            return true;
        }

        public override void OnItemMove(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            CheckAttackStateChange(m_player, fromSlot, toSlot);
            CheckTradeWindow(m_player, fromItem, toItem);
            SwitchWeaponContextually(m_player, fromSlot, toSlot);

            static void CheckAttackStateChange(GamePlayer player, eInventorySlot fromSlot, eInventorySlot toSlot)
            {
                if (fromSlot is (>= eInventorySlot.RightHandWeapon and <= eInventorySlot.DistanceWeapon) or (>= eInventorySlot.FirstQuiver and <= eInventorySlot.FourthQuiver) ||
                    toSlot is (>= eInventorySlot.RightHandWeapon and <= eInventorySlot.DistanceWeapon) or (>= eInventorySlot.FirstQuiver and <= eInventorySlot.FourthQuiver))
                {
                    player.attackComponent.StopAttack();
                }
            }

            static void CheckTradeWindow(GamePlayer player, DbInventoryItem fromItem, DbInventoryItem toItem)
            {
                ITradeWindow window = player.TradeWindow;

                if (window != null)
                {
                    window.RemoveItemToTrade(toItem);
                    window.RemoveItemToTrade(fromItem);
                }
            }

            static void SwitchWeaponContextually(GamePlayer player, eInventorySlot fromSlot, eInventorySlot toSlot)
            {
                switch (toSlot)
                {
                    case eInventorySlot.RightHandWeapon:
                    {
                        player.SwitchWeapon(eActiveWeaponSlot.Standard);
                        break;
                    }
                    case eInventorySlot.TwoHandWeapon:
                    {
                        player.SwitchWeapon(eActiveWeaponSlot.TwoHanded);
                        break;
                    }
                    case eInventorySlot.DistanceWeapon:
                    {
                        player.SwitchWeapon(eActiveWeaponSlot.Distance);
                        break;
                    }
                    case eInventorySlot.LeftHandWeapon:
                    {
                        if (player.ActiveWeaponSlot is not eActiveWeaponSlot.Distance)
                            player.SwitchWeapon(player.ActiveWeaponSlot);
                        else
                            player.SwitchWeapon(eActiveWeaponSlot.Standard);

                        break;
                    }
                    case eInventorySlot.FirstQuiver:
                    {
                        player.SwitchQuiver(eActiveQuiverSlot.First, true);
                        break;
                    }
                    case eInventorySlot.SecondQuiver:
                    {
                        player.SwitchQuiver(eActiveQuiverSlot.Second, true);
                        break;
                    }
                    case eInventorySlot.ThirdQuiver:
                    {
                        player.SwitchQuiver(eActiveQuiverSlot.Third, true);
                        break;
                    }
                    case eInventorySlot.FourthQuiver:
                    {
                        player.SwitchQuiver(eActiveQuiverSlot.Fourth, true);
                        break;
                    }
                    default:
                    {
                        // A swap leaves the weapon slot occupied by the item that came from `toSlot`, so the active
                        // weapon slot must be kept and refreshed to point at the new item instead of being abandoned.
                        bool weaponSlotStillOccupied = player.Inventory.GetItem(fromSlot) != null;

                        switch (fromSlot)
                        {
                            case eInventorySlot.RightHandWeapon:
                            {
                                if (player.ActiveWeaponSlot is eActiveWeaponSlot.Standard)
                                    player.SwitchWeapon(weaponSlotStillOccupied ? eActiveWeaponSlot.Standard : eActiveWeaponSlot.TwoHanded);

                                break;
                            }
                            case eInventorySlot.TwoHandWeapon:
                            {
                                if (player.ActiveWeaponSlot is eActiveWeaponSlot.TwoHanded)
                                    player.SwitchWeapon(weaponSlotStillOccupied ? eActiveWeaponSlot.TwoHanded : eActiveWeaponSlot.Standard);

                                break;
                            }
                            case eInventorySlot.DistanceWeapon:
                            {
                                if (player.ActiveWeaponSlot is eActiveWeaponSlot.Distance)
                                    player.SwitchWeapon(weaponSlotStillOccupied ? eActiveWeaponSlot.Distance : eActiveWeaponSlot.Standard);

                                break;
                            }
                            case eInventorySlot.LeftHandWeapon:
                            {
                                if (player.ActiveWeaponSlot is eActiveWeaponSlot.TwoHanded or eActiveWeaponSlot.Standard)
                                    player.SwitchWeapon(player.ActiveWeaponSlot);

                                break;
                            }
                        }

                        if (fromSlot is >= eInventorySlot.FirstQuiver and <= eInventorySlot.FourthQuiver)
                            player.SwitchQuiver(eActiveQuiverSlot.None, true);

                        break;
                    }
                }
            }
        }

        private bool GetValidInventorySlot(ref eInventorySlot slot)
        {
            slot = GetValidInventorySlot(slot);

            if (slot != eInventorySlot.Invalid)
                return true;

            ChatUtil.SendDebugMessage(m_player, $"Invalid slot: {slot}.");
            m_player.Out.SendInventorySlotsUpdate(null);
            return false;
        }

        private bool CheckPlayerState()
        {
            if (m_player.IsAlive)
                return true;

            m_player.Out.SendMessage("You can't change your inventory when dead!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            m_player.Out.SendInventorySlotsUpdate(null);
            return false;
        }

        private bool CheckHorseInventoryRestrictions(eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            if (toSlot is not >= eInventorySlot.FirstBagHorse or not <= eInventorySlot.LastBagHorse && fromSlot is not >= eInventorySlot.FirstBagHorse or not <= eInventorySlot.LastBagHorse)
                return true;

            // Don't let player move active horse to a horse bag, which will disable all bags!
            if (fromSlot == eInventorySlot.Horse)
                m_player.Out.SendMessage("You can't move your active horse into a saddlebag!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            else if (m_player.Client.Account.PrivLevel != 1 || (m_player.CanUseHorseInventorySlot((int) fromSlot) && m_player.CanUseHorseInventorySlot((int) toSlot)))
                return true;

            m_player.Out.SendInventorySlotsUpdate(null);
            return false;
        }

        private bool CheckPoisonApplication(DbInventoryItem fromItem, DbInventoryItem toItem)
        {
            if (toItem == null || (eObjectType) fromItem.Object_Type != eObjectType.Poison || !GlobalConstants.IsWeapon(toItem.Object_Type))
                return true;

            m_player.ApplyPoison(fromItem, toItem);
            m_player.Out.SendInventorySlotsUpdate(null);
            return false;
        }

        private bool CheckItemsRestrictions(DbInventoryItem fromItem, DbInventoryItem toItem, eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            if (CheckItemClassRestriction(fromItem, toSlot) &&
                CheckItemClassRestriction(toItem, fromSlot) &&
                CheckItemRealmRestriction(fromItem, toSlot) &&
                CheckItemRealmRestriction(toItem, fromSlot) &&
                CheckItemSlotRestriction(fromItem, toSlot) &&
                CheckItemSlotRestriction(toItem, fromSlot))
            {
                return true;
            }

            m_player.Out.SendInventorySlotsUpdate(null);
            return false;
        }

        private bool CheckItemRealmRestriction(DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null || item.Realm <= 0 || (eRealm) item.Realm == m_player.Realm || m_player.Client.Account.PrivLevel > 1)
                return true;

            if (slot is > eInventorySlot.MaxEquipable or (>= eInventorySlot.FirstBackpack and <= eInventorySlot.LastBackpack) or eInventorySlot.HorseArmor or eInventorySlot.HorseBarding)
                return true;

            m_player.Out.SendMessage("You cannot equip an item from another realm!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private bool CheckItemClassRestriction(DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null || string.IsNullOrEmpty(item.AllowedClasses) || m_player.Client.Account.PrivLevel > 1)
                return true;

            if (slot is > eInventorySlot.MaxEquipable or (>= eInventorySlot.FirstBackpack and <= eInventorySlot.LastBackpack))
                return true;

            foreach (string allowed in Util.SplitCSV(item.AllowedClasses, true))
            {
                if (m_player.CharacterClass.ID == int.Parse(allowed))
                    return true;
            }

            m_player.Out.SendMessage("Your class cannot use this item!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        private bool CheckItemSlotRestriction(DbInventoryItem item, eInventorySlot slot)
        {
            if (item == null)
                return true;
            
            if (item is BlackthornPattern && !(slot >= eInventorySlot.FirstVault && slot <= eInventorySlot.AccountVault_Last) && !(slot >= eInventorySlot.FirstBackpack && slot <= eInventorySlot.LastBackpack))
            {
                m_player.Out.SendMessage($"You cannot equip a pattern!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            switch (slot)
            {
                case eInventorySlot.Mythical:
                {
                    if ((eInventorySlot) item.Item_Type is not eInventorySlot.Mythical)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    if (item.Type_Damage > m_player.ChampionLevel)
                    {
                        m_player.Out.SendMessage($"You can't use {item.GetName(0, true)}, you should increase your champion level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.HorseBarding:
                {
                    if ((eInventorySlot) item.Item_Type is not eInventorySlot.HorseBarding)
                    {
                        m_player.Out.SendMessage($"You can't put {item.GetName(0, true)} in your active barding slot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.HorseArmor:
                {
                    if ((eInventorySlot) item.Item_Type is not eInventorySlot.HorseArmor)
                    {
                        m_player.Out.SendMessage($"You can't put {item.GetName(0, true)} in your active horse armor slot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.Horse:
                {
                    if ((eInventorySlot) item.Item_Type is not eInventorySlot.Horse)
                    {
                        m_player.Out.SendMessage($"You can't put {item.GetName(0, true)} in your active mount slot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.RightHandWeapon:
                {
                    if ((eObjectType) item.Object_Type is eObjectType.Shield ||
                        ((eInventorySlot) item.Item_Type is not eInventorySlot.RightHandWeapon and not eInventorySlot.LeftHandWeapon))
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if (!m_player.HasAbilityToUseItem(item.Template))
                    {
                        m_player.Out.SendMessage("You have no skill in using this weapon type!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.TwoHandWeapon:
                {
                    if ((eObjectType) item.Object_Type is eObjectType.Shield ||
                        ((eInventorySlot) item.Item_Type is not eInventorySlot.RightHandWeapon and not eInventorySlot.LeftHandWeapon and not eInventorySlot.TwoHandWeapon && (eObjectType) item.Object_Type is not eObjectType.Instrument))
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if (!m_player.HasAbilityToUseItem(item.Template))
                    {
                        m_player.Out.SendMessage("You have no skill in using this weapon type!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.LeftHandWeapon:
                {
                    if ((eInventorySlot) item.Item_Type != slot ||
                        ((eObjectType) item.Object_Type is not eObjectType.Shield && !m_player.attackComponent.CanUseLefthandedWeapon))
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if ((eObjectType)item.Object_Type is eObjectType.LeftAxe && m_player.CharacterClass.ID == (int)eCharacterClass.Savage)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if (!m_player.HasAbilityToUseItem(item.Template))
                    {
                        m_player.Out.SendMessage("You have no skill in using this weapon type!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.DistanceWeapon:
                {
                    if ((eInventorySlot) item.Item_Type != slot && (eObjectType) item.Object_Type is not eObjectType.Instrument)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if (!m_player.HasAbilityToUseItem(item.Template))
                    {
                        m_player.Out.SendMessage("You have no skill in using this weapon type!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.HeadArmor:
                case eInventorySlot.HandsArmor:
                case eInventorySlot.FeetArmor:
                case eInventorySlot.TorsoArmor:
                case eInventorySlot.LegsArmor:
                case eInventorySlot.ArmsArmor:
                {
                    if ((eInventorySlot) item.Item_Type != slot)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }
                    else if (!m_player.HasAbilityToUseItem(item.Template))
                    {
                        m_player.Out.SendMessage("You have no skill in wearing this armor type!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.Jewelry:
                case eInventorySlot.Cloak:
                case eInventorySlot.Neck:
                case eInventorySlot.Waist:
                {
                    if ((eInventorySlot) item.Item_Type != slot)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.LeftBracer:
                case eInventorySlot.RightBracer:
                {
                    if (item.Item_Type is not Slot.RIGHTWRIST and not Slot.LEFTWRIST)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.LeftRing:
                case eInventorySlot.RightRing:
                {
                    if (item.Item_Type is not Slot.LEFTRING and not Slot.RIGHTRING)
                    {
                        m_player.Out.SendMessage($"{item.GetName(0, true)} can't go there!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
                case eInventorySlot.FirstQuiver:
                case eInventorySlot.SecondQuiver:
                case eInventorySlot.ThirdQuiver:
                case eInventorySlot.FourthQuiver:
                {
                    if ((eObjectType) item.Object_Type is not eObjectType.Arrow and not eObjectType.Bolt)
                    {
                        m_player.Out.SendMessage($"You can't put your {item.Name} in your quiver!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    break;
                }
            }

            return true;
        }

        #endregion Move Item

        #region Combine/Exchange/Stack Items

        /// <summary>
        /// Combine 2 items together if possible
        /// </summary>
        /// <param name="fromItem">First Item</param>
        /// <param name="toItem">Second Item</param>
        /// <returns>true if items combined successfully</returns>
        protected override bool CombineItems(DbInventoryItem fromItem, DbInventoryItem toItem)
        {
            if (toItem == null ||
                fromItem.SlotPosition < (int) eInventorySlot.FirstBackpack ||
                fromItem.SlotPosition > (int) eInventorySlot.LastBackpack)
                return false;

            // If user dragged a non-pattern item onto a pattern, swap them
            // so the pattern's Combine() method is called correctly
            if (fromItem is not BlackthornPattern && toItem is BlackthornPattern)
            {
                (fromItem, toItem) = (toItem, fromItem);
            }

            if (fromItem is IGameInventoryItem gameInventoryItem && gameInventoryItem.Combine(m_player, toItem))
                return true;

            //Is the fromItem a dye or dyepack?
            //TODO shouldn't be done with model check
            switch (fromItem.Model)
            {
                case 229:
                case 494:
                case 495:
                case 538:
                    return DyeItem(fromItem, toItem);
            }

            return false;
        }

        /// <summary>
        /// Stack an item with another one
        /// </summary>
        /// <param name="fromSlot">First SlotPosition</param>
        /// <param name="toSlot">Second SlotPosition</param>
        /// <param name="itemCount">How many items to move</param>
        /// <returns>true if items stacked successfully</returns>
        protected override bool StackItems(eInventorySlot fromSlot, eInventorySlot toSlot, int itemCount)
        {
            m_items.TryGetValue(fromSlot, out DbInventoryItem fromItem);
            m_items.TryGetValue(toSlot, out DbInventoryItem toItem);

            if (toSlot is
                (> eInventorySlot.HorseArmor and < eInventorySlot.FirstQuiver) or
                (> eInventorySlot.FourthQuiver and < eInventorySlot.FirstBackpack))
            {
                return false;
            }

            // A negative count would split off a negative stack and add to the source.
            if (itemCount < 0)
                return false;

            if (itemCount == 0)
                itemCount = fromItem.Count > 0 ? fromItem.Count : 1;

            if (toItem != null && toItem.IsStackable && toItem.Name.Equals(fromItem.Name))
            {
                if (!IsCarriedSlot(fromSlot) && IsCarriedSlot(toSlot)
                    && !KeepReforgeService.CanReceiveFrontierResourcesFromVault(m_player, fromItem,
                        Math.Min(fromItem.Count, toItem.MaxCount - toItem.Count)))
                    return false;

                if (fromItem.Count + toItem.Count > fromItem.MaxCount)
                {
                    fromItem.Count -= toItem.MaxCount - toItem.Count;
                    toItem.Count = toItem.MaxCount;
                }
                else
                {
                    toItem.Count += fromItem.Count;
                    RemoveItem(fromItem);
                }

                return true;
            }

            if (toItem != null || fromItem.Count <= itemCount)
                return false;

            DbInventoryItem newItem = fromItem.Clone() as DbInventoryItem;
            m_items[toSlot] = newItem;
            newItem.Count = itemCount;
            newItem.SlotPosition = (int) toSlot;
            fromItem.Count -= itemCount;
            newItem.AllowAdd = fromItem.Template.AllowAdd;
            return true;
        }

        /// <summary>
        /// Exchange one item position with another one
        /// </summary>
        /// <param name="fromSlot">First SlotPosition</param>
        /// <param name="toSlot">Second SlotPosition</param>
        /// <returns>true if items exchanged successfully</returns>
        protected override bool SwapItems(eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            m_items.TryGetValue(fromSlot, out DbInventoryItem fromItem);
            m_items.TryGetValue(toSlot, out DbInventoryItem toItem);

            bool fromSlotEquipped = IsEquippedSlot(fromSlot);
            bool toSlotEquipped = IsEquippedSlot(toSlot);

            if (!base.SwapItems(fromSlot, toSlot) || fromSlotEquipped == toSlotEquipped)
                return false;

            if (toItem != null)
            {
                if (toSlotEquipped)
                    m_player.OnItemUnequipped(toItem, toSlot);
                else
                    m_player.OnItemEquipped(toItem, toSlot);
            }

            if (fromItem != null)
            {
                if (fromSlotEquipped)
                    m_player.OnItemUnequipped(fromItem, fromSlot);
                else
                    m_player.OnItemEquipped(fromItem, fromSlot);
            }

            return true;
        }

        /// <summary>
        /// Checks if slot is equipped on player
        /// </summary>
        /// <param name="slot">The slot to check</param>
        /// <returns>true if slot is one of equipment slots and should add magical bonuses</returns>
        public virtual bool IsEquippedSlot(eInventorySlot slot)
        {
            // skip weapons. only active weapons should fire equip event, done in player.SwitchWeapon
            if (slot is > eInventorySlot.DistanceWeapon or < eInventorySlot.RightHandWeapon)
                return EquipmentSlots.Contains(slot);

            switch (slot)
            {
                case eInventorySlot.RightHandWeapon:
                    return (m_player.VisibleActiveWeaponSlots & 0x0F) == 0x00;

                case eInventorySlot.LeftHandWeapon:
                    return (m_player.VisibleActiveWeaponSlots & 0xF0) == 0x10;

                case eInventorySlot.TwoHandWeapon:
                    return (m_player.VisibleActiveWeaponSlots & 0x0F) == 0x02;

                case eInventorySlot.DistanceWeapon:
                    return (m_player.VisibleActiveWeaponSlots & 0x0F) == 0x03;
            }

            return false;
        }

        private static bool IsWeaponSlot(eInventorySlot slot)
        {
            return slot is >= eInventorySlot.RightHandWeapon and <= eInventorySlot.DistanceWeapon;
        }

        #endregion Combine/Exchange/Stack Items

        #region Encumberance

        private int _inventoryWeight;
        protected bool _requiresInventoryWeightUpdate = true; // Must be set to true every time something happens in the player's inventory.
        public override int InventoryWeight => _inventoryWeight;

        public override bool UpdateInventoryWeight()
        {
            int newInventoryWeight = 0;

            lock (Lock)
            {
                foreach (var pair in m_items)
                {
                    if (IsValidSlot(pair.Key))
                        newInventoryWeight += pair.Value.Weight;
                }

                newInventoryWeight /= 10;

                if (_inventoryWeight != newInventoryWeight)
                {
                    _inventoryWeight = newInventoryWeight;
                    return true;
                }
            }

            return false;

            static bool IsValidSlot(eInventorySlot slot)
            {
                return slot is
                    (>= eInventorySlot.FirstBackpack and <= eInventorySlot.LastBackpack) or
                    (>= eInventorySlot.MinEquipable and <= eInventorySlot.MaxEquipable);
            }
        }

        #endregion

        #region Dyes

        protected virtual bool DyeItem(DbInventoryItem dye, DbInventoryItem objectToDye)
        {
            bool canApply = false;
            //TODO should not be tested via model

            int itemObjType = objectToDye.Object_Type;
            int itemItemType = objectToDye.Item_Type;

            switch (dye.Model)
            {
                case 229: //Dyes
                    if (itemObjType == 32) //Cloth
                    {
                        canApply = true;
                    }
                    if (itemObjType == 41 && itemItemType == 26) // magical cloaks
                    {
                        canApply = true;
                    }
                    if (itemObjType == 41 && itemItemType == 8) // horse barding
                    {
                        canApply = true;
                    }

                    break;
                case 494: //Dye pack
                    if (itemObjType == 33) //Leather
                    {
                        canApply = true;
                    }
                    break;
                case 495: //Dye pack
                    if ((itemObjType == 42) // Shield
                        || (itemObjType == 34) // Studded
                        || (itemObjType == 35) // Chain
                        || (itemObjType == 36) // Plate
                        || (itemObjType == 37) // Reinforced
                        || (itemObjType == 38) // Scale
                        || (itemObjType == 45) // Instrument
                        || ((itemObjType == 41) && (itemItemType == 7))) // horse saddle
                    {
                        canApply = true;
                    }
                    break;
                case 538: //Dye pot
                    if (itemObjType >= 1 && itemObjType <= 26)
                    {
                        canApply = true;
                    }
                    break;
            }

            if (canApply)
            {
                objectToDye.Color = dye.Color;
                objectToDye.Emblem = 0;
                RemoveCountFromStack(dye, 1);
                InventoryLogging.LogInventoryAction(m_player, "(dye)", eInventoryActionType.Other, dye.Template);
            }

            return canApply;
        }

        #endregion

        #region UpdateChangedSlots

        /// <summary>
        /// Updates changed slots, inventory is already locked.
        /// Inventory must be locked before invoking this method.
        /// </summary>
        protected override void UpdateChangedSlots()
        {
            lock (Lock)
            {
                m_player.Out.SendInventorySlotsUpdate(m_changedSlots);
            }

            UpdateInventoryWeight();
            m_player.UpdateEncumbrance();
            base.UpdateChangedSlots();
        }

        #endregion


        //[BT] FOR PATTERNS VISUALIZATION
        public override List<DbInventoryItem> VisibleItems
        {
            get
            {
                var items = new List<DbInventoryItem>(VisibleSlots.Count);

                lock (Lock)
                {
                    foreach (eInventorySlot slot in VisibleSlots)
                    {
                        DbInventoryItem item = GetVisualItem(slot);
                        if (item != null)
                        {
                            items.Add(item);
                        }
                    }
                }

                return items;
            }
        }

        public override DbInventoryItem GetVisualItem(eInventorySlot updatedSlot)
        {
            if (m_player.TempProperties.GetProperty<PatternVisualOverride>($"visual_item_{(int)updatedSlot}") is PatternVisualOverride visualOverride
                && GetItem(updatedSlot) is DbInventoryItem item)
            {
                return new PatternVisualInventoryItem(item, visualOverride);
            }
            return GetItem(updatedSlot);
        }
    }
}
