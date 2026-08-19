import { httpGet, httpPost } from "../../http/http";

/**
 * What a leader advertises the group is formed to do. The server takes free
 * text here (trimmed, capped at PURPOSE_MAX_LENGTH, empty clears it); these are
 * the presets the dropdown offers, and a purpose typed elsewhere still shows.
 */
export const GROUP_PURPOSES = [
  "Leveling",
  "Dungeon",
  "RvR Battlegroup",
  "RvR Roam",
  "Raid",
] as const;

export const PURPOSE_MAX_LENGTH = 120;

export type GroupPurpose = (typeof GROUP_PURPOSES)[number];

export interface GroupWindowCharacter {
  characterId: string;
  name: string;
  level: number;
  classId: number;
  realm: number;
  isCurrent: boolean;
  isFlaggedLfg: boolean;
  isOnline: boolean;
  isGrouped: boolean;
  canFlagLfg?: boolean;
  lfgUnavailableReason?: string;
  lfgBufferPercent: number;
  lfgBufferPausedUntil?: string;
  lfgNote?: string;
  /** Null for a guildless character. */
  guildName?: string | null;
}

export interface GroupWindowMember extends GroupWindowCharacter {
  isLeader: boolean;
  isMe: boolean;
  bonusContributionPercent: number;
}

export interface GroupBonusBreakdown {
  memberCount: number;
  uniqueClassCount: number;
  groupSizeBonusPercent: number;
  uniqueClassBonusPercent: number;
  totalBonusPercent: number;
}

export interface GroupWindowCandidate extends GroupWindowCharacter {
  accountContactCharacterName: string;
  flaggedAt: string;
  expiresAt: string;
  note?: string;
  projectedBonusPercent: number;
  currentBonusBreakdown: GroupBonusBreakdown;
  projectedBonusBreakdown: GroupBonusBreakdown;
  bonusDeltaPercent: number;
  canInvite: boolean;
}

export interface GroupWindowState {
  success: boolean;
  error?: string;
  currentPlayer?: GroupWindowCharacter;
  group: {
    memberCount: number;
    bonusPercent: number;
    bonusBreakdown: GroupBonusBreakdown;
    lfgBufferBonusPercent: number;
    isFull: boolean;
    isLeader: boolean;
    isPublic: boolean;
    purpose?: string;
    members: GroupWindowMember[];
  };
  myCharacters: GroupWindowCharacter[];
  lfgCandidates: GroupWindowCandidate[];
  publicGroups: PublicGroup[];
  /**
   * Players asking to join, for the leader to invite or decline. Only populated
   * for a leader or a solo player — requests are keyed by leader character id,
   * so someone with no group yet still collects them.
   */
  joinRequests?: GroupJoinRequest[];
}

export interface GroupJoinRequest {
  requestId: string;
  leaderCharacterId: string;
  characterId: string;
  name: string;
  level: number;
  classId: number;
  className: string;
  /** Null for a guildless character. */
  guildName?: string | null;
  realm: number;
  message?: string;
  requestedAt: string;
  expiresAt: string;
}

export interface PublicGroup {
  leaderCharacterId: string;
  leaderName: string;
  leaderZoneName: string;
  minLevel: number;
  maxLevel: number;
  memberCount: number;
  capacity: number;
  purpose?: string;
  members: PublicGroupMember[];
}

export interface PublicGroupMember {
  characterId: string;
  name: string;
  level: number;
  classId: number;
  isLeader: boolean;
  /** Null for a guildless character. */
  guildName?: string | null;
}

export interface GroupWindowFilters {
  minLevel?: number;
  maxLevel?: number;
}

export interface GroupInviteResult {
  success: boolean;
  message?: string;
  error?: string;
}

export const getGroupWindow = async (
  filters?: GroupWindowFilters,
): Promise<GroupWindowState> => {
  const params = new URLSearchParams();
  if (filters?.minLevel) {
    params.set("minLevel", filters.minLevel.toString());
  }
  if (filters?.maxLevel) {
    params.set("maxLevel", filters.maxLevel.toString());
  }

  const query = params.toString();
  return await httpGet(`group/window${query ? `?${query}` : ""}`);
};

export const replaceGroupLfgFlags = async (
  characterIds: string[],
  notesByCharacterId?: Record<string, string>,
): Promise<GroupWindowState> => {
  return await httpPost("group/lfg-flags", {
    characterIds,
    notesByCharacterId,
  });
};

export const removeGroupLfgFlags = async (
  characterIds?: string[],
): Promise<GroupWindowState> => {
  return await httpPost("group/lfg-flags/remove", { characterIds });
};

export const inviteGroupCandidate = async (
  characterId: string,
): Promise<GroupInviteResult> => {
  return await httpPost("group/lfg-invite", { characterId });
};

/** Invite plus a tell, sent through the normal tell rules before the invite. */
export const inviteGroupCandidateWithMessage = async (
  characterId: string,
  message: string,
): Promise<GroupInviteResult> => {
  return await httpPost("group/lfg-invite-message", { characterId, message });
};

export const setGroupVisibility = async (
  isPublic: boolean,
): Promise<GroupWindowState> =>
  await httpPost("group/visibility", { isPublic });

export const setGroupPurpose = async (
  purpose: string,
): Promise<GroupWindowState> => await httpPost("group/purpose", { purpose });

/** Ask a leader for an invite. The message reaches them as a tell. */
export const requestToJoinGroup = async (
  leaderCharacterId: string,
  message: string,
): Promise<GroupInviteResult> =>
  await httpPost("group/join-request", { leaderCharacterId, message });

export const declineJoinRequest = async (
  characterId: string,
): Promise<GroupInviteResult> =>
  await httpPost("group/join-request/decline", { characterId });
