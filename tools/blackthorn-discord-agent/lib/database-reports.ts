import { lookupPlayerCharacters, queryDailyQuestLeaderboard } from "./database.js";

export const databaseReportNames = ["player_characters", "daily_quest_leaderboard"] as const;
export type DatabaseReportName = typeof databaseReportNames[number];

export async function runDatabaseReport(name: DatabaseReportName, parameters: Record<string, unknown>) {
  switch (name) {
    case "player_characters": {
      const characterName = String(parameters.characterName ?? "").trim();
      if (!characterName || characterName.length > 64) throw new Error("A valid characterName is required.");
      return lookupPlayerCharacters(characterName);
    }
    case "daily_quest_leaderboard": {
      const limit = Math.min(25, Math.max(1, Number(parameters.limit ?? 10)));
      return queryDailyQuestLeaderboard(limit);
    }
  }
}
