import { discordChannel } from "eve/channels/discord";
import { activeConversationInfo, appendConversationMessage, forgetConversation, formatConversationContext, resolveConversation } from "../../lib/conversation-store.js";
import { routeIntent } from "../../lib/intent-router.js";
import { acquireRequest, capabilityProfile, isDiscordAdministrator } from "../../lib/access-control.js";
import { appendTelemetryFooter, costSummary, finishRequest, recordToolEvent, requestTelemetry, startRequest } from "../../lib/observability.js";
import { normalizeDiscordMarkdown, splitDiscordMarkdown } from "../../lib/discord-markdown.js";
import { fetchDiscordHistory } from "../../lib/discord-history.js";
import { tryFastAnswer } from "../../lib/fast-answer.js";
import { linkBareTicketIds } from "../../lib/ticket-links.js";

const pendingSlashConversations = new Map<string, { chainId: string; userId: string; requestId: string; linkTicketIds: boolean; release(): void }>();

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
    const commandStartedAt = Date.now();
    const deterministic = (content: string) => appendTelemetryFooter(content, { elapsedMs: Date.now() - commandStartedAt, estimatedCostUsd: 0 });
    const guilds = ids("DISCORD_ALLOWED_GUILD_IDS");
    const channels = ids("DISCORD_ALLOWED_CHANNEL_IDS");
    if (
      !interaction.guildId ||
      !interaction.channelId ||
      !guilds.has(interaction.guildId) ||
      !channels.has(interaction.channelId)
    ) {
      return null;
    }

    const prompt = interaction.options.flatMap((option) => option.value === undefined ? [] : [String(option.value)]).join(" ").trim();
    if (interaction.commandName === "agent-context") {
      const info = activeConversationInfo(interaction.channelId, interaction.user.id);
      await ctx.discord.post(deterministic(info.active ? `I remember ${info.messages} messages for you here; context expires after ${info.ttlMinutes} minutes of inactivity.` : "I don't currently have an active conversation context for you here."));
      return null;
    }
    if (interaction.commandName === "agent-forget") {
      const forgotten = forgetConversation(interaction.channelId, interaction.user.id);
      await ctx.discord.post(deterministic(forgotten ? "Your saved conversation context in this channel has been forgotten." : "There was no saved conversation context to forget."));
      return null;
    }
    if (interaction.commandName === "agent-costs") {
      const days = Math.max(1, Math.min(30, Number(prompt) || 7));
      const summary = costSummary(days);
      const totals = summary.totals as { calls?: number; input_tokens?: number; cache_read_tokens?: number; output_tokens?: number; estimated_cost_usd?: number; unpriced_calls?: number };
      const operations = (summary.byOperation as Array<{ operation: string; calls: number; estimated_cost_usd?: number }>).map((row) => `• ${row.operation}: $${Number(row.estimated_cost_usd ?? 0).toFixed(4)} (${row.calls} calls)`).join("\n");
      await ctx.discord.post(deterministic(`**OpenAI usage — ${days}d**\nEstimated: **$${Number(totals.estimated_cost_usd ?? 0).toFixed(4)}** across ${Number(totals.calls ?? 0)} calls\nTokens: ${Number(totals.input_tokens ?? 0).toLocaleString()} input (${Number(totals.cache_read_tokens ?? 0).toLocaleString()} cached), ${Number(totals.output_tokens ?? 0).toLocaleString()} output\n${operations || "No recorded calls."}${Number(totals.unpriced_calls ?? 0) ? `\n⚠️ ${totals.unpriced_calls} calls lack configured pricing.` : ""}`));
      return null;
    }
    if (interaction.commandName === "triage-tickets" && !await isDiscordAdministrator(interaction.guildId, interaction.user.id, interaction.member?.roles)) {
      await ctx.discord.post(deterministic("Administrator role required to triage tickets and store internal notes."));
      return null;
    }
    if (interaction.commandName === "ask") {
      const fast = await tryFastAnswer(prompt);
      if (fast) {
        await ctx.discord.post(deterministic(fast.content));
        return null;
      }
    }
    const commandRoute = interaction.commandName === "agent-status"
      ? { intent: "general" as const, directive: "Deterministic route: call `get_agent_status` and report its concise aggregate result." }
      : interaction.commandName === "triage-tickets"
        ? { intent: "bug_ticket" as const, directive: `Explicit administrator request: load and follow the \`root-cause-ticket-triage\` skill. Triage up to ${Math.max(1, Math.min(5, Number(prompt) || 3))} recent untriaged tickets, compare each against historical tickets for true duplicates or shared root causes, and store one evidence-backed staff-only note per ticket. Never create public comments or player notifications. Report which tickets received internal notes without exposing the notes themselves. Every reported ticket ID must be a Markdown hyperlink using the exact \`ticketUrl\` returned by \`add_internal_bug_ticket_note\`; never show a bare ticket ID.` }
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
    pendingSlashConversations.set(interaction.id, { chainId, userId: interaction.user.id, requestId, linkTicketIds: interaction.commandName === "triage-tickets", release: admission.release });
    return {
      auth: {
        principalId: interaction.user.id,
        principalType: "user",
        authenticator: "discord",
        attributes: {
          guild_id: interaction.guildId,
          channel_id: interaction.channelId,
          request_id: requestId,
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
      const normalized = pending.linkTicketIds ? linkBareTicketIds(normalizeDiscordMarkdown(event.message)) : normalizeDiscordMarkdown(event.message);
      const delivered = appendTelemetryFooter(normalized, requestTelemetry(pending.requestId));
      appendConversationMessage({ chainId: pending.chainId, role: "assistant", authorId: "Markjacobs", content: normalized });
      finishRequest(pending.requestId, "completed");
      pending.release();
      pendingSlashConversations.delete(conversationId);
      for (const chunk of splitDiscordMarkdown(delivered)) await channel.discord.post(chunk);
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
