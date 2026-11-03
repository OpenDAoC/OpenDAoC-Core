import type {
  TimeTrialLeaderboardEntry,
  TimeTrialObjective,
  TimeTrialSummary,
} from "../api/timeTrials";

export type Medal = "Gold" | "Silver" | "Bronze" | "None";

export const OBJECTIVE_LABEL: Record<TimeTrialObjective, string> = {
  kill_all_mobs: "Clear",
  kill_count: "Timed hunt",
  wave_survival: "Wave survival",
};

export const RANKED_BY: Record<TimeTrialObjective, string> = {
  kill_all_mobs: "fastest time",
  kill_count: "kills, then time",
  wave_survival: "waves, kills, then time",
};

export const formatSeconds = (total: number) => {
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;
  const mm = hours > 0 ? String(minutes).padStart(2, "0") : String(minutes);
  return `${hours > 0 ? `${hours}:` : ""}${mm}:${String(seconds).padStart(2, "0")}`;
};

export const formatTimeLimit = (trial: TimeTrialSummary) =>
  trial.timeLimitSeconds > 0 ? formatSeconds(trial.timeLimitSeconds) : "None";

export const formatMonsterLevel = (trial: TimeTrialSummary) => {
  if (trial.mobLevel > 0)
    return trial.mobLevelBonus > 0
      ? `Level ${Math.min(65, trial.mobLevel + trial.mobLevelBonus)}`
      : `Level ${trial.mobLevel}`;
  return trial.mobLevelBonus > 0 ? `+${trial.mobLevelBonus} levels` : "Normal";
};

/** Medal thresholds as shown: times for clears, counts otherwise. */
export const formatThreshold = (trial: TimeTrialSummary, value: number) => {
  if (value <= 0) return "—";
  return trial.objectiveType === "kill_all_mobs"
    ? formatSeconds(value)
    : String(value);
};

export const medalUnit = (objective: TimeTrialObjective) =>
  objective === "kill_all_mobs"
    ? "time"
    : objective === "kill_count"
      ? "kills"
      : "waves cleared";

/** Same rule as TimeTrialRules.GetMedal on the server. */
export const getMedal = (
  trial: TimeTrialSummary,
  entry: Pick<
    TimeTrialLeaderboardEntry,
    "durationMilliseconds" | "killedMobs" | "wavesCompleted"
  >,
): Medal => {
  const { gold, silver, bronze } = trial;
  if (gold <= 0 || silver <= 0 || bronze <= 0) return "None";
  if (trial.objectiveType !== "kill_all_mobs") {
    const score =
      trial.objectiveType === "wave_survival"
        ? entry.wavesCompleted
        : entry.killedMobs;
    return score >= gold
      ? "Gold"
      : score >= silver
        ? "Silver"
        : score >= bronze
          ? "Bronze"
          : "None";
  }
  const ms = entry.durationMilliseconds;
  return ms <= gold * 1000
    ? "Gold"
    : ms <= silver * 1000
      ? "Silver"
      : ms <= bronze * 1000
        ? "Bronze"
        : "None";
};

/** Time left until a trial's availability window closes, e.g. "4d 11h". */
export const formatClosesIn = (endsAt: string, now = Date.now()) => {
  const ms = new Date(endsAt).getTime() - now;
  if (Number.isNaN(ms)) return "";
  const minutes = Math.max(0, Math.floor(ms / 60000));
  const days = Math.floor(minutes / 1440);
  const hours = Math.floor((minutes % 1440) / 60);
  if (days > 0) return `${days}d ${hours}h`;
  return `${hours}h ${minutes % 60}m`;
};
