import { httpGet, httpPost } from "../../http/http";
import { eActiveWeaponSlot, eCraftingSkill } from "../../util";
import { InventoryItem } from "../auctionhouse/types";
import { CraftQueueEntry } from "../utils/craftUtils";
import {
  CHARACTER_INVENTORY_CONTAINER,
  consignmentContainerKey,
  houseVaultContainerKey,
  noteInventoryFetch,
  vaultContainerKey,
} from "../../services/inventoryRevisions";

// Every inventory fetch returns the container's current revision, which is what
// the incremental pushes are measured against. Anchoring here rather than in
// each caller means a container is re-anchored however it was refetched.
export const getInventoryItems = async (includeVault: boolean = false) => {
  const url = includeVault ? `inventory?includeVault=true` : `inventory`;
  const data = await httpGet(url);
  console.log("[API Inv] getInventoryItems", data);
  noteInventoryFetch(CHARACTER_INVENTORY_CONTAINER, data?.revision);
  return data;
};

// Fetch a single vault's contents by its server-side type identifier
// (e.g. "personal", "account1"). Vaults are loaded on demand rather than
// bundled into the main inventory call, which keeps large account vaults off
// the wire until the player actually opens them.
export const getVaultItems = async (vaultType: string) => {
  const data = await httpGet(
    `inventory/vault?type=${encodeURIComponent(vaultType)}`,
  );
  // The personal vault is part of the character container, so this anchors the
  // same counter the backpack does.
  noteInventoryFetch(vaultContainerKey(vaultType), data?.revision);
  return data;
};

// The single house vault the player is currently targeting in-game. Returns
// { success, houseNumber, vaultIndex, items } on success, or
// { success: false, error } when the player isn't targeting a viewable vault.
export const getTargetedHouseVault = async () => {
  const data = await httpGet(`inventory/house-vault`);
  if (data?.success) {
    noteInventoryFetch(
      houseVaultContainerKey(data.houseNumber, data.vaultIndex),
      data?.revision,
    );
  }
  return data;
};

// Every personal + guild house vault the player can view on their current
// realm. Intended to be fetched once and searched client-side (search feature
// is not built yet), so this is not reflected in the vault UI.
export const getAllHouseVaults = async () => {
  const data = await httpGet(`inventory/house-vaults`);
  // Multi-container routes carry a revision inside each container.
  for (const vault of Array.isArray(data?.vaults) ? data.vaults : []) {
    if (vault?.houseNumber == null || vault?.vaultIndex == null) continue;
    noteInventoryFetch(
      houseVaultContainerKey(vault.houseNumber, vault.vaultIndex),
      vault?.revision,
    );
  }
  return data;
};

// The consignment merchant the player is currently targeting in-game. Returns
// { success, houseNumber, items } on success, or { success: false, error } when
// the player isn't targeting a consignment merchant they can manage.
export const getTargetedConsignmentMerchant = async () => {
  const data = await httpGet(`inventory/consignment-merchant`);
  if (data?.success && data?.houseNumber != null) {
    noteInventoryFetch(
      consignmentContainerKey(data.houseNumber),
      data?.revision,
    );
  }
  return data;
};

// Every consignment merchant the player can manage (one per house). Fetched
// once for the client-side search index.
export const getAllConsignmentMerchants = async () => {
  const data = await httpGet(`inventory/consignment-merchants`);
  for (const merchant of Array.isArray(data?.merchants) ? data.merchants : []) {
    if (merchant?.houseNumber == null) continue;
    noteInventoryFetch(
      consignmentContainerKey(merchant.houseNumber),
      merchant?.revision,
    );
  }
  return data;
};

// Set the same price on each listed consignment-merchant item. Returns
// { success, results: [{ objectId, success, error? }] }.
export const setConsignmentMerchantPrice = async (
  objectIds: string[],
  price: number,
) => {
  return await httpPost(`consignment-merchant/set-price`, {
    objectIds,
    price,
  });
};

// Move an inventory item into a consignment-merchant slot (2000-2099) and set
// its price.
export const addConsignmentMerchantItem = async (
  objectId: string,
  slot: number,
  price: number,
) => {
  return await httpPost(`consignment-merchant/add-item`, {
    objectId,
    slot,
    price,
  });
};

// Move a consignment-merchant item to another CM slot; price is unchanged.
export const moveConsignmentMerchantItem = async (
  objectId: string,
  slot: number,
) => {
  return await httpPost(`consignment-merchant/move-item`, {
    objectId,
    slot,
  });
};

// Take a consignment-merchant item back to the backpack (first empty slot when
// slot is omitted).
export const removeConsignmentMerchantItem = async (
  objectId: string,
  slot?: number,
) => {
  return await httpPost(`consignment-merchant/remove-item`, {
    objectId,
    ...(slot != null ? { slot } : {}),
  });
};

// Withdraw money from the targeted consignment merchant's till. `amount` is in
// copper and is capped server-side to what the merchant currently holds.
export const withdrawConsignmentMerchantMoney = async (amount: number) => {
  return await httpPost(`consignment-merchant/withdraw-money`, {
    amount,
  });
};

export interface SwitchWeaponSlotResponse {
  success: boolean;
  changed: boolean;
  error: string | null;
  activeWeaponSlot: number;
  activeWeaponSlotName: string;
}

// Draw a weapon set, the same switch the in-game weapon keys do. The slot goes
// over the wire as the stringified eActiveWeaponSlot ("0" / "1" / "2"). The
// switch also raises ActiveWeaponSlotUpdated like every other source of change,
// so the response is a confirmation rather than something to drive state from.
export const switchWeaponSlot = async (
  slot: eActiveWeaponSlot,
): Promise<SwitchWeaponSlotResponse> => {
  return await httpPost(`switch-weapon-slot`, { slot: String(slot) });
};

