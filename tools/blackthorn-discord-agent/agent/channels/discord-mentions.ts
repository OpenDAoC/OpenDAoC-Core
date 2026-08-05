import { createDiscordAdapter, encodeDiscordCustomId, type DiscordAdapter } from "@chat-adapter/discord";
import { createMemoryState } from "@chat-adapter/state-memory";
import type { ActionEvent, Message, Thread } from "chat";
import type { Session } from "eve/channels";
import { chatSdkChannel } from "eve/channels/chat-sdk";
import fs from "node:fs";
import path from "node:path";
import { appendConversationMessage, formatConversationContext, resolveConversation } from "../../lib/conversation-store.js";
import { routeIntent } from "../../lib/intent-router.js";
import { acquireRequest, capabilityProfile, hasAllowedRole, isDiscordAdministrator } from "../../lib/access-control.js";
import { finishRequest, recordToolEvent, startRequest } from "../../lib/observability.js";
import { normalizeDiscordMarkdown, splitDiscordMarkdown } from "../../lib/discord-markdown.js";
import { buildContextualPrompt } from "../../lib/discord-context.js";
import { fetchDiscordHistory } from "../../lib/discord-history.js";
import { tryFastAnswer } from "../../lib/fast-answer.js";

type DiscordRawMessage = {
  channelId?: string;
  channel_id?: string;
  guildId?: string | null;
  guild_id?: string | null;
  channel?: { parentId?: string | null };
  thread?: { parent_id?: string | null };
  member?: { roles?: string[] };
  referenced_message?: {
    id?: string;
    content?: string | null;
    author?: {
      id?: string;
      username?: string;
      global_name?: string | null;
      bot?: boolean;
    };
  } | null;
};

function ids(name: string): Set<string> {
  return new Set((process.env[name] ?? "").split(",").map((value) => value.trim()).filter(Boolean));
}

const diagnosticLogPath = path.join(process.cwd(), ".eve", "discord-mentions.log");
const pendingDirectory = path.join(process.cwd(), ".eve", "discord-pending");
const activeMentionTurns = new Map<string, { session: Session; userId: string }>();
function diagnostic(event: string, details: Record<string, unknown> = {}): void {
  const entry = `${JSON.stringify({ timestamp: new Date().toISOString(), event, ...details })}\n`;
  try {
    fs.mkdirSync(path.dirname(diagnosticLogPath), { recursive: true });
    fs.appendFileSync(diagnosticLogPath, entry, "utf8");
  } catch (error) {
    console.error("Failed to write Discord mention diagnostic", error);
  }
  console.info(event, details);
}

const discord = createDiscordAdapter({ userName: "Markjacobs" });

// The Discord Chat SDK creates a real Discord thread for every top-level mention.
// Give each mention a unique synthetic thread ID for Eve session isolation, then
// strip that synthetic part when the adapter chooses the Discord delivery target.
// This keeps independent Eve turns while posting every answer in the text channel.
const directMentionThreadPrefix = "direct-";
const decodeDiscordThreadId = discord.decodeThreadId.bind(discord);
discord.decodeThreadId = (threadId) => {
  const decoded = decodeDiscordThreadId(threadId);
  return decoded.threadId?.startsWith(directMentionThreadPrefix)
    ? { ...decoded, threadId: undefined }
    : decoded;
};
Object.defineProperty(discord, "createDiscordThread", {
  value: async (_channelId: string, messageId: string) => ({
    id: `${directMentionThreadPrefix}${messageId}`,
    name: "Blackthorn channel conversation",
  }),
});

function channelIdFromConversation(threadId: string): string {
  const decoded = decodeDiscordThreadId(threadId);
  return decoded.channelId;
}

function requestMessageIdFromConversation(threadId: string): string | undefined {
  return decodeDiscordThreadId(threadId).threadId?.replace(new RegExp(`^${directMentionThreadPrefix}`), "");
}

function pendingPath(requestMessageId: string): string {
  return path.join(pendingDirectory, `${requestMessageId}.json`);
}

