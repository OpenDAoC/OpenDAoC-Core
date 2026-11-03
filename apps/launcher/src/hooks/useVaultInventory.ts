import { useEffect, useRef, useState } from "react";
import { InventoryItem } from "../btui/auctionhouse";
import {
  getVaultItems,
  getTargetedHouseVault,
  getAllHouseVaults,
  getTargetedConsignmentMerchant,
  getAllConsignmentMerchants,
} from "../btui/api/inventory";
import { MessageType } from "../websockets/MessageType";
import { errorReportingService } from "../services/errorReportingService";
import { useListen } from "./useListen";
import { useInventoryResync } from "./useInventoryResync";
import {
  consignmentContainerKey,
  houseVaultContainerKey,
  vaultContainerKey,
} from "../services/inventoryRevisions";
import {
  VAULT_TABS,
  vaultSlotRangeForType,
  vaultTypeForSlot,
} from "../btui/inventory/vaults";

// Fixed-range vaults included in the cross-container search. House vaults come
// from the separate bulk fetch and consignment has no slot range yet.
const SEARCH_VAULT_TYPES = VAULT_TABS.filter((tab) => tab.slotRange).map(
  (tab) => tab.type,
);

// The vault fetch tags items as vault items, but the live move-update payloads
// deliver the raw item without that flag. Anything stored in a vault cache is a
// vault item by definition, so normalize the flag on the way in to keep the
// [V] badge consistent regardless of how the item arrived.
const asVaultItem = (item: InventoryItem): InventoryItem =>
  item.isVaultItem ? item : { ...item, isVaultItem: true };

