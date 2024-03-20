import { CONFIG } from "../../config";
import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";

export const getInventoryItems = async () => {
    console.log("getInventoryItems");
    console.log("getInventoryItems");
    console.log("GetInventoryItems", await getBTToken());
    console.log("GetInventoryItems", await getBTToken());

    const data = await httpGet(`http://${CONFIG.SERVER_IP}:5000/backpackItems`);
    console.log("invitems", data);
    return data;
}

export const buyIngredients = async (itemIngredients: Array<any>) => {

    const ingredients = [];
    for (let ingredient of itemIngredients) {
        ingredients.push({
            id_nb: ingredient.id_nb,
            count: ingredient.toBuy,
        });
    }
    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/merchant/buy-ingredients`, {
        ingredients
    });
}
export const craftItem = async (craftItemId: number, count: number) => {

    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/craft-item`, {
        id: craftItemId,
        count
    });
}
export const salvageItems = async (objectIds: string[]) => {

    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/salvage-items`, {
        objectIds
    });
}