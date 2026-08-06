const windows = new Map<string, number[]>();
const active = new Map<string, number>();

function ids(name: string): Set<string> {
  return new Set((process.env[name] ?? "").split(",").map((value) => value.trim()).filter(Boolean));
}

export function hasAllowedRole(userRoles: readonly string[] | undefined): boolean {
  const allowed = ids("DISCORD_ALLOWED_ROLE_IDS");
  return allowed.size === 0 || Boolean(userRoles?.some((role) => allowed.has(role)));
}

export function isAllowedDiscordLocation(guildId: string | undefined, channelId: string | undefined): boolean {
  return Boolean(guildId && channelId && ids("DISCORD_ALLOWED_GUILD_IDS").has(guildId) && ids("DISCORD_ALLOWED_CHANNEL_IDS").has(channelId));
}

export function isAdministrator(userRoles: readonly string[] | undefined): boolean {
  const admins = ids("DISCORD_ADMIN_ROLE_IDS");
  return admins.size > 0 && Boolean(userRoles?.some((role) => admins.has(role)));
}

export type CapabilityProfile = "admin" | "developer" | "gm" | "support" | "community";
export function capabilityProfile(userRoles: readonly string[] | undefined): CapabilityProfile {
  const has = (name: string) => Boolean(userRoles?.some((role) => ids(name).has(role)));
  if (isAdministrator(userRoles)) return "admin";
  if (has("DISCORD_DEVELOPER_ROLE_IDS")) return "developer";
  if (has("DISCORD_GM_ROLE_IDS")) return "gm";
  if (has("DISCORD_SUPPORT_ROLE_IDS")) return "support";
  return "community";
}

const guildOwners = new Map<string, string>();
export async function isDiscordAdministrator(guildId: string, userId: string, userRoles: readonly string[] | undefined): Promise<boolean> {
  if (isAdministrator(userRoles) || ids("DISCORD_ADMIN_USER_IDS").has(userId)) return true;
  const cached = guildOwners.get(guildId);
  if (cached) return cached === userId;
  const token = process.env.DISCORD_BOT_TOKEN?.trim();
  if (!token) return false;
  try {
    const response = await fetch(`https://discord.com/api/v10/guilds/${guildId}`, { headers: { Authorization: `Bot ${token}` }, signal: AbortSignal.timeout(8_000) });
    if (!response.ok) return false;
    const guild = await response.json() as { owner_id?: string };
    if (guild.owner_id) guildOwners.set(guildId, guild.owner_id);
    return guild.owner_id === userId;
  } catch { return false; }
}

export function acquireRequest(userId: string): { allowed: true; release(): void } | { allowed: false; reason: string } {
  const now = Date.now();
  const perMinute = Math.max(1, Number(process.env.DISCORD_RATE_LIMIT_PER_MINUTE ?? "10"));
  const maxConcurrent = Math.max(1, Number(process.env.DISCORD_MAX_CONCURRENT_PER_USER ?? "2"));
  const recent = (windows.get(userId) ?? []).filter((timestamp) => timestamp > now - 60_000);
  if (recent.length >= perMinute) return { allowed: false, reason: `Rate limit reached (${perMinute} requests/minute).` };
  if ((active.get(userId) ?? 0) >= maxConcurrent) return { allowed: false, reason: `You already have ${maxConcurrent} requests running.` };
  recent.push(now); windows.set(userId, recent); active.set(userId, (active.get(userId) ?? 0) + 1);
  let released = false;
  return { allowed: true, release() { if (released) return; released = true; active.set(userId, Math.max(0, (active.get(userId) ?? 1) - 1)); } };
}
