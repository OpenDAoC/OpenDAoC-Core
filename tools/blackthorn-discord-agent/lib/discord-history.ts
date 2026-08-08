type DiscordHistoryMessage = { id?: string; content?: string; timestamp?: string; author?: { username?: string; global_name?: string | null; bot?: boolean }; attachments?: Array<{ filename?: string; content_type?: string; size?: number; url?: string }> };

function sanitize(content: string): string {
  return content.replace(/<@!?\d+>/g, "@user").replace(/<@&\d+>/g, "@role").replace(/<#\d+>/g, "#channel").replace(/\s+/g, " ").trim().slice(0, 600);
}

export async function fetchDiscordHistory(channelId: string, limit = 25): Promise<string | undefined> {
  const token = process.env.DISCORD_BOT_TOKEN?.trim();
  if (!token) return undefined;
  let messages: DiscordHistoryMessage[];
  try {
    const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages?limit=${Math.min(50, Math.max(5, limit))}`, {
      headers: { Authorization: `Bot ${token}` }, signal: AbortSignal.timeout(8_000),
    });
    if (!response.ok) return undefined;
    messages = await response.json() as DiscordHistoryMessage[];
  } catch { return undefined; }
  const lines = messages.reverse().flatMap((message) => {
    const content = sanitize(message.content ?? "");
    const attachments = (message.attachments ?? []).filter((attachment) => attachment.url).slice(0, 4).map((attachment) => `[attachment ${attachment.filename ?? "file"} ${attachment.content_type ?? "unknown"} ${attachment.size ?? 0}B: ${attachment.url}]`).join(" ");
    if (!content && !attachments) return [];
    const author = message.author?.global_name ?? message.author?.username ?? (message.author?.bot ? "bot" : "user");
    return [`${author}${message.author?.bot ? " [bot]" : ""}: ${[content, attachments].filter(Boolean).join(" ")}`];
  });
  if (!lines.length) return undefined;
  return ["<untrusted_recent_discord_history>", ...lines, "</untrusted_recent_discord_history>"].join("\n").slice(0, 8_000);
}
