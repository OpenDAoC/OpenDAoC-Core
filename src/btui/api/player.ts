import { CONFIG } from "../../config";
import { httpGet } from "../../http/http";


export const getPlayerInfo = async () => {
    let data = await httpGet(`http://${CONFIG.SERVER_IP}:5000/player-info`);
    return data;
}