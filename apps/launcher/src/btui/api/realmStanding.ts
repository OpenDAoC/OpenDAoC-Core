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
  /** Standing points this realm may bank in a day, as its relics set it right now. */
  dailyCap?: number;
  /** What the realm's relics make its standing bonuses worth, where 1 is unchanged. */
  relicFactor?: number;
  ranks: RealmStandingRank[];
}

/** Mirrors the server's EStandingMode. Sworn is derived from the oath, not stored. */
export const STANDING_MODE = {
  Neutral: 0,
  Sworn: 1,
  Flexible: 2,
} as const;

export type StandingMode = (typeof STANDING_MODE)[keyof typeof STANDING_MODE];

export interface RealmStandingStatus {
  enabled: boolean;
  accountName: string;
  characterRealm: number;
  swornRealm: number;
  swornRealmName?: string | null;
  swornAt?: string | null;
  canSwearAgainAt?: string | null;
  /** Which standing the account holds, as STANDING_MODE. */
  mode: StandingMode;
  modeName: string;
  /** When the standing settles, gating the next mode change and the next oath. */
  canChangeModeAt?: string | null;
  /** False while flexible: ranks and their bonuses arrive on their own. */
  canChooseBonuses: boolean;
  /** How long a realm must be held before another may enter the frontiers. */
  rvrTimerMinutes: number;
  /** The same wait under each standing, so a change can be priced either way. */
  neutralRvrTimerMinutes: number;
  flexibleRvrTimerMinutes: number;
  /** Days a standing change locks the standing for. */
  modeCooldownDays: number;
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
  /** "neutral" or "flexible", for the mode route. */
  mode?: "neutral" | "flexible";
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

export const setRealmStandingMode = async (
  request: RealmStandingActionRequest,
): Promise<RealmStandingActionResponse> =>
  await httpPost("realm/standing/mode", request);
