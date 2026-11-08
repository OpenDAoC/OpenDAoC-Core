import { useCallback, useMemo, useState } from "react";
import type { InventoryItem } from "../auctionhouse";
import {
  cancelSalvage,
  delveItemFromInventory,
  destroyItem,
  dropItem,
  repairItem,
  salvageItems,
  selfCraftItem,
  sellItems,
  sortInventory,
  toggleItemLock,
  useItem,
} from "../api/inventory";
import { emitInventoryItemsDelved } from "../templatebuilder/inventoryImport";

/**
 * The old Inventory window's selection and its actions (sell, salvage, lock, drop, destroy, use, delve,
 * repair, self craft, compact), on the same API calls, for the Bags window. Locked items are left out of
 * every destructive or transfer action, as there.
 */
export function useSelectionActions(items: InventoryItem[], say: (message: string | null) => void) {
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [busy, setBusy] = useState<string | null>(null);
  const [salvagingIds, setSalvagingIds] = useState<string[]>([]);

  // Items that left the backpack (sold, moved, destroyed) drop out of the selection by themselves.
  const selectedItems = useMemo(
    () => items.filter((item) => selectedIds.includes(item.objectId)),
    [items, selectedIds],
  );
  const unlocked = useMemo(() => selectedItems.filter((item) => !item.isLocked), [selectedItems]);
  const unlockedIds = useMemo(() => unlocked.map((item) => item.objectId), [unlocked]);
  const salvageableIds = useMemo(
    () => unlocked.filter((item) => item.salvage).map((item) => item.objectId),
    [unlocked],
  );
  const sellValue = useMemo(() => unlocked.reduce((sum, item) => sum + (item.price || 0), 0), [unlocked]);

  const isSelected = useCallback((objectId: string) => selectedIds.includes(objectId), [selectedIds]);
  const toggle = useCallback((item: InventoryItem) => {
    setSelectedIds((previous) =>
      previous.includes(item.objectId)
        ? previous.filter((id) => id !== item.objectId)
        : [...previous, item.objectId],
    );
  }, []);
  const selectAll = useCallback(() => setSelectedIds(items.map((item) => item.objectId)), [items]);
  const clear = useCallback(() => setSelectedIds([]), []);

  const run = async (name: string, action: () => Promise<unknown>, clearAfter = true) => {
    if (busy) return;
    setBusy(name);
    try {
      const response: any = await action();
      if (response?.success === false && response.error) say(response.error);
      else if (clearAfter) setSelectedIds([]);
      return response;
    } finally {
      setBusy(null);
    }
  };

  const actions = {
    sell: () =>
      run("sell", async () => {
        const response = await sellItems(unlockedIds);
        if (response?.success === false) say(response.error || "Failed to sell items.");
        else if (response?.totalReceivedString) say(`Sold ${response.soldCount ?? unlockedIds.length} for ${response.totalReceivedString}.`);
        return response;
      }),
    salvage: () =>
      run("salvage", async () => {
        setSalvagingIds(salvageableIds);
        const response = await salvageItems(salvageableIds);
        if (Array.isArray(response?.objectIds)) setSalvagingIds(response.objectIds);
        return response;
      }),
    cancelSalvage: () =>
      run("salvage", async () => {
        await cancelSalvage();
        setSalvagingIds([]);
      }, false),
    // The server flips each one, so a mixed selection ends up inverted rather than uniformly locked.
    lock: () =>
      run("lock", async () => {
        const nowLocked = new Set(unlockedIds);
        await toggleItemLock(selectedIds);
        setSelectedIds((previous) => previous.filter((id) => !nowLocked.has(id)));
      }, false),
    drop: () => run("drop", () => dropItem(unlockedIds)),
    destroy: () => run("destroy", () => destroyItem(unlockedIds)),
    compact: () => run("compact", () => sortInventory()),
    use: (item: InventoryItem) => run("use", () => useItem(item.objectId)),
    repair: (item: InventoryItem) => run("repair", () => repairItem(item.objectId)),
    selfCraft: (item: InventoryItem) => run("selfCraft", () => selfCraftItem(item.objectId)),
    delve: (item: InventoryItem) =>
      run("delve", async () => {
        emitInventoryItemsDelved(selectedItems.length > 0 ? selectedItems : [item]);
        return delveItemFromInventory(item.objectId);
      }, false),
  };

  return {
    selectedIds,
    selectedItems,
    unlockedIds,
    salvageableIds,
    salvagingIds,
    sellValue,
    busy,
    isSelected,
    toggle,
    selectAll,
    clear,
    actions,
  };
}

export type SelectionActions = ReturnType<typeof useSelectionActions>;
