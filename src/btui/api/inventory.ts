import { getBTToken } from "../../auth/token";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";
import { InventoryItem } from "../auctionhouse/types";
import { CraftQueueEntry } from "../utils/craftUtils";

export const getInventoryItems = async (includeVault: boolean = false) => {
  console.log("[API Inv] GetInventoryItems called", await getBTToken());

  const url = includeVault ? `inventory?includeVault=true` : `inventory`;
  const data = await httpGet(url);
  console.log("[API Inv] getInventoryItems", data);
  return data;
};

// Fetch a single vault's contents by its server-side type identifier
// (e.g. "personal", "account1"). Vaults are loaded on demand rather than
// bundled into the main inventory call, which keeps large account vaults off
// the wire until the player actually opens them.
export const getVaultItems = async (vaultType: string) => {
  return await httpGet(`inventory/vault?type=${encodeURIComponent(vaultType)}`);
};

// The single house vault the player is currently targeting in-game. Returns
// { success, houseNumber, vaultIndex, items } on success, or
// { success: false, error } when the player isn't targeting a viewable vault.
export const getTargetedHouseVault = async () => {
  return await httpGet(`inventory/house-vault`);
};

// Every personal + guild house vault the player can view on their current
// realm. Intended to be fetched once and searched client-side (search feature
// is not built yet), so this is not reflected in the vault UI.
export const getAllHouseVaults = async () => {
  return await httpGet(`inventory/house-vaults`);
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

export const sellItems = async (objectIds: string[]) => {
  return await httpPost(`sell-items`, {
    objectIds,
  });
};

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
  visual: { modelId?: number; effectId?: number },
) => {
  return await httpPost(`patterns/preview-visual`, {
    targetObjectId,
    ...visual,
  });
};

export const clearPatternVisualPreview = async () => {
  return await httpPost(`patterns/clear-visual-preview`, {});
};
