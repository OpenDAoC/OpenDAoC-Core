if ((await import("node:fs")).existsSync(".env.local")) process.loadEnvFile(".env.local");
const applicationId = process.env.DISCORD_APPLICATION_ID?.trim();
const token = process.env.DISCORD_BOT_TOKEN?.trim();
const guilds = (process.env.DISCORD_ALLOWED_GUILD_IDS ?? "").split(",").map((value) => value.trim()).filter(Boolean);
if (!applicationId || !token || !guilds.length) throw new Error("DISCORD_APPLICATION_ID, DISCORD_BOT_TOKEN, and DISCORD_ALLOWED_GUILD_IDS are required.");
const managed = [
  { name: "ask", description: "Ask Markjacobs about Blackthorn code or world data", type: 1, options: [{ name: "message", description: "Your question", type: 3, required: true }] },
  { name: "agent-status", description: "Show safe aggregate Markjacobs health and index status", type: 1, options: [] },
  { name: "agent-costs", description: "Show OpenAI token usage and estimated costs", type: 1, options: [{ name: "days", description: "Number of days (default 7)", type: 4, required: false, min_value: 1, max_value: 30 }] },
  { name: "triage-tickets", description: "Investigate recent tickets and store staff-only root-cause notes", type: 1, options: [{ name: "limit", description: "Tickets to triage (default 3)", type: 4, required: false, min_value: 1, max_value: 5 }] },
  { name: "agent-logs", description: "Show redacted recent Markjacobs failures (admins only)", type: 1, options: [{ name: "limit", description: "Maximum failures to return", type: 4, required: false, min_value: 1, max_value: 50 }] },
  { name: "agent-context", description: "Show whether Markjacobs remembers context for you here", type: 1, options: [] },
  { name: "agent-forget", description: "Forget your Markjacobs conversation context in this channel", type: 1, options: [] },
];
// These names belong to the GameServer notification bot. Keep them out of the
// AI application's command set so Discord cannot present two competing /status
// (or notification) commands to users.
const reservedByGameServer = new Set(["status", "server", "pve", "rvr"]);
const headers = { Authorization: `Bot ${token}`, "Content-Type": "application/json" };
for (const guildId of guilds) {
  const url = `https://discord.com/api/v10/applications/${applicationId}/guilds/${guildId}/commands`;
  const currentResponse = await fetch(url, { headers });
  if (!currentResponse.ok) throw new Error(`Could not read Discord commands for guild ${guildId} (HTTP ${currentResponse.status}).`);
  const current = await currentResponse.json() as Array<Record<string, unknown>>;
  const managedNames = new Set([...managed.map((command) => command.name), ...reservedByGameServer]);
  const preserved = current.filter((command) => typeof command.name === "string" && !managedNames.has(command.name)).map(({ id: _id, application_id: _application, guild_id: _guild, version: _version, ...command }) => command);
  const update = await fetch(url, { method: "PUT", headers, body: JSON.stringify([...preserved, ...managed]) });
  if (!update.ok) throw new Error(`Could not register Discord commands for guild ${guildId} (HTTP ${update.status}): ${await update.text()}`);
  console.log(`Registered Markjacobs commands in guild ${guildId}.`);
}
