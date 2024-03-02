import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";
import { Macro } from "../macros";

export const createMacro = async (currentMacro: Macro) => {
    return await httpPost(`http://${CONFIG.SERVER_IP}:5000/macros/create`, currentMacro);
}
export const getMacros = async () => {

    return await httpGet(`http://${CONFIG.SERVER_IP}:5000/macros/get`);
}
