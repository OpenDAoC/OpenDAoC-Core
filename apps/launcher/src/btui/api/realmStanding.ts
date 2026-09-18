import { httpGet, httpPost } from "../../http/http";

export interface RealmStandingBonus {
  bonusId: number;
  bonus: string;
  name: string;
  value: number;
  perRankStep: number;
  maxValue: number;
  tierRanks?: number[] | null;
  isSwitch: boolean;
  isScaling: boolean;
  isTiered: boolean;
  currentValue: number;
  currentTier: number;
  shortLabel: string;
  description: string;
  implemented: boolean;
}

export interface RealmStandingRank {
  rank: number;
  name: string;
  cumulativePoints?: number | null;
  earned: boolean;
  chosenBonusId: number;
  chosenBonus?: string | null;
  changeCost: number;
  changeCredit: boolean;
  canBuyChange: boolean;
  automatic: RealmStandingBonus[];
  choices: RealmStandingBonus[];
}

export interface RealmStandingRealm {
  realm: number;
  realmName: string;
  rank: number;
  rankName: string;
  standingPoints?: number | null;
  maxReachableRank: number;
  nextRank: number;
  nextRankPoints?: number | null;
  pointsToNextRank?: number | null;
  progressPercent: number;
  todayActions: number;
  pendingDecision: boolean;
  isSworn: boolean;
  ranks: RealmStandingRank[];
}

export interface RealmStandingStatus {
  enabled: boolean;
  accountName: string;
  characterRealm: number;
  swornRealm: number;
  swornRealmName?: string | null;
  swornAt?: string | null;
  canSwearAgainAt?: string | null;
  overflowPoints?: number | null;
  overflowRealm: number;
  overflowTier: number;
  overflowLabel: string;
  overflowDescription: string;
  pendingPoints?: number | null;
  earnDayStreak: number;
  qualifyDays: number;
  dailyCap: number;
  todayPoints?: number | null;
  unswornMaxRank: number;
  maxRank: number;
  realms: RealmStandingRealm[];
}

export interface RealmStandingResponse {
  success: boolean;
  error?: string | null;
  standing?: RealmStandingStatus;
}

export interface RealmStandingCatalogRank {
  rank: number;
  name: string;
  changeCost: number;
  automatic: RealmStandingBonus[];
  choices: RealmStandingBonus[];
}

export interface RealmStandingCatalog {
  success: boolean;
  maxRank: number;
  unswornMaxRank: number;
  dailyCap: number;
  qualifyDays: number;
  ranks: RealmStandingCatalogRank[];
}

export interface RealmStandingActionRequest {
  realm?: number;
  rank?: number;
  bonus?: string;
  confirm?: boolean;
}

export interface RealmStandingActionResponse {
  success: boolean;
  message?: string;
  error?: string;
  standing?: RealmStandingStatus;
}

const logPayload = (label: string, payload: unknown) => {
  console.log(`[RealmStanding] ${label}`, payload);
  try {
    console.log(`[RealmStanding] ${label} (json)`, JSON.stringify(payload));
  } catch {
    // Payload is not serialisable; the object log above is enough.
  }
};

export const getRealmStanding = async (): Promise<RealmStandingResponse> => {
  const response = await httpGet("realm/standing");
  logPayload("GET /realm/standing", response);
  return response;
};

export const getRealmStandingCatalog =
  async (): Promise<RealmStandingCatalog> => {
    const response = await httpGet("realm/standing/catalog");
    logPayload("GET /realm/standing/catalog", response);
    return response;
  };

export const advanceRealmStanding = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/advance", request);

export const chooseRealmStandingBonus = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/choose", request);

export const buyRealmStandingChange = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/change", request);

export const swearRealmStanding = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/swear", request);

export const forsakeRealmStanding = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/forsake", request);
