import { CONFIG } from "../../config";
import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill, getDevMode } from "../../util";

export const getInventoryItems = async () => {
  console.log("[API Inv] GetInventoryItems called", await getBTToken());

  const data = await httpGet(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/backpackItems`
  );
  console.log("[API Inv] getInventoryItems", data);
  return data;
};

export const buyIngredients = async (missingIngredients: Array<any>) => {
  return await httpPost(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/merchant/buy-ingredients`,
    {
      ingredients: missingIngredients,
    }
  );
};
export const craftItem = async (
  craftItemId: string,
  chosenCraftSkill: eCraftingSkill,
  count: number
) => {
  return await httpPost(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/craft-item`,
    {
      id_nb: craftItemId,
      crafting_skill_type: chosenCraftSkill,
      count,
    }
  );
};
export const salvageItems = async (objectIds: string[]) => {
  return await httpPost(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/salvage-items`,
    {
      objectIds,
    }
  );
};

export const getSpellcraftableArmor = async () => {
  const data = await httpGet(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/spellcraftable-armor`
  );
  console.log("[API Inv] getSpellcraftableArmor", data);
  return data;
};

export const craftItemQueue = async (
  queue: CraftQueueEntry[],
  chosenCraftSkill: eCraftingSkill
) => {
  const apiQueue = queue.map((entry) => ({
    id_nb: entry.item.id_nb,
    crafting_skill_type: chosenCraftSkill,
    count: entry.count,
  }));

  return await httpPost(
    `http://${
      getDevMode() ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
    }:5000/craft-queue`,
    {
      retry: true,
      queue: apiQueue,
    }
  );
};
