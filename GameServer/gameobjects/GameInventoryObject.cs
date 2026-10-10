using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// Interface for a GameInventoryObject
    /// </summary>
    public interface IGameInventoryObject
    {
        eInventorySlot FirstClientSlot { get; }
        eInventorySlot LastClientSlot { get; }
        int FirstDbSlot { get; }
        int LastDbSlot { get; }
        string GetOwner(GamePlayer player);
        IEnumerable<DbInventoryItem> GetDbItems(GamePlayer player);
        Dictionary<int, DbInventoryItem> GetClientInventory(GamePlayer player);
        bool TryGetItem(GamePlayer player, int slot, out DbInventoryItem item);
        bool CanHandleMove(GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot);
        bool MoveItem(GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, ushort itemCount);
        bool OnAddItem(GamePlayer player, DbInventoryItem item, int previousSlot);
        bool OnRemoveItem(GamePlayer player, DbInventoryItem item, int previousSlot);
        bool OnMoveItem(GamePlayer player, DbInventoryItem firstItem, int previousFirstSlot, DbInventoryItem secondItem, int previousSecondSlot);
        void OnItemManipulationError(GamePlayer player);
        bool SetSellPrice(GamePlayer player, eInventorySlot clientSlot, uint sellPrice);
        bool SearchInventory(GamePlayer player, MarketSearch.SearchData searchData);
        void AddObserver(GamePlayer player);
        void RemoveObserver(GamePlayer player);
    }

    /// <summary>
    /// Extension class for GameInventoryObject.
    /// </summary>
    public static class GameInventoryObjectExtensions
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        public static bool CanHandleRequest(this IGameInventoryObject thisObject, eInventorySlot fromClientSlot, eInventorySlot toClientSlot)
        {
            return CanHandleSlot(thisObject, fromClientSlot) || CanHandleSlot(thisObject, toClientSlot);
        }

        public static bool CanHandleSlot(this IGameInventoryObject thisObject, eInventorySlot slot)
        {
            return slot >= thisObject.FirstClientSlot && slot <= thisObject.LastClientSlot;
        }

        public static Dictionary<int, DbInventoryItem> MoveItemInternal(this IGameInventoryObject thisObject, GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, ushort count)
        {
            // No thread synchronization is performed here.
            // The caller is expected to lock on relevant inventories, caches, etc.

            if (!GetItemInSlot(fromClientSlot, out DbInventoryItem fromItem))
            {
                SendUnsupportedActionMessage(player);
                return new() { {(int) fromClientSlot, null} };
            }

            GetItemInSlot(toClientSlot, out DbInventoryItem toItem);
            return MoveItemInner(fromItem, toItem);

            bool GetItemInSlot(eInventorySlot slot, out DbInventoryItem item)
            {
                if (IsHousingInventorySlot(slot))
                    return thisObject.TryGetItem(player, (int) slot, out item);
                else
                {
                    item = player.Inventory.GetItem(slot);
                    return item != null;
                }
            }

            Dictionary<int, DbInventoryItem> MoveItemInner(DbInventoryItem fromItem, DbInventoryItem toItem)
            {
                Dictionary<int, DbInventoryItem> updatedItems = new(2);

                bool stacking = toItem != null && toItem.IsStackable && fromItem.Count < toItem.MaxCount
                    && toItem.Count < toItem.MaxCount && toItem.Name.Equals(fromItem.Name);
                DbInventoryItem incoming = null;
                DbInventoryItem outgoing = null;
                int incomingCount = 0;
                if (IsHousingInventorySlot(fromClientSlot) && IsBackpackSlot(toClientSlot))
                {
                    incoming = fromItem;
                    incomingCount = stacking ? Math.Min(count == 0 ? fromItem.Count : Math.Min(count, fromItem.Count), toItem.MaxCount - toItem.Count)
                        : toItem != null || count == 0 ? fromItem.Count : Math.Min(count, fromItem.Count);
                    outgoing = toItem != null && !stacking ? toItem : null;
                }
                else if (IsBackpackSlot(fromClientSlot) && IsHousingInventorySlot(toClientSlot) && toItem != null && !stacking)
                {
                    incoming = toItem;
                    incomingCount = toItem.Count;
                    outgoing = fromItem;
                }

                // Reject before debiting the vault: AddItem/AddCountToStack may reject the carry cap.
                if (!KeepReforgeService.CanReceiveFrontierResourcesFromVault(player, incoming, incomingCount, outgoing))
                {
                    updatedItems[(int)fromClientSlot] = fromItem;
                    updatedItems[(int)toClientSlot] = toItem;
                    return updatedItems;
                }

                if (toItem == null)
                    MoveItemToEmptySlot(thisObject, player, fromClientSlot, toClientSlot, fromItem, count, updatedItems);
                else if (toItem.IsStackable && fromItem.Count < toItem.MaxCount && toItem.Count < toItem.MaxCount && toItem.Name.Equals(fromItem.Name))
                    StackItems(thisObject, player, fromClientSlot, toClientSlot, fromItem, toItem, count == 0 ? fromItem.Count : Math.Min(count, fromItem.Count), updatedItems);
                else
                    SwapItems(thisObject, player, fromClientSlot, toClientSlot, fromItem, toItem, updatedItems);

                if (updatedItems.Count == 0)
                {
                    GetItemInSlot(fromClientSlot, out DbInventoryItem currentFromItem);
                    GetItemInSlot(toClientSlot, out DbInventoryItem currentToItem);
                    updatedItems[(int) fromClientSlot] = currentFromItem;
                    updatedItems[(int) toClientSlot] = currentToItem;
                }

                return updatedItems;
            }
        }

        public static void NotifyObservers(GamePlayer player, Dictionary<string, GamePlayer> observers, IDictionary<int, DbInventoryItem> updatedItems)
        {
            if (updatedItems == null)
                return;

            Dictionary<int, DbInventoryItem> updatedItemsForObserver = updatedItems.Where(x => IsHousingInventorySlot((eInventorySlot) x.Key)).ToDictionary();
            bool playerFound = false;

            foreach (GamePlayer observer in observers.Values)
            {
                if (observer == player)
                {
                    observer.Client.Out.SendInventoryItemsUpdate(updatedItems, eInventoryWindowType.Update);
                    playerFound = true;
                }

                observer.Client.Out.SendInventoryItemsUpdate(updatedItemsForObserver, eInventoryWindowType.Update);
            }

            if (!playerFound)
                player.Client.Out.SendInventoryItemsUpdate(updatedItems, eInventoryWindowType.Update);
        }

        private static void MoveItemToEmptySlot(this IGameInventoryObject thisObject, GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, DbInventoryItem fromItem, ushort count, Dictionary<int, DbInventoryItem> updatedItems)
        {
            if (count == 0)
            {
                MoveWholeStack();
                return;
            }

            int fromItemCount = Math.Max(0, fromItem.Count - count);

            if (fromItemCount == 0)
            {
                MoveWholeStack();
                return;
            }

            SplitStack();

            void MoveWholeStack()
            {
                if (IsCharacterInventorySlot(fromClientSlot))
                {
                    if (IsHousingInventorySlot(toClientSlot))
                    {
                        if (!MoveWholeStackFromCharacterInventoryToHousingInventory())
                            return;
                    }
                    else
                    {
                        SendUnsupportedActionMessage(player);
                        return;
                    }
                }
                else if (IsHousingInventorySlot(fromClientSlot))
                {
                    if (IsHousingInventorySlot(toClientSlot))
                    {
                       if (!MoveWholeStackFromHousingInventoryToHousingInventory())
                            return;
                    }
                    else if (IsCharacterInventorySlot(toClientSlot))
                    {
                        if (!MoveWholeStackFromHousingInventoryToCharacterInventory())
                            return;
                    }
                    else
                    {
                        SendUnsupportedActionMessage(player);
                        return;
                    }
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }

                updatedItems.Add((int) fromClientSlot, null);
                updatedItems.Add((int) toClientSlot, fromItem);

                bool MoveWholeStackFromCharacterInventoryToHousingInventory()
                {
                    if (!player.Inventory.CheckItemsBeforeMovingFromOrToExternalInventory(fromItem, null, toClientSlot, fromClientSlot, count))
                        return false;

                    if (!player.Inventory.RemoveItemWithoutDbDeletion(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(MoveWholeStackFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, null, count);
                        return false;
                    }

                    player.Inventory.OnItemMove(fromItem, null, fromClientSlot, toClientSlot);
                    fromItem.SlotPosition = toClientSlot - thisObject.FirstClientSlot + thisObject.FirstDbSlot;
                    fromItem.OwnerID = thisObject.GetOwner(player);

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(MoveWholeStackFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, null, count);
                        return false;
                    }

                    thisObject.OnAddItem(player, fromItem, (int) fromClientSlot);
                    player.Inventory.SaveIntoDatabase(player.InternalID);
                    return true;
                }

                bool MoveWholeStackFromHousingInventoryToHousingInventory()
                {
                    int previousSlot = fromItem.SlotPosition;
                    fromItem.SlotPosition = toClientSlot - thisObject.FirstClientSlot + thisObject.FirstDbSlot;
                    fromItem.OwnerID = thisObject.GetOwner(player);

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(MoveWholeStackFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, null, count);
                        return false;
                    }

                    thisObject.OnMoveItem(player, fromItem, previousSlot, null, fromItem.SlotPosition);
                    return true;
                }

                bool MoveWholeStackFromHousingInventoryToCharacterInventory()
                {
                    if (!player.Inventory.CheckItemsBeforeMovingFromOrToExternalInventory(fromItem, null, fromClientSlot, toClientSlot, count))
                        return false;

                    int previousSlot = fromItem.SlotPosition;

                    if (!player.Inventory.AddItemWithoutDbAddition(toClientSlot, fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(MoveWholeStackFromHousingInventoryToCharacterInventory), fromClientSlot, toClientSlot, fromItem, null, count);
                        return false;
                    }

                    thisObject.OnRemoveItem(player, fromItem, previousSlot);
                    player.Inventory.OnItemMove(fromItem, null, fromClientSlot, toClientSlot);
                    player.Inventory.SaveIntoDatabase(player.InternalID);
                    return true;
                }
            }

            void SplitStack()
            {
                DbInventoryItem toItem = (DbInventoryItem) fromItem.Clone();
                toItem.Count = count;
                toItem.AllowAdd = fromItem.Template.AllowAdd;

                if (IsBackpackSlot(fromClientSlot))
                {
                    if (IsHousingInventorySlot(toClientSlot))
                    {
                        if (!SplitStackFromCharacterInventoryToHousingInventory())
                            return;
                    }
                    else
                    {
                        SendUnsupportedActionMessage(player);
                        return;
                    }
                }
                else if (IsHousingInventorySlot(fromClientSlot))
                {
                    if (IsHousingInventorySlot(toClientSlot))
                    {
                        if (!SplitStackFromHousingInventoryToHousingInventory())
                            return;
                    }
                    else if (IsBackpackSlot(toClientSlot))
                    {
                        if (!SplitStackFromHousingInventoryToCharacterInventory())
                            return;
                    }
                    else
                    {
                        SendUnsupportedActionMessage(player);
                        return;
                    }
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }

                updatedItems.Add((int) fromClientSlot, fromItem);
                updatedItems.Add((int) toClientSlot, toItem);

                bool SplitStackFromCharacterInventoryToHousingInventory()
                {
                    if (!player.Inventory.RemoveCountFromStack(fromItem, count))
                    {
                        thisObject.OnSaveError(player, nameof(SplitStackFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, count);
                        return false;
                    }

                    toItem.SlotPosition = toClientSlot - thisObject.FirstClientSlot + thisObject.FirstDbSlot;
                    toItem.OwnerID = thisObject.GetOwner(player);

                    if (!SaveItem(toItem))
                    {
                        thisObject.OnSaveError(player, nameof(SplitStackFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, count);
                        return false;
                    }

                    thisObject.OnAddItem(player, toItem, fromItem.SlotPosition);
                    player.Inventory.SaveIntoDatabase(player.InternalID);
                    return true;
                }

                bool SplitStackFromHousingInventoryToHousingInventory()
                {
                    fromItem.Count -= count;

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(SplitStackFromHousingInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, count);
                        return false;
                    }

                    toItem.SlotPosition = toClientSlot - thisObject.FirstClientSlot + thisObject.FirstDbSlot;
                    toItem.OwnerID = thisObject.GetOwner(player);

                    if (!SaveItem(toItem))
                    {
                        thisObject.OnSaveError(player, nameof(SplitStackFromHousingInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, count);
                        return false;
                    }

                    thisObject.OnAddItem(player, toItem, fromItem.SlotPosition);
                    return true;
                }

                bool SplitStackFromHousingInventoryToCharacterInventory()
                {
                    fromItem.Count -= count;

                    if (!SaveItem(fromItem) || !player.Inventory.AddItem(toClientSlot, toItem))
                    {
                        thisObject.OnSaveError(player, nameof(SplitStackFromHousingInventoryToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, count);
                        return false;
                    }

                    player.Inventory.SaveIntoDatabase(player.InternalID);
                    return true;
                }
            }
        }

        private static void StackItems(this IGameInventoryObject thisObject, GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, DbInventoryItem fromItem, DbInventoryItem toItem, int requestedCount, Dictionary<int, DbInventoryItem> updatedItems)
        {
            // Assumes that neither stacks are full. If that's the case, `SwapItems` should have been called instead.
            int count = Math.Min(requestedCount, toItem.MaxCount - toItem.Count);

            if (IsBackpackSlot(fromClientSlot))
            {
                if (IsHousingInventorySlot(toClientSlot))
                {
                    if (!StackItemsFromCharacterInventoryToHousingInventory())
                        return;
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }
            }
            else if (IsHousingInventorySlot(fromClientSlot))
            {
                if (IsHousingInventorySlot(toClientSlot))
                {
                    if (!StackItemsFromHousingInventoryToHousingInventory())
                        return;
                }
                else if (IsBackpackSlot(toClientSlot))
                {
                    if (!StackItemsFromHousingInventoryToCharacterInventory())
                        return;
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }
            }
            else
            {
                SendUnsupportedActionMessage(player);
                return;
            }

            updatedItems.Add((int) fromClientSlot, fromItem);
            updatedItems.Add((int) toClientSlot, toItem);

            bool StackItemsFromCharacterInventoryToHousingInventory()
            {
                if (fromItem.Count - count <= 0)
                {
                    if (!player.Inventory.RemoveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                        return false;
                    }

                    fromItem = null;
                }
                else if (!player.Inventory.RemoveCountFromStack(fromItem, count))
                {
                    thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                toItem.Count += count;

                if (!SaveItem(toItem))
                {
                    thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                player.Inventory.SaveIntoDatabase(player.InternalID);
                return true;
            }

            bool StackItemsFromHousingInventoryToHousingInventory()
            {
                if (fromItem.Count - count <= 0)
                {
                    fromItem.Count = 0;

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                        return false;
                    }

                    thisObject.OnRemoveItem(player, fromItem, fromItem.SlotPosition);
                    fromItem = null;
                }
                else
                {
                    fromItem.Count -= count;

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                        return false;
                    }
                }

                toItem.Count += count;

                if (!SaveItem(toItem))
                {
                    thisObject.OnSaveError(player, nameof(StackItemsFromCharacterInventoryToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                return true;
            }

            bool StackItemsFromHousingInventoryToCharacterInventory()
            {
                if (fromItem.Count - count <= 0)
                {
                    fromItem.Count = 0;

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(StackItemsFromHousingInventoryToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                        return false;
                    }

                    thisObject.OnRemoveItem(player, fromItem, fromItem.SlotPosition);
                    fromItem = null;
                }
                else
                {
                    fromItem.Count -= count;

                    if (!SaveItem(fromItem))
                    {
                        thisObject.OnSaveError(player, nameof(StackItemsFromHousingInventoryToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                        return false;
                    }
                }

                if (!player.Inventory.AddCountToStack(toItem, count))
                {
                    thisObject.OnSaveError(player, nameof(StackItemsFromHousingInventoryToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                player.Inventory.SaveIntoDatabase(player.InternalID);
                return true;
            }
        }

        private static void SwapItems(this IGameInventoryObject thisObject, GamePlayer player, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, DbInventoryItem fromItem, DbInventoryItem toItem, Dictionary<int, DbInventoryItem> updatedItems)
        {
            if (IsCharacterInventorySlot(fromClientSlot))
            {
                if (IsHousingInventorySlot(toClientSlot))
                {
                    // From backpack to housing inventory.
                    if (!SwapItemsFromOrToCharacterInventory(toClientSlot, fromClientSlot, toItem, fromItem))
                        return;
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }
            }
            else if (IsHousingInventorySlot(fromClientSlot))
            {
                if (IsCharacterInventorySlot(toClientSlot))
                {
                    // From housing inventory to backpack.
                    if (!SwapItemsFromOrToCharacterInventory(fromClientSlot, toClientSlot, fromItem, toItem))
                        return;
                }
                else if (IsHousingInventorySlot(toClientSlot))
                {
                    if (!SwapItemsFromAndToHousingInventory())
                        return;
                }
                else
                {
                    SendUnsupportedActionMessage(player);
                    return;
                }
            }
            else
            {
                SendUnsupportedActionMessage(player);
                return;
            }

            updatedItems.Add((int) toClientSlot, fromItem);
            updatedItems.Add((int) fromClientSlot, toItem);

            bool SwapItemsFromOrToCharacterInventory(eInventorySlot vaultSlot, eInventorySlot characterInventorySlot, DbInventoryItem vaultItem, DbInventoryItem characterInventoryItem)
            {
                if (!player.Inventory.CheckItemsBeforeMovingFromOrToExternalInventory(vaultItem, characterInventoryItem, vaultSlot, characterInventorySlot, 0))
                    return false;

                if (!player.Inventory.RemoveItemWithoutDbDeletion(characterInventoryItem))
                {
                    thisObject.OnSaveError(player, nameof(SwapItemsFromOrToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                int characterInventoryItemPreviousSlotPosition = characterInventoryItem.SlotPosition;
                characterInventoryItem.SlotPosition = vaultItem.SlotPosition;
                characterInventoryItem.OwnerID = thisObject.GetOwner(player);

                if (!SaveItem(characterInventoryItem))
                {
                    thisObject.OnSaveError(player, nameof(SwapItemsFromOrToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                int previousSlot = vaultItem.SlotPosition;

                if (!player.Inventory.AddItemWithoutDbAddition(characterInventorySlot, vaultItem) || !SaveItem(vaultItem))
                {
                    thisObject.OnSaveError(player, nameof(SwapItemsFromOrToCharacterInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                thisObject.OnMoveItem(player, characterInventoryItem, characterInventoryItemPreviousSlotPosition, vaultItem, previousSlot);
                player.Inventory.OnItemMove(fromItem, toItem, fromClientSlot, toClientSlot);
                player.Inventory.SaveIntoDatabase(player.InternalID);
                return true;
            }

            bool SwapItemsFromAndToHousingInventory()
            {
                (toItem.SlotPosition, fromItem.SlotPosition) = (fromItem.SlotPosition, toItem.SlotPosition);

                if (!SaveItem(fromItem) || !SaveItem(toItem))
                {
                    thisObject.OnSaveError(player, nameof(SwapItemsFromAndToHousingInventory), fromClientSlot, toClientSlot, fromItem, toItem, 0);
                    return false;
                }

                thisObject.OnMoveItem(player, fromItem, toItem.SlotPosition, toItem, fromItem.SlotPosition);
                return true;
            }
        }

        public static bool SaveItem(DbInventoryItem item)
        {
            // Failsafe in case count wasn't properly tracked.
            // We might also be able to ignore `IsStackable`, but I'm not sure non stackable items always have a non 0 count.
            if (item.IsStackable && item.Count == 0)
                return DeleteItem(item);

            bool result = item.IsPersisted ? GameServer.Database.SaveObject(item) : GameServer.Database.AddObject(item);

            if (!result)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Couldn't save or add an item with {nameof(DataObject.IsPersisted)}={item.IsPersisted}. Attempting to call the other method instead.");

                result = item.IsPersisted ? GameServer.Database.AddObject(item) : GameServer.Database.SaveObject(item);
            }

            return result;
        }

        public static bool DeleteItem(DbInventoryItem item)
        {
            return GameServer.Database.DeleteObject(item);
        }

        public static bool IsHousingInventorySlot(eInventorySlot slot)
        {
            return slot is >= eInventorySlot.HousingInventory_First and <= eInventorySlot.HousingInventory_Last;
        }

        public static bool IsBackpackSlot(eInventorySlot slot)
        {
            return slot is >= eInventorySlot.FirstBackpack and <= eInventorySlot.LastBackpack;
        }

        public static bool IsEquipmentSlot(eInventorySlot slot)
        {
            return slot is >= eInventorySlot.MinEquipable and <= eInventorySlot.MaxEquipable;
        }

        public static bool IsCharacterVaultSlot(eInventorySlot slot)
        {
            return slot is >= eInventorySlot.FirstVault and <= eInventorySlot.LastVault;
        }

        public static bool IsCharacterInventorySlot(eInventorySlot slot)
        {
            return IsBackpackSlot(slot) || IsEquipmentSlot(slot);
        }

        private static void OnSaveError(this IGameInventoryObject thisObject, GamePlayer player, string method, eInventorySlot fromClientSlot, eInventorySlot toClientSlot, DbInventoryItem fromItem, DbInventoryItem toItem, ushort count)
        {
            thisObject.OnItemManipulationError(player);
            player.Out.SendMessage($"Error while moving an item in '{method}':", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"- [{fromItem?.Name}] [{fromClientSlot}] ({count})", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"- [{toItem?.Name}] [{toClientSlot}]", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            player.Out.SendMessage($"The item may be lost or temporarily invisible.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        private static void SendUnsupportedActionMessage(GamePlayer player)
        {
            player.Out.SendMessage("This action isn't currently supported. Try a different source or destination slot.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }
}
