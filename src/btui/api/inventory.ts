import { CONFIG } from "../../config";
import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill, getDevMode } from "../../util";

export const getInventoryItems = async () => {
    console.log("[API Inv] GetInventoryItems called", await getBTToken());

    const data = await httpGet(
        `backpackItems`,
    );
    console.log("[API Inv] getInventoryItems", data);
    return data;
};

export const buyIngredients = async (missingIngredients: Array<any>) => {
    return await httpPost(
        `merchant/buy-ingredients`,
        {
            ingredients: missingIngredients,
        },
    );
};
export const craftItem = async (
    craftItemId: string,
    chosenCraftSkill: eCraftingSkill,
    count: number,
) => {
    return await httpPost(
        `craft-item`,
        {
            id_nb: craftItemId,
            crafting_skill_type: chosenCraftSkill,
            count,
        },
    );
}; 
export const salvageItems = async (objectIds: string[]) => {
    return await httpPost(
        `salvage-items`,
        {
            objectIds,
        },
    );
};