function discordHeaders(): Record<string, string> {
  const token = process.env.DISCORD_BOT_TOKEN?.trim();
  if (!token) throw new Error("DISCORD_BOT_TOKEN is not configured.");
  return { Authorization: `Bot ${token}`, "Content-Type": "application/json" };
}

function answerPayload(content: string): Record<string, unknown> {
  const sources = [...content.matchAll(/\[([^\]\r\n]{1,40})\]\((https?:\/\/[^\s)]+)\)/gu)]
    .map((match) => ({ label: match[1].slice(0, 80), url: match[2] }))
    .filter((source, index, all) => all.findIndex((candidate) => candidate.url === source.url) === index)
    .slice(0, 5);
  return {
    content,
    allowed_mentions: { parse: [] },
    ...(sources.length ? { components: [{ type: 1, components: sources.map((source) => ({ type: 2, style: 5, label: source.label || "Source", url: source.url })) }] } : {}),
  };
}

async function createDiscordMessage(channelId: string, content: string): Promise<string> {
  const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages`, {
    method: "POST",
    headers: discordHeaders(),
    body: JSON.stringify(answerPayload(content)),
  });
  if (!response.ok) throw new Error(`Discord channel post failed (${response.status}): ${await response.text()}`);
  const result = await response.json() as { id?: string };
  if (!result.id) throw new Error("Discord channel post returned no message ID.");
  return result.id;
}

async function editDiscordMessage(channelId: string, messageId: string, content: string): Promise<void> {
  const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages/${messageId}`, {
    method: "PATCH",
    headers: discordHeaders(),
    body: JSON.stringify(answerPayload(content)),
  });
  if (!response.ok) throw new Error(`Discord message edit failed (${response.status}): ${await response.text()}`);
}

async function createPlaceholder(channelId: string, requestMessageId: string, userId: string, chainId: string): Promise<void> {
  const response = await fetch(`https://discord.com/api/v10/channels/${channelId}/messages`, {
    method: "POST", headers: discordHeaders(), body: JSON.stringify({
      content: `Sure <@${userId}>, give me a second...`,
      allowed_mentions: { users: [userId] },
      components: [{ type: 1, components: [{ type: 2, style: 4, label: "Cancel", custom_id: encodeDiscordCustomId("cancel-turn", requestMessageId) }] }],
    }),
  });
  if (!response.ok) throw new Error(`Discord placeholder post failed (${response.status}): ${await response.text()}`);
  const posted = await response.json() as { id?: string };
  if (!posted.id) throw new Error("Discord placeholder post returned no message ID.");
  const placeholderMessageId = posted.id;
  fs.mkdirSync(pendingDirectory, { recursive: true });
  fs.writeFileSync(pendingPath(requestMessageId), JSON.stringify({ channelId, placeholderMessageId, chainId }), "utf8");
  diagnostic("Discord mention placeholder posted", { requestMessageId, channelId, placeholderMessageId });
}

async function deliverDiscordAnswer(threadId: string, content: string): Promise<void> {
  const channelId = channelIdFromConversation(threadId);
  const requestMessageId = requestMessageIdFromConversation(threadId);
  const normalizedContent = normalizeDiscordMarkdown(content);
  const chunks = splitDiscordMarkdown(normalizedContent);
  let placeholderMessageId: string | undefined;

  if (requestMessageId) {
    try {
      const pending = JSON.parse(fs.readFileSync(pendingPath(requestMessageId), "utf8")) as {
        channelId: string;
        placeholderMessageId: string;
        chainId?: string;
      };
      if (pending.channelId === channelId) {
        placeholderMessageId = pending.placeholderMessageId;
        if (pending.chainId) appendConversationMessage({ chainId: pending.chainId, role: "assistant", authorId: "Markjacobs", content: normalizedContent, discordMessageId: pending.placeholderMessageId });
      }
    } catch {
      // A missing pending file can occur after a development restart; post normally.
    }
  }

  if (placeholderMessageId) {
    await editDiscordMessage(channelId, placeholderMessageId, chunks[0]);
  } else {
    await createDiscordMessage(channelId, chunks[0]);
  }
  for (const chunk of chunks.slice(1)) {
    await createDiscordMessage(channelId, chunk);
  }
  if (requestMessageId) fs.rmSync(pendingPath(requestMessageId), { force: true });
  if (requestMessageId) activeMentionTurns.delete(requestMessageId);
  diagnostic("Discord mention answer delivered", { channelId, placeholderEdited: Boolean(placeholderMessageId), chunkCount: chunks.length });
}

