import { httpGet, httpPost } from "../../http/http";

export type RealmObjectiveCategory = "rvr" | "pve";

export interface RealmObjectiveOption {
  /** What a vote or a start sends back, such as "TakeKeep:50". */
  key: string;
  kind: string;
  name: string;
  description: string;
  /** The objective's share of the full reward, 0.5 for half. */
  valueFraction: number;
  /** False once the realm already has what the objective asks for. */
  possible: boolean;
  /** Pays when its time runs out rather than the moment it is won. */
  settlesAtExpiry: boolean;
  /** The level the dungeon holds players at, or 0 when it holds nobody. */
  downlevelLevel: number;
}

export interface RealmObjectiveTarget {
  name: string;
  /** Killed: by your account for a clear, by your realm for a realm kill. */
  done: boolean;
}

export interface RealmObjectiveActive {
  objective: RealmObjectiveOption;
  startedAt: string;
  endsAt: string;
  secondsLeft: number;
  /** A character on this account has taken part. */
  participating: boolean;
  /** This account has done enough to be paid as a participant. */
  qualified: boolean;
  /** This account called for or voted for it. */
  sponsoring: boolean;
  /** The objective's targets and which are done, or null for one without. */
  targets?: RealmObjectiveTarget[] | null;
  /** When the dungeon starts holding players at its level. */
  downlevelAt?: string | null;
  downlevelSecondsLeft?: number | null;
}

export interface RealmObjectiveReward {
  realmPoints: number;
  bountyPoints: number;
  /** Copper. */
  money: number;
  experienceBubbles: number;
  /** The chance of a reward item at full value, 0 when none is paid. */
  itemChance: number;
}

export interface RealmObjectiveStatus {
  category: string;
  /** False for a category with no objectives yet. */
  available: boolean;
  realm: number;
  bonusName?: string;
  /** The player holds the standing bonus that lets them vote and start. */
  canChoose?: boolean;
  durationHours?: number;
  fullReward?: RealmObjectiveReward;
  swornMultiplier?: number;
  sponsorMultiplier?: number;
  absentSponsorShare?: number;
  active?: RealmObjectiveActive | null;
  /** The key this account voted for, and nobody else's. */
  myVote?: string | null;
  options?: RealmObjectiveOption[];
}

export interface RealmObjectivesResponse {
  success: boolean;
  error?: string;
  /** No character is in the world, so there is no realm to show. */
  needsCharacter?: boolean;
  objectives?: RealmObjectiveStatus | null;
}

export interface RealmObjectiveActionRequest {
  category: RealmObjectiveCategory;
  objective: string;
}

export interface RealmObjectiveActionResponse {
  success: boolean;
  message?: string;
  error?: string;
  objectives?: RealmObjectiveStatus;
}

export const getRealmObjectives = async (
  category: RealmObjectiveCategory,
): Promise<RealmObjectivesResponse> =>
  await httpGet(`realm/objectives?category=${category}`);

export const startRealmObjective = async (
  request: RealmObjectiveActionRequest,
): Promise<RealmObjectiveActionResponse> =>
  await httpPost("realm/objectives/start", request);

export const voteRealmObjective = async (
  request: RealmObjectiveActionRequest,
): Promise<RealmObjectiveActionResponse> =>
  await httpPost("realm/objectives/vote", request);
