import { queryDailyQuestLeaderboard } from "./database.js";
import { lookupPlayerReport } from "./reports.js";
import { checkPublicHealth, fetchOnlineStats } from "./public-api.js";

export type FastAnswer = { content: string; sourceKind: "live-api" | "live-database"; confidence: "verified" };

function playerName(prompt: string): string | undefined {
  const patterns = [
    /\b(?:player|character)\s+(?:information|info|details?|lookup)\s+(?:for|about)\s+([A-Za-z][A-Za-z'-]{1,47})\b/i,
    /\bshow\s+(?:me\s+)?([A-Za-z][A-Za-z'-]{1,47})['’]s\s+(?:other\s+characters?|alts?)\b/i,
    /\b(?:alts?|other\s+characters?)\s+(?:for|of)\s+([A-Za-z][A-Za-z'-]{1,47})\b/i,
  ];
  return patterns.map((pattern) => pattern.exec(prompt)?.[1]).find(Boolean);
}

function questLimit(prompt: string): number {
  const requested = /\btop\s+(\d{1,2})\b/i.exec(prompt)?.[1];
  return Math.min(25, Math.max(1, requested ? Number(requested) : 10));
}

export async function tryFastAnswer(prompt: string): Promise<FastAnswer | undefined> {
  if (/\b(?:online|player\s*count|current\s+population|how\s+many\s+players)\b/i.test(prompt)) {
    const stats = await fetchOnlineStats();
    return { content: `**${stats.total} players online** — Albion ${stats.albion}, Midgard ${stats.midgard}, Hibernia ${stats.hibernia}. [Live stats](${stats.source})`, sourceKind: "live-api", confidence: "verified" };
  }
  const characterName = playerName(prompt);
  if (characterName) {
    const result = await lookupPlayerReport(characterName);
    if (!result.found) return { content: `I couldn't find a character named **${characterName}**.`, sourceKind: "live-database", confidence: "verified" };
    const rows = result.characters.slice(0, 20).map((character) => `• [${character.name}](${character.url}) — ${character.realmName}, level ${character.level}, RR ${character.realmRank}`).join("\n");
    return { content: `**${characterName}'s account characters (${result.characters.length})**\n${rows}${result.characters.length > 20 ? `\n…and ${result.characters.length - 20} more.` : ""}`, sourceKind: "live-database", confidence: "verified" };
  }
  if (/\b(?:(?:quest|completed).{0,40}(?:leaderboard|most|top|today)|(?:top|most|leaderboard|who).{0,40}(?:quest|completed))\b/i.test(prompt)) {
    const result = await queryDailyQuestLeaderboard(questLimit(prompt));
    const rows = result.rows.map((row, index) => `${index + 1}. [${row.name}](${row.url}) — ${row.questsCompleted}`).join("\n");
    return { content: rows ? `**Today's quest leaderboard**\n${rows}\n*Counts qualifying completion records updated today.*` : "No qualifying quest completions have been recorded today.", sourceKind: "live-database", confidence: "verified" };
  }
  if (/\b(?:server\s+health|service\s+health|api\s+health|is\s+(?:the\s+)?(?:server|api)\s+(?:up|down))\b/i.test(prompt)) {
    const result = await checkPublicHealth([{ name: "game", url: "https://game-prod.blackthorn-daoc.com/api/stats" }, { name: "legion", url: "https://legion.blackthorn-daoc.com" }]);
    const rows = result.services.map((service) => `${service.healthy ? "✅" : "❌"} ${service.name}: ${"status" in service ? service.status : service.error} (${service.latencyMs}ms)`).join("\n");
    return { content: `**Public services: ${result.healthy ? "healthy" : "degraded"}**\n${rows}\n*This checks endpoint reachability, not game-loop health.*`, sourceKind: "live-api", confidence: "verified" };
  }
  return undefined;
}