export const { bot, channel, send } = chatSdkChannel({
  userName: "Markjacobs",
  adapters: { discord_mentions: discord },
  state: createMemoryState(),
  streaming: false,
  events: {
    // Direct-channel mentions deliberately do not reconstruct a Chat SDK thread,
    // so the default typing/tool-status handlers cannot call thread.startTyping().
    async "turn.started"() {},
    async "actions.requested"() {},
    async "action.result"(event, _context, ctx) {
      if (event.result.kind === "tool-result") recordToolEvent(ctx.session.id, event.result.toolName, event.result.isError ? "failed" : "completed");
    },
    async "message.completed"(event, context) {
      if (!event.message || !context.thread) return;
      await deliverDiscordAnswer(context.thread.id, event.message);
    },
    async "turn.failed"(event, context) {
      diagnostic("Discord mention Eve turn failed", {
        code: event.code,
        error: event.message,
      });
      if (context.thread) {
        await deliverDiscordAnswer(context.thread.id, "I hit an error while handling that request. Please try again.");
      }
    },
  },
});

bot.onAction("cancel-turn", async (event: ActionEvent) => {
  const requestMessageId = event.value;
  if (!requestMessageId) return;
  const active = activeMentionTurns.get(requestMessageId);
  if (!active || active.userId !== event.user.userId) return;
  const result = await active.session.cancel();
  activeMentionTurns.delete(requestMessageId);
  try {
    const pending = JSON.parse(fs.readFileSync(pendingPath(requestMessageId), "utf8")) as { channelId: string; placeholderMessageId: string };
    await editDiscordMessage(pending.channelId, pending.placeholderMessageId, result.status === "accepted" ? "Cancelled." : "That request had already finished.");
    fs.rmSync(pendingPath(requestMessageId), { force: true });
  } catch { /* The answer may have completed at the same time. */ }
});

