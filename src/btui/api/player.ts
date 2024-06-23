import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../craft";


export const getPlayerInfo = async () => {
    let data = await httpGet(`http://${CONFIG.SERVER_IP}:5000/player-info`);
    return data;
}
export const changeCraftSkill = async (skill: eCraftingSkill) => {

    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/choose-craft-skill`, {
        craftSkill: skill
    });
}
export const getQuests = async () => {
    let data = await httpGet(`http://${CONFIG.SERVER_IP}:5000/quests/get`);
    return data;
}
export const completeQuest = async (questId: number) => {
    let data = await httpPost(`http://${CONFIG.SERVER_IP}:5000/quests/finish`, {
        questId
    });
    console.log("completeQuest response", data);
    return data;
}