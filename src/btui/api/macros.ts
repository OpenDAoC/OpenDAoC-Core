import { httpGet, httpPost } from "../../http/http";
import { Macro } from "../macros";
import { getDevMode } from "../../util";
import { CONFIG } from "../../config";

export const createMacro = async (currentMacro: Macro) => {
  return await httpPost(
    `http://${getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL}:5000/macros/create`,
    currentMacro,
  );
};
export const getMacros = async () => {
  return await httpGet(
    `http://${getDevMode() ? CONFIG.DEV_SERVER_API_URL : CONFIG.SERVER_API_URL}:5000/macros/get`,
  );
};