bot.onNewMention(async (thread: Thread, message: Message) => {
  const raw = message.raw as DiscordRawMessage;
  const allowedGuilds = ids("DISCORD_ALLOWED_GUILD_IDS");
  const allowedChannels = ids("DISCORD_ALLOWED_CHANNEL_IDS");
  const guildId = raw.guildId ?? raw.guild_id;
  const channelId = raw.channel?.parentId ?? raw.thread?.parent_id ?? raw.channelId ?? raw.channel_id;
  const guildAllowed = Boolean(guildId && allowedGuilds.has(guildId));
  const channelAllowed = Boolean(channelId && allowedChannels.has(channelId));
  const roleAllowed = hasAllowedRole(raw.member?.roles);
  diagnostic("Discord mention received", {
    messageId: message.id,
    guildId,
    channelId,
    guildAllowed,
    channelAllowed,
  });
  if (!guildId || !channelId || !guildAllowed || !channelAllowed || !roleAllowed) {
    diagnostic("Discord mention ignored by allowlist", { messageId: message.id });
    return;
  }

  const prompt = message.text.replace(/^\s*(?:<@!?\d+>|@Markjacobs)[,:]?\s*/i, "").trim();
  if (!prompt) {
    await createDiscordMessage(channelId, `Hey <@${message.author.userId}>, mention me with a question about the Blackthorn codebase or world data.`);
    return;
  }

  const admission = acquireRequest(message.author.userId);
  if (!admission.allowed) {
    await createDiscordMessage(channelId, `<@${message.author.userId}> ${admission.reason}`);
    return;
  }
  let requestId: string | undefined;
  try {
    const referencedMessageId = raw.referenced_message?.id;
    const chainId = resolveConversation(channelId, message.author.userId, referencedMessageId);
    const priorContext = formatConversationContext(chainId);
    const route = routeIntent(prompt);
    const channelHistory = route.intent === "bug_ticket" ? await fetchDiscordHistory(channelId) : undefined;
    requestId = startRequest("discord_mention", channelId, message.author.userId, route.intent);
    appendConversationMessage({ chainId, role: "user", authorId: message.author.userId, content: prompt, discordMessageId: message.id, parentMessageId: referencedMessageId });
    await createPlaceholder(channelId, message.id, message.author.userId, chainId);
    const fastAnswer = await tryFastAnswer(prompt);
    if (fastAnswer) {
      await deliverDiscordAnswer(thread.id, fastAnswer.content);
      finishRequest(requestId, "completed");
      admission.release();
      diagnostic("Discord mention answered by deterministic fast path", { messageId: message.id, sourceKind: fastAnswer.sourceKind });
      return;
    }
    diagnostic("Starting Eve turn for Discord mention", { messageId: message.id });
    const contextualPrompt = [channelHistory, buildContextualPrompt(prompt, raw.referenced_message, priorContext, route.directive)].filter(Boolean).join("\n\n");
    const session = await send(contextualPrompt, {
      thread,
      auth: {
        principalId: message.author.userId,
        principalType: "user",
        authenticator: "discord",
        attributes: { guild_id: guildId, channel_id: channelId, is_admin: String(await isDiscordAdministrator(guildId, message.author.userId, raw.member?.roles)), capability_profile: capabilityProfile(raw.member?.roles), request_id: requestId },
      },
    });
    activeMentionTurns.set(message.id, { session, userId: message.author.userId });
    diagnostic("Eve turn accepted for Discord mention", { messageId: message.id });
    finishRequest(requestId, "completed");
    admission.release();
  } catch (error) {
    if (requestId) finishRequest(requestId, "failed", "mention_turn_failed");
    admission.release();
    diagnostic("Failed to start Eve turn for Discord mention", {
      messageId: message.id,
      error: error instanceof Error ? error.stack ?? error.message : String(error),
    });
    try {
      await deliverDiscordAnswer(thread.id, "I received your mention, but an internal error stopped the answer. Check the agent terminal for details.");
    } catch (postError) {
      diagnostic("Failed to post Discord mention error directly in channel", {
        messageId: message.id,
        error: postError instanceof Error ? postError.stack ?? postError.message : String(postError),
      });
    }
  }
});

async function runGatewayForever(adapter: DiscordAdapter, webhookUrl: string): Promise<void> {
  await bot.initialize();
  for (;;) {
    let listener: Promise<unknown> = Promise.resolve();
    await adapter.startGatewayListener(
      { waitUntil: (task) => { listener = task; } },
      60 * 60 * 1000,
      undefined,
      webhookUrl,
    );
    try {
      await listener;
    } catch (error) {
      console.error("Discord mention gateway disconnected; retrying", error);
      await new Promise((resolve) => setTimeout(resolve, 5_000));
    }
  }
}

const gatewayGlobal = globalThis as typeof globalThis & { __blackthornDiscordGateway?: Promise<void> };
const gatewayWebhookUrl = process.env.DISCORD_GATEWAY_WEBHOOK_URL?.trim();
const isRuntimeHost = process.argv.some((argument) => /local-server-child\.js|[\\/]\.output[\\/]server[\\/]index\.mjs$/i.test(argument));
if (gatewayWebhookUrl && isRuntimeHost) {
  diagnostic("Discord mention gateway configured", { webhookUrlConfigured: true });
  gatewayGlobal.__blackthornDiscordGateway ??= runGatewayForever(discord, gatewayWebhookUrl);
} else if (!gatewayWebhookUrl && isRuntimeHost) {
  diagnostic("Discord mention gateway disabled", { webhookUrlConfigured: false });
  console.warn("DISCORD_GATEWAY_WEBHOOK_URL is not configured; @Markjacobs mentions are disabled.");
}

export default channel;
