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
}

export interface RealmObjectiveActive {
  objective: RealmObjectiveOption;
  startedAt: string;
  endsAt: string;
  secondsLeft: number;
  /** A character on this account has taken part. */
  participating: boolean;
  /** This account called for or voted for it. */
  sponsoring: boolean;
}

export interface RealmObjectiveReward {
  realmPoints: number;
  bountyPoints: number;
  /** Copper. */
  money: number;
  experienceBubbles: number;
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
