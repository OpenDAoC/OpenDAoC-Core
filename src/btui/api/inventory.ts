import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";
import { CraftQueueEntry } from "../utils/craftUtils";

export const getInventoryItems = async () => {
  console.log("[API Inv] GetInventoryItems called", await getBTToken());

  const data = await httpGet(`backpackItems`);
  console.log("[API Inv] getInventoryItems", data);
  return data;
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
