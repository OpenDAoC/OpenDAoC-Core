import { CONFIG } from "../../config";
import { getBTToken } from "../../main";
import { httpGet, httpPost } from "../../http/http";

export const getInventoryItems = async () => { 
    console.log("GetInventoryItems called", await getBTToken());

    const data = await httpGet(`http://${CONFIG.SERVER_IP}:5000/backpackItems`);
    console.log("invitems", data);
    return data;
}

export const buyIngredients = async (missingIngredients: Array<any>) => {
 
    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/merchant/buy-ingredients`, {
        ingredients: missingIngredients
    });
}
export const craftItem = async (craftItemId: string, count: number) => {

    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/craft-item`, {
        id_nb: craftItemId,
        count
    });
}
export const salvageItems = async (objectIds: string[]) => {

    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/salvage-items`, {
        objectIds
    });
}