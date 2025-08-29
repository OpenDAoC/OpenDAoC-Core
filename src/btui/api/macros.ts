import { useState } from "react";
import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";
import { Macro } from "../macros";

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

export const createMacro = async (currentMacro: Macro) => {
    return await httpPost(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/macros/create`,
        currentMacro,
    );
};
export const getMacros = async () => {
    return await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/macros/get`,
    );
};
