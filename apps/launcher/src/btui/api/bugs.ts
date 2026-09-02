import { httpGet, httpPost } from "../../http/http";

export enum TicketCategory {
  World = 1,
  Mob = 2,
  Item = 3,
  Ability = 4,
  Launcher = 5,
  Website = 6,
  Other = 7,
  BTUI = 8,
  Quest = 9,
  Class = 10,
}
export class NewBugTicket {
  title!: string;
  description!: string;
  category?: TicketCategory;
  screenshots?: string[];
}

export class DBBug {
  id!: string;
  title!: string;
  description!: string;
  category?: TicketCategory;
  screenshots?: string[];
  similarity?: number;
  votes?: number;
  hasVoted?: boolean;
  voteCount?: number;
  comments?: BugComment[];
  ownerId?: string;
  isOwner?: boolean;
  limit?: number;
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
  timestamp?: number;
  similarity?: number;
}

export class BugReportValidationResponse {
  hasEnoughInfo!: boolean;
  feedback?: string;
  missingInfo?: string[];
  suggestions?: string[];
}

/**
 * Get details for a specific bug by ID
 */
export const getBugDetails = async (bugId: string): Promise<DBBug> => {
  let data = await httpGet(`bugs/${bugId}`);
  console.log("[API Bugs] RawGetButDetails", data);
  return data?.bug;
};

/**
 * Report a new bug
 */
export const reportBug = async (
  bug: NewBugTicket,
): Promise<FindRelatedBugsResponse> => {
  let data = await httpPost(`bugs/report`, {
    title: bug.title,
    description: bug.description,
    category: bug.category,
    screenshots: bug.screenshots ?? [],
  });
  return data;
};

/**
 * Find bugs related to the provided bug
 */
export const findRelatedBugs = async (
  bug: DBBug,
): Promise<FindRelatedBugsResponse> => {
  let data = await httpPost(`bugs/find-related`, {
    title: bug.title,
    description: bug.description,
    category: bug.category,
    limit: bug.limit,
  });
  return data;
};

/**
 * Ask the server-side LLM reviewer whether a bug report is actionable enough.
 */
export const validateBugReport = async (
  bug: NewBugTicket,
): Promise<BugReportValidationResponse> => {
  const data = await httpPost(`bugs/validate-report`, {
    title: bug.title,
    description: bug.description,
    category: bug.category,
    screenshotCount: bug.screenshots?.length ?? 0,
  });

  return {
    hasEnoughInfo:
      data?.hasEnoughInfo ??
      data?.hasEnoughInformation ??
      data?.isActionable ??
      data?.approved ??
      false,
    feedback: data?.feedback ?? data?.message ?? data?.reason,
    missingInfo: data?.missingInfo ?? data?.missingInformation ?? [],
    suggestions: data?.suggestions ?? data?.improvements ?? [],
  };
};

/**
 * Recreate the bug collection
 */
export const recreateBugCollection = async (): Promise<{
  success: boolean;
}> => {
  let data = await httpPost(`bugs/recreate-collection`, {});
  return data;
};

/**
 * Vote on a specific bug ticket
 */
export const voteOnTicket = async (
  ticketId: string,
): Promise<{ success: boolean }> => {
  let data = await httpPost(`bugs/${ticketId}/vote`, {});
  return data;
};

/**
 * Create a comment on a specific bug ticket
 */
export const createBugComment = async (
  ticketId: string,
  text: string,
): Promise<{ success: boolean; comment?: BugComment }> => {
  let data = await httpPost(`bugs/${ticketId}/comment`, { text });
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
  let data = await httpGet(`bugs/user`);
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
  let data = await httpPost(`bugs/${bugId}/edit`, updates);
  return data;
};