// Apply a partial slot update to a copy of an items array: set the item at each
// slot, or remove it when the item is null. Returns the new array, or null when
// nothing actually changed.
const applySlotUpdates = (
  items: InventoryItem[],
  updates: any[],
): InventoryItem[] | null => {
  const list = [...items];
  let changed = false;
  for (const update of updates) {
    const slot = update?.slot;
    if (slot == null) {
      continue;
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
  }
  return changed ? list : null;
};

// House vaults are addressed as a targeted single vault (the one the player is
// standing at and targeting in-game), not by a fixed slot range like personal /
// account vaults. Slots run 1000-1799 and each 100-slot block is one vault.
const HOUSE_TYPE = "house";
const HOUSE_SLOT_BASE = 1000;
const HOUSE_SLOTS_PER_VAULT = 100;

const houseSlotRange = (vaultIndex: number) => {
  const first = HOUSE_SLOT_BASE + vaultIndex * HOUSE_SLOTS_PER_VAULT;
  return { first, last: first + HOUSE_SLOTS_PER_VAULT - 1 };
};

interface HouseVaultState {
  houseNumber: number;
  vaultIndex: number;
  items: InventoryItem[];
}

// Consignment merchants are also targeted in-game, one per house (keyed by
// houseNumber), backed by a fixed slot range (2000-2099). Items are market
// listings (they carry sellPrice / secondsSinceList).
const CONSIGNMENT_TYPE = "consignment";
const CONSIGNMENT_SLOT_RANGE = { first: 2000, last: 2099 };

interface ConsignmentMerchantState {
  houseNumber: number;
  // Total money the merchant currently holds from sales, in copper.
  money: number;
  items: InventoryItem[];
}

// Lazily loads vault contents and caches each vault for the session. Only the
// vault named by `activeType` is fetched, and only the first time it is opened
// (passing null — e.g. while the vault view is closed — fetches nothing). The
// house vault is special: it is the vault the player is currently targeting, so
// it is refetched every time the tab is activated and carries a "must target"
// error when no vault is targeted. Live slot updates are applied to whichever
// loaded vault they belong to so the active view stays in sync after moves.
export function useVaultInventory(activeType: string | null) {
  const [itemsByType, setItemsByType] = useState<
    Record<string, InventoryItem[]>
  >({});
  const [loadingTypes, setLoadingTypes] = useState<Record<string, boolean>>({});
  const loadedRef = useRef<Set<string>>(new Set());

  const [houseVault, setHouseVault] = useState<HouseVaultState | null>(null);
  const [houseError, setHouseError] = useState<string | null>(null);
  // The full personal + guild house vault set, fetched once for the future
  // client-side search. Not surfaced in the vault UI yet.
  const [allHouseVaults, setAllHouseVaults] = useState<unknown[] | null>(null);
  const bulkHouseFetchedRef = useRef(false);

  const [consignmentMerchant, setConsignmentMerchant] =
    useState<ConsignmentMerchantState | null>(null);
  const [consignmentError, setConsignmentError] = useState<string | null>(null);
  // The full set of manageable consignment merchants, fetched once for search.
  const [allConsignmentMerchants, setAllConsignmentMerchants] = useState<
    unknown[] | null
  >(null);
  const bulkConsignmentFetchedRef = useRef(false);

  // Keep the bulk search snapshot (allHouseVaults) in step with the targeted
  // house vault, replacing the matching entry's items (or adding it if the bulk
  // fetch never included it). Search reads this cache, so without it a move into
  // the currently-open house vault wouldn't show up in search results.
  const syncHouseVaultToSearchCache = (
    houseNumber: number,
    vaultIndex: number,
    items: InventoryItem[],
  ) => {
    setAllHouseVaults((previous) => {
      if (!previous) {
        return previous;
      }
      const list = previous as any[];
      const index = list.findIndex(
        (vault) =>
          vault?.houseNumber === houseNumber &&
          vault?.vaultIndex === vaultIndex,
      );
      if (index === -1) {
        return [...list, { houseNumber, vaultIndex, items }];
      }
      const next = [...list];
      next[index] = { ...next[index], items };
      return next;
    });
  };

  // Keep the bulk consignment search snapshot in step with the targeted merchant
  // (one per house, so keyed by houseNumber alone).
  const syncConsignmentToSearchCache = (
    houseNumber: number,
    items: InventoryItem[],
  ) => {
    setAllConsignmentMerchants((previous) => {
      if (!previous) {
        return previous;
      }
      const list = previous as any[];
      const index = list.findIndex((cm) => cm?.houseNumber === houseNumber);
      if (index === -1) {
        return [...list, { houseNumber, items }];
      }
      const next = [...list];
      next[index] = { ...next[index], items };
      return next;
    });
  };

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

  const loadHouseVault = async () => {
    setLoadingTypes((previous) => ({ ...previous, [HOUSE_TYPE]: true }));
    try {
      const response = await getTargetedHouseVault();
      if (response?.success) {
        const items = (response.items ?? []).map(asVaultItem);
        setHouseVault({
          houseNumber: response.houseNumber,
          vaultIndex: response.vaultIndex,
          items,
        });
        setHouseError(null);
        syncHouseVaultToSearchCache(
          response.houseNumber,
          response.vaultIndex,
          items,
        );
      } else {
        setHouseVault(null);
        setHouseError(
          response?.error ??
            "You must target a house vault that you have permission to view.",
        );
      }
    } finally {
      setLoadingTypes((previous) => ({ ...previous, [HOUSE_TYPE]: false }));
    }
  };

  const loadConsignmentMerchant = async () => {
    setLoadingTypes((previous) => ({ ...previous, [CONSIGNMENT_TYPE]: true }));
    try {
      const response = await getTargetedConsignmentMerchant();
      if (response?.success) {
        const items = (response.items ?? []).map(asVaultItem);
        setConsignmentMerchant({
          houseNumber: response.houseNumber,
          money: response.money ?? 0,
          items,
        });
        setConsignmentError(null);
        syncConsignmentToSearchCache(response.houseNumber, items);
      } else {
        setConsignmentMerchant(null);
        setConsignmentError(
          response?.error ??
            "You must target a consignment merchant you can manage.",
        );
      }
    } finally {
      setLoadingTypes((previous) => ({
        ...previous,
        [CONSIGNMENT_TYPE]: false,
      }));
    }
  };

  // Fetch the full house-vault set once, for the future search index.
  useEffect(() => {
    if (bulkHouseFetchedRef.current) {
      return;
    }
    bulkHouseFetchedRef.current = true;
    void getAllHouseVaults()
      .then((response) => {
        if (response?.success) {
          setAllHouseVaults(response.vaults ?? []);
        }
      })
      .catch(() => {});
  }, []);

  // Fetch the full consignment-merchant set once, for the search index.
  useEffect(() => {
    if (bulkConsignmentFetchedRef.current) {
      return;
    }
    bulkConsignmentFetchedRef.current = true;
    void getAllConsignmentMerchants()
      .then((response) => {
        if (response?.success) {
          setAllConsignmentMerchants(response.merchants ?? []);
        }
      })
      .catch(() => {});
  }, []);

  // Load the active vault when it becomes active. Fixed-range vaults are fetched
  // once and cached; the targeted house vault is refetched every activation
  // since in-game moves don't push updates to the web panel.
  useEffect(() => {
    if (!activeType) {
      return;
    }
    if (activeType === HOUSE_TYPE) {
      void loadHouseVault();
      return;
    }
    if (activeType === CONSIGNMENT_TYPE) {
      void loadConsignmentMerchant();
      return;
    }
    if (
      vaultSlotRangeForType(activeType) &&
      !loadedRef.current.has(activeType)
    ) {
      void loadVault(activeType);
    }
  }, [activeType]);

  // Apply live slot updates to whichever loaded fixed-range vault they fall
  // within (house slots are excluded here and handled via HouseVaultUpdated).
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

  // Live updates for the targeted house vault. Slots (1000-1799) repeat across
  // houses, so both houseNumber and vaultIndex must match the loaded vault.
  useListen("housevaultupdated", (wspayload: any) => {
    const data = wspayload.payload;
    const houseNumber = data?.houseNumber;
    const vaultIndex = data?.vaultIndex;
    const updates = data?.updates;
    if (houseNumber == null || vaultIndex == null || !Array.isArray(updates)) {
      return;
    }

    // Patch the targeted-vault view when it's the same vault…
    setHouseVault((previous) => {
      if (
        !previous ||
        previous.houseNumber !== houseNumber ||
        previous.vaultIndex !== vaultIndex
      ) {
        return previous;
      }
      const next = applySlotUpdates(previous.items, updates);
      return next ? { ...previous, items: next } : previous;
    });

    // …and the bulk search snapshot's entry for this vault, so search stays in
    // sync even when this vault isn't the one currently open.
    setAllHouseVaults((previous) => {
      if (!previous) {
        return previous;
      }
      const list = previous as any[];
      const index = list.findIndex(
        (vault) =>
          vault?.houseNumber === houseNumber &&
          vault?.vaultIndex === vaultIndex,
      );
      if (index === -1) {
        return previous;
      }
      const next = applySlotUpdates(
        (list[index]?.items ?? []) as InventoryItem[],
        updates,
      );
      if (!next) {
        return previous;
      }
      const copy = [...list];
      copy[index] = { ...copy[index], items: next };
      return copy;
    });
  });

  // The server signals (identity-only) when the player targets a different
  // house vault. Only refetch when the house vault is the active view — since
  // activeType is "house" only while the window is open, vault mode is on, and
  // the House tab is selected, that single check covers all three conditions.
  useListen("housevaultselected", () => {
    if (activeType === HOUSE_TYPE) {
      void loadHouseVault();
    }
  });

  // Live updates for the targeted consignment merchant (one per house), routed
  // by houseNumber. Fires on sales, price changes, and owner listing moves.
  useListen("consignmentmerchantupdated", (wspayload: any) => {
    const data = wspayload.payload;
    const houseNumber = data?.houseNumber;
    const updates = data?.updates;
    if (houseNumber == null || !Array.isArray(updates)) {
      return;
    }

    setConsignmentMerchant((previous) => {
      if (!previous || previous.houseNumber !== houseNumber) {
        return previous;
      }
      const nextItems = applySlotUpdates(previous.items, updates);
      // Sales and withdrawals change the till balance; the update may carry a
      // fresh money total alongside the slot changes.
      const nextMoney = data?.money;
      const moneyChanged = nextMoney != null && nextMoney !== previous.money;
      if (!nextItems && !moneyChanged) {
        return previous;
      }
      return {
        ...previous,
        ...(nextItems ? { items: nextItems } : {}),
        ...(moneyChanged ? { money: nextMoney } : {}),
      };
    });

    setAllConsignmentMerchants((previous) => {
      if (!previous) {
        return previous;
      }
      const list = previous as any[];
      const index = list.findIndex((cm) => cm?.houseNumber === houseNumber);
      if (index === -1) {
        return previous;
      }
      const next = applySlotUpdates(
        (list[index]?.items ?? []) as InventoryItem[],
        updates,
      );
      if (!next) {
        return previous;
      }
      const copy = [...list];
      copy[index] = { ...copy[index], items: next };
      return copy;
    });
  });

  // The server signals (identity-only) when the player targets a manageable
  // consignment merchant; refetch when it's the active view.
  useListen("consignmentmerchantselected", () => {
    if (activeType === CONSIGNMENT_TYPE) {
      void loadConsignmentMerchant();
    }
  });

  // A container this hook caches has to be re-anchored: a push was missed, the
  // hub reconnected, or the server asked for a full refresh. Only the cached
  // containers refetch — anything not loaded is fetched fresh on its next open.
  useInventoryResync((container) => {
    for (const type of loadedRef.current) {
      // "personal" resolves to the character container, which is also what a
      // missed backpack push reports.
      if (vaultContainerKey(type) === container) {
        void loadVault(type);
      }
    }

    if (
      houseVault &&
      container ===
        houseVaultContainerKey(houseVault.houseNumber, houseVault.vaultIndex)
    ) {
      void loadHouseVault();
    }

    if (
      consignmentMerchant &&
      container === consignmentContainerKey(consignmentMerchant.houseNumber)
    ) {
      void loadConsignmentMerchant();
    }
  });

  const refetchActiveVault = async () => {
    if (activeType === HOUSE_TYPE) {
      await loadHouseVault();
      return;
    }
    if (activeType === CONSIGNMENT_TYPE) {
      await loadConsignmentMerchant();
      return;
    }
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
    setHouseVault(null);
    setHouseError(null);
    setConsignmentMerchant(null);
    setConsignmentError(null);
    if (activeType === HOUSE_TYPE) {
      void loadHouseVault();
    } else if (activeType === CONSIGNMENT_TYPE) {
      void loadConsignmentMerchant();
    } else if (activeType && vaultSlotRangeForType(activeType)) {
      void loadVault(activeType);
    }
  };

  // Ensure the fixed-range vaults are loaded so the search can read them from
  // the cache. Called when the search popup opens; each vault loads at most once
  // and then stays fresh via the live-update handlers above.
  const loadSearchVaults = () => {
    for (const type of SEARCH_VAULT_TYPES) {
      if (!loadedRef.current.has(type)) {
        void loadVault(type);
      }
    }
  };

  const searchVaultsLoading = SEARCH_VAULT_TYPES.some(
    (type) => loadingTypes[type],
  );

  const isHouse = activeType === HOUSE_TYPE;
  const isConsignment = activeType === CONSIGNMENT_TYPE;

  // Effective slot range of the active vault: static for personal / account,
  // derived from the targeted vault's index for house, fixed for a targeted
  // consignment merchant, null when nothing is loaded (e.g. not targeting, or
  // an unsupported vault).
  const activeSlotRange = isHouse
    ? houseVault
      ? houseSlotRange(houseVault.vaultIndex)
      : null
    : isConsignment
      ? consignmentMerchant
        ? CONSIGNMENT_SLOT_RANGE
        : null
      : vaultSlotRangeForType(activeType);

  const vaultItems = isHouse
    ? (houseVault?.items ?? [])
    : isConsignment
      ? (consignmentMerchant?.items ?? [])
      : activeType
        ? (itemsByType[activeType] ?? [])
        : [];

  return {
    vaultItems,
    isVaultLoading: activeType ? !!loadingTypes[activeType] : false,
    activeSlotRange,
    vaultError: isHouse ? houseError : isConsignment ? consignmentError : null,
    itemsByType,
    allHouseVaults,
    allConsignmentMerchants,
    consignmentMoney: consignmentMerchant?.money ?? 0,
    loadSearchVaults,
    searchVaultsLoading,
    refetchActiveVault,
    resetVaults,
  };
}
