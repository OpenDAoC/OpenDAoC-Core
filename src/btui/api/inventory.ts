import { CONFIG } from "../../config";
import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";
import { useState } from "react";

const [config] = useState<{
    gamePath: string;
    lastPatchVersion?: string;
    devMode: boolean;
    keyBindings?: {
        craft: string;
        map: string;
        journal: string;
    };
}>();

export const getInventoryItems = async () => {
    console.log("[API Inv] GetInventoryItems called", await getBTToken());

    const data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/backpackItems`,
    );
    console.log("[API Inv] getInventoryItems", data);
    return data;
};

export const buyIngredients = async (missingIngredients: Array<any>) => {
    return await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/merchant/buy-ingredients`,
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
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/craft-item`,
        {
            id_nb: craftItemId,
            crafting_skill_type: chosenCraftSkill,
            count,
        },
    );
};
export const salvageItems = async (objectIds: string[]) => {
    return await httpPost(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/salvage-items`,
        {
            objectIds,
        },
    );
};
