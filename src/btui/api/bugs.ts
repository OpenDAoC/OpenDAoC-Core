import { useState } from "react";
import { CONFIG } from "../../config";
import { httpGet, httpPost } from "../../http/http";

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

export enum TicketCategory {
    Unset = 0,
    Launcher = 1,
    Class = 2,
    PvE = 3,
    RvR = 4,
    Thidranki = 5,
    Other = 9999,
}
export class NewBugTicket {
    title!: string;
    description!: string;
    category?: TicketCategory;
}

export class DBBug {
    id!: string;
    title!: string;
    description!: string;
    category?: TicketCategory;
    similarity?: number;
    votes?: number;
    hasVoted?: boolean;
    voteCount?: number;
    comments?: BugComment[];
    ownerId?: string;
    isOwner?: boolean;
}

export class BugComment {
    id!: string;
    text!: string;
    createdAt!: number;
    ownerName?: string;
}

export class FindRelatedBugsResponse {
    results!: FindRelatedBugResult[];
}

export class FindRelatedBugResult {
    id!: string;
    title!: string;
    description!: string;
}

/**
 * Get details for a specific bug by ID
 */
export const getBugDetails = async (bugId: string): Promise<DBBug> => {
    let data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/bugs/${bugId}`,
    );
    console.log("[API Bugs] RawGetButDetails", data);
    return data?.bug;
};

/**
 * Report a new bug
 */
export const reportBug = async (bug: NewBugTicket): Promise<FindRelatedBugsResponse> => {
    let data = await httpPost(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/bugs/report`,
        {
            title: bug.title,
            description: bug.description,
            category: bug.category,
        },
    );
    return data;
};

/**
 * Find bugs related to the provided bug
 */
export const findRelatedBugs = async (bug: DBBug): Promise<FindRelatedBugsResponse> => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/bugs/find-related`,
        {
            title: bug.title,
            description: bug.description,
            category: bug.category,
        },
    );
    return data;
};

/**
 * Recreate the bug collection
 */
export const recreateBugCollection = async (): Promise<{ success: boolean }> => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/bugs/recreate-collection`,
        {},
    );
    return data;
};

/**
 * Vote on a specific bug ticket
 */
export const voteOnTicket = async (ticketId: string): Promise<{ success: boolean }> => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/bugs/${ticketId}/vote`,
        {},
    );
    return data;
};

/**
 * Create a comment on a specific bug ticket
 */
export const createBugComment = async (
    ticketId: string,
    text: string,
): Promise<{ success: boolean; comment?: BugComment }> => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/bugs/${ticketId}/comment`,
        { text },
    );
    return data;
};

/**
 * Get bugs related to a specific class ID
 */
export const getBugsByClassId = async (_classId: number): Promise<DBBug[]> => {
    return [];
    /*
    let data = await httpGet(`http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/bugs/class/${classId}`);
    return data?.bugs || [];*/
};

/**
 * Get all bugs
 */
export const getAllBugs = async (): Promise<DBBug[]> => {
    return [];
    /*
    let data = await httpGet(`http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/bugs`);
    return data?.bugs || [];*/
};
/**
 * Get bugs submitted by the current user
 */
export const getUserBugs = async (): Promise<DBBug[]> => {
    let data = await httpGet(
        `http://${config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP}:5000/bugs/user`,
    );
    return data?.bugs || [];
};

/**
 * Edit an existing bug ticket
 * Only the owner of the bug can edit it
 */
export const editBug = async (
    bugId: string,
    updates: { title?: string; description?: string },
): Promise<{ success: boolean; bug?: DBBug }> => {
    let data = await httpPost(
        `http://${
            config?.devMode ? CONFIG.DEV_SERVER_IP : CONFIG.SERVER_IP
        }:5000/bugs/${bugId}/edit`,
        updates,
    );
    return data;
};
