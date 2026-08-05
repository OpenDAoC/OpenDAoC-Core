import { bugApiBaseUrl, bugApiKey } from "./configuration.js";
import { lookupPlayerCharacters } from "./database.js";

export async function lookupPlayerReport(characterName: string) {
  const key = bugApiKey();
  if (key) {
    try {
      const response = await fetch(`${bugApiBaseUrl()}/agent/reports/player/${encodeURIComponent(characterName)}`, { headers: { BTAPI_KEY: key }, signal: AbortSignal.timeout(5_000) });
      if (response.ok) return await response.json() as Awaited<ReturnType<typeof lookupPlayerCharacters>>;
      if (response.status !== 404) throw new Error(`Player report API returned HTTP ${response.status}.`);
    } catch (error) {
      if (process.env.BLACKTHORN_REPORT_API_REQUIRED === "true") throw error;
    }
  }
  return lookupPlayerCharacters(characterName);
}
