import { httpGet, httpPost } from "../../http/http";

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
    members: GroupWindowMember[];
  };
  myCharacters: GroupWindowCharacter[];
  lfgCandidates: GroupWindowCandidate[];
  publicGroups: PublicGroup[];
}

export interface PublicGroup {
  leaderCharacterId: string;
  leaderName: string;
  leaderZoneName: string;
  minLevel: number;
  maxLevel: number;
  memberCount: number;
  capacity: number;
  members: PublicGroupMember[];
}

export interface PublicGroupMember {
  characterId: string;
  name: string;
  level: number;
  classId: number;
  isLeader: boolean;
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

export const setGroupVisibility = async (
  isPublic: boolean,
): Promise<GroupWindowState> =>
  await httpPost("group/visibility", { isPublic });
