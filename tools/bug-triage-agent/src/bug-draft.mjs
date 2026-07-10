const DEFAULT_CONTEXT_LIMIT = 25;
const MAX_DESCRIPTION_LENGTH = 3500;

export function parseBugCommand(content, botUserId) {
  const withoutMention = stripBotMention(content, botUserId).trim();
  if (!/\b(create|open|file|make)\b/i.test(withoutMention) || !/\b(bug|ticket|report)\b/i.test(withoutMention)) {
    return null;
  }

  return {
    text: withoutMention,
    priority: parsePriority(withoutMention),
  };
}

export function buildBugDraft({ commandText, messages, reporterName, channelName, threadUrl }) {
  const contextMessages = normalizeMessages(messages);
  const sourceText = contextMessages.map(formatMessageLine).join("\n");
  const title = buildTitle(commandText, contextMessages, channelName);
  const priority = parsePriority(commandText);

  const descriptionParts = [
    `Created from Discord by ${reporterName}.`,
    threadUrl ? `Discord context: ${threadUrl}` : null,
    "",
    "**Request**",
    commandText || "Create a bug ticket for this Discord discussion.",
    "",
    "**Discord Conversation**",
    sourceText || "No surrounding messages were available to the bot.",
  ].filter((part) => part != null);

  return {
    title,
    description: trimDescription(descriptionParts.join("\n")),
    priority,
    category: 0,
  };
}

export function getContextLimit(value) {
  const parsed = Number(value);
  if (!Number.isFinite(parsed)) {
    return DEFAULT_CONTEXT_LIMIT;
  }

  return Math.min(100, Math.max(5, Math.floor(parsed)));
}

function stripBotMention(content, botUserId) {
  if (!botUserId) {
    return content;
  }

  return content
    .replace(new RegExp(`<@!?${escapeRegExp(botUserId)}>`, "g"), "")
    .replace(/\s+/g, " ");
}

function parsePriority(text) {
  if (/\b(critical|blocker|urgent|p0)\b/i.test(text)) {
    return 3;
  }

  if (/\b(high|p1)\b/i.test(text)) {
    return 2;
  }

  if (/\b(medium|normal|p2)\b/i.test(text)) {
    return 1;
  }

  return 0;
}

function normalizeMessages(messages) {
  return [...messages]
    .filter((message) => message?.content?.trim())
    .sort((a, b) => a.createdTimestamp - b.createdTimestamp)
    .map((message) => ({
      author: message.author?.bot
        ? `${message.author?.username ?? "Bot"} [bot]`
        : message.author?.displayName ?? message.member?.displayName ?? message.author?.username ?? "Unknown",
      content: sanitizeContent(message.content),
      createdAt: new Date(message.createdTimestamp).toISOString(),
    }));
}

function formatMessageLine(message) {
  return `[${message.createdAt}] ${message.author}: ${message.content}`;
}

function buildTitle(commandText, messages, channelName) {
  const explicit = commandText.match(/\b(?:called|titled|title:)\s+["']?([^"']{8,100})/i);
  if (explicit?.[1]) {
    return cleanTitle(explicit[1]);
  }

  const firstUseful = messages
    .map((message) => sanitizeContent(message.content))
    .find((content) => content.length >= 12 && !/\b(create|open|file|make)\b.*\b(bug|ticket|report)\b/i.test(content));

  if (firstUseful) {
    return cleanTitle(firstUseful);
  }

  const suffix = channelName ? ` in ${channelName}` : "";
  return `Discord bug report${suffix}`;
}

function cleanTitle(value) {
  const collapsed = value.replace(/\s+/g, " ").trim();
  const withoutTrailingPunctuation = collapsed.replace(/[.!?;:,]+$/g, "");
  return withoutTrailingPunctuation.length > 96
    ? `${withoutTrailingPunctuation.slice(0, 93).trim()}...`
    : withoutTrailingPunctuation;
}

function sanitizeContent(content) {
  return content
    .replace(/<@!?(\d+)>/g, "@user:$1")
    .replace(/<@&(\d+)>/g, "@role:$1")
    .replace(/<#(\d+)>/g, "#channel:$1")
    .replace(/\s+/g, " ")
    .trim();
}

function trimDescription(description) {
  if (description.length <= MAX_DESCRIPTION_LENGTH) {
    return description;
  }

  return `${description.slice(0, MAX_DESCRIPTION_LENGTH - 32).trim()}\n\n[Discord context truncated]`;
}

function escapeRegExp(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}
