import { httpGet, httpPost } from "../../http/http";

export type TimeTrialObjective =
  | "kill_all_mobs"
  | "kill_count"
  | "wave_survival";

export interface TimeTrialMechanic {
  label: string;
  description: string;
}

export interface TimeTrialSummary {
  definitionId: string;
  displayName: string;
  /** UTC availability window; null when open-ended. */
  startsAtUtc: string | null;
  endsAtUtc: string | null;
  objectiveType: TimeTrialObjective;
  description: string;
  minPlayers: number;
  maxPlayers: number;
  minLevel: number;
  mobLevel: number;
  mobLevelBonus: number;
  timeLimitSeconds: number;
  gold: number;
  silver: number;
  bronze: number;
  meleeCleaveRadius: number;
  missingMobPenaltySeconds: number;
  deathExplosionDamage: number;
  deathExplosionRadius: number;
  waveCount: number;
  waveInitialMobs: number;
  waveFinalMobs: number;
  wavePreparationSeconds: number;
  waveBreakSeconds: number;
  waveLevelIncrease: number;
  hasWaveBosses: boolean;
  /** Special rules, worded by the server from the rules it enforces. */
  mechanics: TimeTrialMechanic[];
}

export interface TimeTrialGroupMember {
  name: string;
  level: number;
  className: string;
  isLeader: boolean;
  ready: boolean;
  reason?: string | null;
}

/** A running trial the viewer is on the roster of but outside (e.g. after going linkdead). */
export interface TimeTrialReturnable {
  displayName: string;
  canReturn: boolean;
  /** Started but this player has not gone in yet: they enter through the Time Trials Portal. */
  awaitingPortal?: boolean;
  reason?: string | null;
}

export interface TimeTrialWindowSnapshot {
  success: boolean;
  viewer: { name: string; isLeader: boolean; inTrial: boolean };
  returnable?: TimeTrialReturnable | null;
  group: TimeTrialGroupMember[];
  trials: TimeTrialSummary[];
}

export interface TimeTrialLeaderboardEntry {
  rank: number;
  runId: string;
  leaderName: string;
  groupSize: number;
  killedMobs: number;
  wavesCompleted: number;
  durationMilliseconds: number;
  duration: string;
  participantNames: string[];
  forfeitedMobs: number;
  penaltyMilliseconds: number;
}

export interface TimeTrialLeaderboard {
  success: boolean;
  definitionId: string;
  entries: TimeTrialLeaderboardEntry[];
}

export const getTimeTrialWindow = async (): Promise<TimeTrialWindowSnapshot> =>
  await httpGet("time-trials/window");

export const getTimeTrialLeaderboard = async (
  definitionId: string,
): Promise<TimeTrialLeaderboard> =>
  await httpGet(
    `time-trials/leaderboard?definitionId=${encodeURIComponent(definitionId)}&limit=25`,
  );

export const returnToTimeTrial = async (): Promise<{
  success: boolean;
  message: string;
}> => await httpPost("time-trials/return", {});

export const startTimeTrial = async (
  definitionId: string,
): Promise<{ success: boolean; message: string }> =>
  await httpPost(
    `time-trials/start?definitionId=${encodeURIComponent(definitionId)}`,
    {},
  );