export type EquippedGearResponse = {
  items?: InventoryItem[];
  equippedItems?: InventoryItem[];
  itemsBySlot?: Record<string, InventoryItem | null>;
  equippedBySlot?: Record<string, InventoryItem | null>;
  error?: string;
};

export const getEquippedGear = async (): Promise<EquippedGearResponse> => {
  return await httpGet(`inventory/equipped`);
};

export function normalizeEquippedGearResponse(
  response: EquippedGearResponse | null | undefined,
): InventoryItem[] {
  if (!response) return [];

  const mappedEntries =
    response.equippedBySlot ?? response.itemsBySlot ?? undefined;
  if (mappedEntries) {
    const items: InventoryItem[] = [];
    for (const [slotKey, item] of Object.entries(mappedEntries)) {
      if (!item) continue;
      const slot =
        typeof item.slot === "number"
          ? item.slot
          : Number.parseInt(slotKey, 10);
      if (!Number.isFinite(slot)) continue;
      items.push({ ...item, slot } as InventoryItem);
    }
    return items;
  }

  const list = response.equippedItems ?? response.items ?? [];
  return list.filter(Boolean) as InventoryItem[];
}

export const buyIngredients = async (missingIngredients: Array<any>) => {
  return await httpPost(`merchant/buy-ingredients`, {
    ingredients: missingIngredients,
  });
};
export const craftItem = async (
  craftItemId: string,
  chosenCraftSkill: eCraftingSkill,
  count: number,
) => {
  return await httpPost(`craft-item`, {
    id_nb: craftItemId,
    crafting_skill_type: chosenCraftSkill,
    count,
  });
};
export const salvageItems = async (objectIds: string[]) => {
  return await httpPost(`salvage-items`, {
    objectIds,
  });
};

// Stop the salvage the server is still working through. Items already salvaged
// stay salvaged; the rest are left untouched.
export const cancelSalvage = async () => {
  return await httpPost(`cancel-salvage`, {});
};

// Condense the backpack server-side: stacks are merged and items packed into
// the lowest free slots.
export const sortInventory = async () => {
  return await httpPost(`sort-inventory`, {});
};

// Flip the lock flag on each item: locked items become unlocked and vice versa.
export const toggleItemLock = async (objectIds: string[]) => {
  return await httpPost(`toggle-lock`, {
    objectIds,
  });
};

export const sellItems = async (objectIds: string[]) => {
  return await httpPost(`sell-items`, {
    objectIds,
  });
};

// Equip an inventory item into the natural slot the server picks for it. To
// equip into a specific slot (drag onto a weapon slot), use a move-item
// request with the equip slot as the destination instead.
export const equipItem = async (objectId: string) => {
  return await httpPost(`equip-item`, {
    objectId,
  });
};

export const useItem = async (objectId: string) => {
  return await httpPost(`use-item`, {
    objectId,
  });
};

export const repairItem = async (objectId: string) => {
  return await httpPost(`repair-item`, {
    objectId,
  });
};

export const selfCraftItem = async (objectId: string) => {
  return await httpPost(`self-craft`, {
    objectId,
  });
};

export const delveItemFromInventory = async (objectId: string) => {
  return await httpPost(`delve-item-from-inventory`, {
    objectId,
  });
};

export const dropItem = async (objectIds: string[]) => {
  return await httpPost(`drop-item`, {
    objectIds,
  });
};

export const destroyItem = async (objectIds: string[]) => {
  return await httpPost(`destroy-item`, {
    objectIds,
  });
};

export interface InventoryMove {
  objectId: string;
  slot: number;
  count?: number;
}

export const moveItemFromInventory = async (moves: InventoryMove[]) => {
  return await httpPost(`move-item-from-inventory`, moves);
};

export const startTrade = async (money: number, objectIds: string[]) => {
  return await httpPost(`start-trade`, {
    money,
    objectIds,
  });
};

export const moveVaultItemsToBackpack = async (objectIds: string[]) => {
  return await httpPost(`inventory/vault/move-to-backpack`, {
    objectIds,
  });
};

export const craftItemQueue = async (
  queue: CraftQueueEntry[],
  chosenCraftSkill: eCraftingSkill,
) => {
  const apiQueue = queue.map((entry) => ({
    id_nb: entry.item.id_nb,
    crafting_skill_type: chosenCraftSkill,
    count: entry.count,
  }));

  return await httpPost(`craft-queue`, {
    retry: true,
    queue: apiQueue,
  });
};

export const getSpellcraftableArmor = async () => {
  return await httpGet(`spellcraftable-armor`);
};

export const getPatternPreview = async (
  patternObjectId: string,
  targetObjectId?: string,
) => {
  return await httpPost(`patterns/preview`, {
    patternObjectId,
    targetObjectId,
  });
};

export const applyPattern = async (
  patternObjectId: string,
  targetObjectId: string,
  selectedModelId?: number,
  selectedEffectId?: number,
) => {
  return await httpPost(`patterns/apply`, {
    patternObjectId,
    targetObjectId,
    selectedModelId,
    selectedEffectId,
  });
};

export const previewPatternVisual = async (
  targetObjectId: string,
  visual: { modelId?: number; effectId?: number; extension?: number },
): Promise<{ success: boolean; error?: string }> => {
  return await httpPost(`patterns/preview-visual`, {
    targetObjectId,
    ...visual,
  });
};

export const clearPatternVisualPreview = async () => {
  return await httpPost(`patterns/clear-visual-preview`, {});
};
