import { useEffect, useRef, useState } from "react";
import { InventoryItem } from "../btui/auctionhouse";
import { getVaultItems } from "../btui/api/inventory";
import { MessageType } from "../websockets/MessageType";
import { errorReportingService } from "../services/errorReportingService";
import { useListen } from "./useListen";
import {
  vaultSlotRangeForType,
  vaultTypeForSlot,
} from "../btui/inventory/vaults";

// The vault fetch tags items as vault items, but the live move-update payloads
// deliver the raw item without that flag. Anything stored in a vault cache is a
// vault item by definition, so normalize the flag on the way in to keep the
// [V] badge consistent regardless of how the item arrived.
const asVaultItem = (item: InventoryItem): InventoryItem =>
  item.isVaultItem ? item : { ...item, isVaultItem: true };

// Lazily loads vault contents one vault at a time and caches each vault for the
// session. Only the vault named by `activeType` is fetched, and only the first
// time it is opened; passing null (e.g. while the vault view is closed) fetches
// nothing. Live slot updates are applied to whichever loaded vault they belong
// to so the active view stays in sync after moves.
export function useVaultInventory(activeType: string | null) {
  const [itemsByType, setItemsByType] = useState<
    Record<string, InventoryItem[]>
  >({});
  const [loadingTypes, setLoadingTypes] = useState<Record<string, boolean>>({});
  const loadedRef = useRef<Set<string>>(new Set());

  const loadVault = async (type: string) => {
    if (!vaultSlotRangeForType(type)) {
      return;
    }
    setLoadingTypes((previous) => ({ ...previous, [type]: true }));
    try {
      const { items, error } = await getVaultItems(type);
      if (!error) {
        loadedRef.current.add(type);
        setItemsByType((previous) => ({
          ...previous,
          [type]: (items ?? []).map(asVaultItem),
        }));
      }
    } finally {
      setLoadingTypes((previous) => ({ ...previous, [type]: false }));
    }
  };

  // Fetch the active vault the first time it becomes active.
  useEffect(() => {
    if (
      activeType &&
      vaultSlotRangeForType(activeType) &&
      !loadedRef.current.has(activeType)
    ) {
      void loadVault(activeType);
    }
  }, [activeType]);

  // Apply live slot updates to whichever loaded vault they fall within.
  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message?.Type !== MessageType.PartialInventoryUpdate) {
      return;
    }
    const data = message.Data;
    if (!Array.isArray(data)) {
      return;
    }

    setItemsByType((previous) => {
      let changed = false;
      const next = { ...previous };
      data.forEach((slotData: any) => {
        try {
          const slotIndex = slotData.slot;
          const type = vaultTypeForSlot(slotIndex);
          if (!type || !loadedRef.current.has(type)) {
            return;
          }
          const newItem = slotData.item;
          const list = next[type] ? [...next[type]] : [];
          const existingIndex = list.findIndex((a) => a.slot === slotIndex);
          if (!newItem && existingIndex !== -1) {
            list.splice(existingIndex, 1);
            changed = true;
          } else if (newItem) {
            if (existingIndex !== -1) {
              list[existingIndex] = asVaultItem(newItem);
            } else {
              list.push(asVaultItem(newItem));
            }
            changed = true;
          }
          next[type] = list;
        } catch (e: any) {
          errorReportingService.reportReactError(e, {
            componentStack: "useVaultInventory",
          });
        }
      });
      return changed ? next : previous;
    });
  });

  // Account vaults also change from sources outside the player's own inventory
  // stream (in-game vault keeper, craft-order deliveries, other sessions). The
  // server pushes those via the AccountVaultUpdated SignalR method, surfaced
  // here as the "accountvaultupdated" event already tagged with the vault.
  useListen("accountvaultupdated", (wspayload: any) => {
    const data = wspayload.payload;
    const vaultType: string | undefined = data?.vaultType;
    const updates = data?.updates;
    if (!vaultType || !Array.isArray(updates)) {
      return;
    }
    // Nothing cached to patch yet — the next open will fetch fresh contents.
    if (!loadedRef.current.has(vaultType)) {
      return;
    }

    setItemsByType((previous) => {
      const list = previous[vaultType] ? [...previous[vaultType]] : [];
      let changed = false;
      updates.forEach((update: any) => {
        try {
          const slot = update?.slot;
          if (slot == null) {
            return;
          }
          const newItem = update?.item ?? null;
          const existingIndex = list.findIndex((a) => a.slot === slot);
          if (!newItem && existingIndex !== -1) {
            list.splice(existingIndex, 1);
            changed = true;
          } else if (newItem) {
            if (existingIndex !== -1) {
              list[existingIndex] = asVaultItem(newItem);
            } else {
              list.push(asVaultItem(newItem));
            }
            changed = true;
          }
        } catch (e: any) {
          errorReportingService.reportReactError(e, {
            componentStack: "useVaultInventory",
          });
        }
      });
      return changed ? { ...previous, [vaultType]: list } : previous;
    });
  });

  const refetchActiveVault = async () => {
    if (activeType) {
      loadedRef.current.delete(activeType);
      await loadVault(activeType);
    }
  };

  // Drop every cached vault (e.g. on character change) and reload the one that
  // is currently active so the open view refreshes immediately.
  const resetVaults = () => {
    loadedRef.current.clear();
    setItemsByType({});
    if (activeType && vaultSlotRangeForType(activeType)) {
      void loadVault(activeType);
    }
  };

  return {
    vaultItems: activeType ? (itemsByType[activeType] ?? []) : [],
    isVaultLoading: activeType ? !!loadingTypes[activeType] : false,
    refetchActiveVault,
    resetVaults,
  };
}
