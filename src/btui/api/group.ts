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
  lfgBufferPercent: number;
  lfgBufferPausedUntil?: string;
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
    members: GroupWindowMember[];
  };
  myCharacters: GroupWindowCharacter[];
  lfgCandidates: GroupWindowCandidate[];
}

export const getGroupWindow = async (): Promise<GroupWindowState> => {
  return await httpGet("group/window");
};

export const replaceGroupLfgFlags = async (
  characterIds: string[],
  note?: string,
): Promise<GroupWindowState> => {
  return await httpPost("group/lfg-flags", { characterIds, note });
};

export const removeGroupLfgFlags = async (
  characterIds?: string[],
): Promise<GroupWindowState> => {
  return await httpPost("group/lfg-flags/remove", { characterIds });
};
