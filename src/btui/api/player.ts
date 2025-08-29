import { useState } from "react";
import { CONFIG } from "../../config";
import { RealmHonorSkill } from "../../hooks/useGetRealmHonorSkills";
import { httpGet, httpPost } from "../../http/http";
import { eCraftingSkill } from "../../util";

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

export interface EntityInfluence {
    entityName: string;
    value: number;
    tier: string;
    tierValue: number;
}

export class PlayerInfo {
    level!: number;
    realm!: number;
    craftSkill!: string;
    craftSkills!: any;
    error?: string;
    craftSkillValue: number = 0;
    zoneId: number = 0;
    thidParticipationEffort: number = 0;
    thidParticipationNextTick: number = 0;
    inRvr: boolean = false;
    currentGameLoopTime: number = 0;
    heatmap?: {
        x: number;
        y: number;
        color: number;
    }[];
}
export const getPlayerInfo = async (): Promise<PlayerInfo> => {
    //console.debug(`[API Plyr]: Fetching Player info`);
    let data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/player-info`,
    );
    //console.debug(`[API Plyr]: ${JSON.stringify(data)}`);
    return data;
};
export const changeCraftSkill = async (skill: eCraftingSkill) => {
    return await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/choose-craft-skill`,
        {
            craftSkill: skill,
        },
    );
};
export const requestDynamicMapUpdate = async () => {
    return await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/map/request-dynamic`,
        {},
    );
};
export const getQuests = async () => {
    let data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/quests/get`,
    );
    return data;
};
export const completeQuest = async (questId: number, selectedOptionalRewards?: string[]) => {
    let data = await httpPost(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/quests/finish`,
        {
            questId,
            selectedOptionalRewards,
            newSystem: true,
        },
    );
    console.debug("[API Plyr] completeQuest response", data);
    return data;
};
export const abandonQuest = async (questId: number) => {
    let data = await httpPost(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/abandon`,
        {
            questId,
        },
    );
    return data;
};
export const getAllRealmHonorSkills = async () => {
    let data = await httpGet(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/realmhonor/all-skills`,
    );
    return data;
};
export const getPlayerRealmHonorSkills = async () => {
    let data = await httpGet(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/realmhonor/player-skills`,
    );
    return data;
};
export const buyRealmHonorSkill = async (skill: RealmHonorSkill) => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/realmhonor/purchase-skill`,
        {
            type: skill.type,
        },
    );
    return data;
};

export const getEntityInfluences = async () => {
    let data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/player/influence`,
    );
    return data;
};
