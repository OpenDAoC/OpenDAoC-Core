import { z } from "zod";
import { ticketUrl } from "./ticket-links.js";

export type Fetcher = typeof fetch;
export const statsUrl = "https://game-prod.blackthorn-daoc.com/api/stats";
const statsSchema = z.object({ Albion: z.number().int().nonnegative(), Midgard: z.number().int().nonnegative(), Hibernia: z.number().int().nonnegative(), Total: z.number().int().nonnegative(), Timestamp: z.string(), accessState: z.string() });

let statsCache: { expiresAt: number; value: Awaited<ReturnType<typeof fetchOnlineStatsUncached>> } | undefined;
let statsFlight: Promise<Awaited<ReturnType<typeof fetchOnlineStatsUncached>>> | undefined;

async function fetchOnlineStatsUncached(fetcher: Fetcher) {
  const response = await fetcher(statsUrl, { headers: { Accept: "application/json" }, signal: AbortSignal.timeout(10_000) });
  if (!response.ok) throw new Error(`Blackthorn stats API returned HTTP ${response.status}.`);
  const stats = statsSchema.parse(await response.json());
  return { albion: stats.Albion, midgard: stats.Midgard, hibernia: stats.Hibernia, total: stats.Total, timestamp: stats.Timestamp, accessState: stats.accessState, source: statsUrl };
}

export async function fetchOnlineStats(fetcher: Fetcher = fetch) {
  if (fetcher === fetch && statsCache && statsCache.expiresAt > Date.now()) return statsCache.value;
  if (fetcher === fetch && statsFlight) return statsFlight;
  const request = fetchOnlineStatsUncached(fetcher);
  if (fetcher !== fetch) return request;
  statsFlight = request;
  try {
    const value = await request;
    statsCache = { value, expiresAt: Date.now() + Math.max(1_000, Number(process.env.BLACKTHORN_LIVE_CACHE_MS ?? "5000")) };
    return value;
  } finally { statsFlight = undefined; }
}

export async function checkPublicHealth(endpoints: Array<{ name: string; url: string }>, fetcher: Fetcher = fetch) {
  const services = await Promise.all(endpoints.map(async (endpoint) => {
    const started = Date.now();
    try {
      const response = await fetcher(endpoint.url, { signal: AbortSignal.timeout(8_000), redirect: "follow" });
      return { ...endpoint, healthy: response.ok, status: response.status, latencyMs: Date.now() - started };
    } catch (error) { return { ...endpoint, healthy: false, latencyMs: Date.now() - started, error: error instanceof Error ? error.message : String(error) }; }
  }));
  return { checkedAt: new Date().toISOString(), healthy: services.every((service) => service.healthy), services };
}

export async function postBugTicket(baseUrl: string, apiKey: string, draft: Record<string, unknown>, fetcher: Fetcher = fetch) {
  const response = await fetcher(`${baseUrl.replace(/\/$/, "")}/bugs/report`, { method: "POST", headers: { "Content-Type": "application/json", BTAPI_KEY: apiKey }, body: JSON.stringify(draft), signal: AbortSignal.timeout(10_000) });
  const body = await response.json().catch(() => null) as { success?: boolean; bug?: Record<string, unknown> } | null;
  if (!response.ok || body?.success === false) throw new Error(`Bug API rejected the ticket (HTTP ${response.status}).`);
  return { created: true, bug: body?.bug };
}

export async function findSimilarBugTickets(baseUrl: string, apiKey: string, query: string, fetcher: Fetcher = fetch) {
  const url = new URL(`${baseUrl.replace(/\/$/, "")}/bugs/agent/pending`);
  url.searchParams.set("limit", "25"); url.searchParams.set("includeTriaged", "true");
  const response = await fetcher(url, { headers: { BTAPI_KEY: apiKey }, signal: AbortSignal.timeout(10_000) });
  const body = await response.json().catch(() => null) as { success?: boolean; bugs?: Array<{ id: string | number; title?: string; description?: string; status?: string; priority?: number }> } | null;
  if (!response.ok || body?.success === false) throw new Error(`Bug API lookup failed (HTTP ${response.status}).`);
  const wanted = new Set((query.toLowerCase().match(/[a-z0-9]{3,}/g) ?? []).filter((term) => !["the", "and", "for", "this", "that", "with"].includes(term)));
  return (body?.bugs ?? []).map((bug) => {
    const words = new Set(`${bug.title ?? ""} ${bug.description ?? ""}`.toLowerCase().match(/[a-z0-9]{3,}/g) ?? []);
    const overlap = [...wanted].filter((word) => words.has(word)).length;
    return { id: bug.id, title: bug.title, status: bug.status, priority: bug.priority, similarity: wanted.size ? overlap / wanted.size : 0 };
  }).filter((bug) => bug.similarity > 0).sort((a, b) => b.similarity - a.similarity).slice(0, 5);
}

export async function fetchPendingBugTickets(baseUrl: string, apiKey: string, options: { limit?: number; ownerId?: string; includeTriaged?: boolean } = {}, fetcher: Fetcher = fetch) {
  const url = new URL(`${baseUrl.replace(/\/$/, "")}/bugs/agent/pending`);
  url.searchParams.set("limit", String(Math.max(1, Math.min(25, options.limit ?? 5))));
  url.searchParams.set("ownerId", options.ownerId ?? "agent-markjacobs-root-cause");
  if (options.includeTriaged) url.searchParams.set("includeTriaged", "true");
  const response = await fetcher(url, { headers: { BTAPI_KEY: apiKey }, signal: AbortSignal.timeout(10_000) });
  const body = await response.json().catch(() => null) as { success?: boolean; bugs?: Array<Record<string, unknown>> } | null;
  if (!response.ok || body?.success === false) throw new Error(`Bug queue lookup failed (HTTP ${response.status}).`);
  return body?.bugs ?? [];
}

export async function postInternalBugTicketNote(baseUrl: string, apiKey: string, ticketId: string, text: string, fetcher: Fetcher = fetch) {
  const response = await fetcher(`${baseUrl.replace(/\/$/, "")}/bugs/${encodeURIComponent(ticketId)}/internal-note`, {
    method: "POST",
    headers: { "Content-Type": "application/json", BTAPI_KEY: apiKey, OwnerID: "agent-markjacobs-root-cause", OwnerName: "Markjacobs Root Cause" },
    body: JSON.stringify({ text }),
    signal: AbortSignal.timeout(15_000),
  });
  const body = await response.json().catch(() => null) as { success?: boolean; stored?: boolean; alreadyExists?: boolean; verified?: boolean } | null;
  if (!response.ok || body?.success === false) throw new Error(`Internal bug-note API rejected the note (HTTP ${response.status}).`);
  if (body?.verified !== true || (body.stored !== true && body.alreadyExists !== true)) {
    throw new Error("Internal bug-note API did not verify that the note was persisted.");
  }
  return { stored: body.stored === true, alreadyExists: body.alreadyExists === true, verified: true, ticketId, ticketUrl: ticketUrl(ticketId), visibility: "staff_only" as const };
}
