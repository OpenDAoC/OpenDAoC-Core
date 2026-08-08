import fs from "node:fs";
import path from "node:path";
import { fetchOnlineStats } from "./public-api.js";
import { operationalSummary } from "./observability.js";

async function postDigest(channelId: string) {
  const token = process.env.DISCORD_BOT_TOKEN?.trim();
  if (!token) return;
  const stats = await fetchOnlineStats();
  const operations = operationalSummary();
  const requests = operations.requests as { total?: number; failureRate?: number; p95LatencyMs?: number | null };
  const content = `**Blackthorn daily agent digest**\nPlayers online: **${stats.total}** (Alb ${stats.albion} · Mid ${stats.midgard} · Hib ${stats.hibernia})\nAgent 24h: ${requests.total ?? 0} requests · ${Math.round((requests.failureRate ?? 0) * 100)}% failed · P95 ${requests.p95LatencyMs ?? "n/a"}ms`;
  const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages`, { method: "POST", headers: { Authorization: `Bot ${token}`, "Content-Type": "application/json" }, body: JSON.stringify({ content, allowed_mentions: { parse: [] } }), signal: AbortSignal.timeout(8_000) });
  if (!response.ok) throw new Error(`Daily digest delivery failed (HTTP ${response.status}).`);
}

async function postMessage(channelId: string, content: string) {
  const token = process.env.DISCORD_BOT_TOKEN?.trim();
  if (!token) return;
  const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages`, { method: "POST", headers: { Authorization: `Bot ${token}`, "Content-Type": "application/json" }, body: JSON.stringify({ content, allowed_mentions: { parse: [] } }), signal: AbortSignal.timeout(8_000) });
  if (!response.ok) throw new Error(`Operational alert delivery failed (HTTP ${response.status}).`);
}

export function startScheduledDigest() {
  const channelId = process.env.DISCORD_DAILY_DIGEST_CHANNEL_ID?.trim();
  if (!channelId) return;
  const hour = Math.min(23, Math.max(0, Number(process.env.DISCORD_DAILY_DIGEST_UTC_HOUR ?? "9")));
  const marker = path.join(process.cwd(), ".eve", "daily-digest-date.txt");
  const timer = setInterval(() => {
    const now = new Date(), date = now.toISOString().slice(0, 10);
    if (now.getUTCHours() !== hour || fs.existsSync(marker) && fs.readFileSync(marker, "utf8") === date) return;
    void postDigest(channelId).then(() => fs.writeFileSync(marker, date, "utf8")).catch((error) => console.error("Scheduled digest failed", error));
  }, 60_000);
  timer.unref?.();
}

export function startOperationalAlertMonitor() {
  const channelId = process.env.DISCORD_AGENT_ALERT_CHANNEL_ID?.trim();
  if (!channelId) return;
  let lastSignature = "", lastSentAt = 0;
  const timer = setInterval(() => {
    const alerts = operationalSummary().alerts;
    const signature = alerts.join("|");
    if (!signature || signature === lastSignature && Date.now() - lastSentAt < 3_600_000) return;
    void postMessage(channelId, `⚠️ **Markjacobs operational alert**\n${alerts.map((alert) => `• ${alert}`).join("\n")}\nUse \`/agent-status\` for current aggregates.`)
      .then(() => { lastSignature = signature; lastSentAt = Date.now(); })
      .catch((error) => console.error("Operational alert failed", error));
  }, 60_000);
  timer.unref?.();
}
