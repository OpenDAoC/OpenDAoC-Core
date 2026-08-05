import { discordChannel } from "eve/channels/discord";
import { activeConversationInfo, appendConversationMessage, forgetConversation, formatConversationContext, resolveConversation } from "../../lib/conversation-store.js";
import { routeIntent } from "../../lib/intent-router.js";
import { acquireRequest, capabilityProfile, hasAllowedRole, isDiscordAdministrator } from "../../lib/access-control.js";
import { finishRequest, recordToolEvent, startRequest } from "../../lib/observability.js";
import { normalizeDiscordMarkdown, splitDiscordMarkdown } from "../../lib/discord-markdown.js";
import { fetchDiscordHistory } from "../../lib/discord-history.js";
import { tryFastAnswer } from "../../lib/fast-answer.js";

const pendingSlashConversations = new Map<string, { chainId: string; userId: string; requestId: string; release(): void }>();

function ids(name: string): Set<string> {
  return new Set(
    (process.env[name] ?? "")
      .split(",")
      .map((value) => value.trim())
      .filter(Boolean),
  );
}

export default discordChannel({
  onCommand: async (ctx, interaction) => {
    const guilds = ids("DISCORD_ALLOWED_GUILD_IDS");
    const channels = ids("DISCORD_ALLOWED_CHANNEL_IDS");
    if (
      !interaction.guildId ||
      !interaction.channelId ||
      !guilds.has(interaction.guildId) ||
      !channels.has(interaction.channelId) ||
      !hasAllowedRole(interaction.member?.roles)
    ) {
      return null;
    }

    const prompt = interaction.options.flatMap((option) => option.value === undefined ? [] : [String(option.value)]).join(" ").trim();
    if (interaction.commandName === "agent-context") {
      const info = activeConversationInfo(interaction.channelId, interaction.user.id);
      await ctx.discord.post(info.active ? `I remember ${info.messages} messages for you here; context expires after ${info.ttlMinutes} minutes of inactivity.` : "I don't currently have an active conversation context for you here.");
      return null;
    }
    if (interaction.commandName === "agent-forget") {
      const forgotten = forgetConversation(interaction.channelId, interaction.user.id);
      await ctx.discord.post(forgotten ? "Your saved conversation context in this channel has been forgotten." : "There was no saved conversation context to forget.");
      return null;
    }
    if (interaction.commandName === "ask") {
      const fast = await tryFastAnswer(prompt);
      if (fast) { await ctx.discord.post(fast.content); return null; }
    }
    const commandRoute = interaction.commandName === "agent-status"
      ? { intent: "general" as const, directive: "Deterministic route: call `get_agent_status` and report its concise aggregate result." }
      : interaction.commandName === "agent-logs"
        ? { intent: "general" as const, directive: "Deterministic route: call `get_agent_logs`. The tool must reject non-administrators." }
        : interaction.commandName === "agent-context"
          ? { intent: "general" as const, directive: "Deterministic route: call `get_conversation_context` and report the result in one sentence." }
          : interaction.commandName === "agent-forget"
            ? { intent: "general" as const, directive: "Deterministic route: call `forget_conversation` with confirm=true and confirm completion in one sentence." }
        : routeIntent(prompt);
    const admission = acquireRequest(interaction.user.id);
    if (!admission.allowed) return null;
    const requestId = startRequest("discord_slash", interaction.channelId, interaction.user.id, commandRoute.intent);
    const chainId = resolveConversation(interaction.channelId, interaction.user.id);
    const priorContext = formatConversationContext(chainId);
    const route = commandRoute;
    const channelHistory = route.intent === "bug_ticket" ? await fetchDiscordHistory(interaction.channelId) : undefined;
    if (prompt) appendConversationMessage({ chainId, role: "user", authorId: interaction.user.id, content: prompt, discordMessageId: interaction.id });
    pendingSlashConversations.set(interaction.id, { chainId, userId: interaction.user.id, requestId, release: admission.release });
    return {
      auth: {
        principalId: interaction.user.id,
        principalType: "user",
        authenticator: "discord",
        attributes: {
          guild_id: interaction.guildId,
          channel_id: interaction.channelId,
          is_admin: String(await isDiscordAdministrator(interaction.guildId, interaction.user.id, interaction.member?.roles)),
          capability_profile: capabilityProfile(interaction.member?.roles),
        },
      },
      context: [route.directive, priorContext, channelHistory].filter((value): value is string => Boolean(value)),
    };
  },
  events: {
    async "message.completed"(event, channel) {
      if (!event.message) return;
      const conversationId = channel.state.conversationId;
      if (!conversationId) return;
      const pending = pendingSlashConversations.get(conversationId);
      if (!pending) return;
      const normalized = normalizeDiscordMarkdown(event.message);
      appendConversationMessage({ chainId: pending.chainId, role: "assistant", authorId: "Markjacobs", content: normalized });
      finishRequest(pending.requestId, "completed");
      pending.release();
      pendingSlashConversations.delete(conversationId);
      for (const chunk of splitDiscordMarkdown(normalized)) await channel.discord.post(chunk);
    },
    async "action.result"(event, _channel, ctx) {
      if (event.result.kind === "tool-result") {
        recordToolEvent(ctx.session.id, event.result.toolName, event.result.isError ? "failed" : "completed");
      }
    },
    async "turn.failed"(event, channel) {
      const conversationId = channel.state.conversationId;
      const pending = conversationId ? pendingSlashConversations.get(conversationId) : undefined;
      if (pending) {
        finishRequest(pending.requestId, "failed", event.code);
        pending.release();
        pendingSlashConversations.delete(conversationId!);
      }
      await channel.discord.post("I hit an internal error while handling that request. Please try again.");
    },
  },
});
