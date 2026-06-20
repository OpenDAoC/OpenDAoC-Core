import {
  ChannelType,
  Client,
  GatewayIntentBits,
  Partials,
} from "discord.js";
import "dotenv/config";
import { createBugTicket } from "./blackthorn-api.mjs";
import { buildBugDraft, getContextLimit, parseBugCommand } from "./bug-draft.mjs";

const config = {
  discordToken: env("DISCORD_BOT_TOKEN", ""),
  apiBaseUrl: env("BLACKTHORN_API_BASE_URL", "http://localhost:5000").replace(/\/+$/, ""),
  btApiKey: env("BLACKTHORN_BTAPI_KEY", ""),
  contextLimit: getContextLimit(env("MARKJACOBS_CONTEXT_LIMIT", "25")),
  allowedChannelIds: csv(env("MARKJACOBS_ALLOWED_CHANNEL_IDS", "")),
  dryRun: envBool("MARKJACOBS_DRY_RUN", false),
};

validateConfig();

const client = new Client({
  intents: [
    GatewayIntentBits.Guilds,
    GatewayIntentBits.GuildMessages,
    GatewayIntentBits.MessageContent,
  ],
  partials: [Partials.Channel, Partials.Message],
});

client.once("ready", () => {
  console.log(`Markjacobs is listening as ${client.user.tag}.`);
});

client.on("messageCreate", async (message) => {
  try {
    await handleMessage(message);
  } catch (error) {
    console.error(error);
    await safeReply(message, "I could not create that bug ticket. Staff should check my logs.");
  }
});

await client.login(config.discordToken);

async function handleMessage(message) {
  if (!message.guild || message.author.bot) {
    return;
  }

  if (config.allowedChannelIds.length > 0 && !isAllowedChannel(message)) {
    return;
  }

  if (!message.mentions.has(client.user)) {
    return;
  }

  const command = parseBugCommand(message.content, client.user.id);
  if (!command) {
    await safeReply(message, "I can create bug tickets from a Discord discussion. Try `@Markjacobs create a bug ticket for this, high priority`.");
    return;
  }

  await message.channel.sendTyping();

  const context = await fetchContextMessages(message);
  const draft = buildBugDraft({
    commandText: command.text,
    messages: context,
    reporterName: displayName(message),
    channelName: message.channel?.name,
    threadUrl: message.url,
  });

  draft.priority = command.priority;
  draft.reporterId = `discord:${message.author.id}`;
  draft.reporterName = displayName(message);
  draft.discordThreadId = isThreadChannel(message.channel) ? message.channel.id : null;

  if (config.dryRun) {
    await safeReply(message, formatDryRun(draft));
    return;
  }

  const bug = await createBugTicket(config, draft);
  await safeReply(
    message,
    `Created bug ticket **${bug.title}** (${bug.id}) with priority ${bug.priority}.`
  );
}

async function fetchContextMessages(message) {
  const fetched = await message.channel.messages.fetch({
    limit: config.contextLimit,
    cache: false,
  });

  return [...fetched.values()];
}

function isThreadChannel(channel) {
  return channel?.type === ChannelType.PublicThread ||
    channel?.type === ChannelType.PrivateThread ||
    channel?.type === ChannelType.AnnouncementThread;
}

function isAllowedChannel(message) {
  return config.allowedChannelIds.includes(message.channelId) ||
    (message.channel?.parentId && config.allowedChannelIds.includes(message.channel.parentId));
}

function displayName(message) {
  return message.member?.displayName ?? message.author.globalName ?? message.author.username;
}

async function safeReply(message, content) {
  try {
    await message.reply({
      content,
      allowedMentions: { repliedUser: false },
    });
  } catch (error) {
    console.error("Failed to reply in Discord:", error);
  }
}

function formatDryRun(draft) {
  return [
    "**Dry run: bug ticket draft**",
    `**Title:** ${draft.title}`,
    `**Priority:** ${draft.priority}`,
    "",
    draft.description.slice(0, 1600),
  ].join("\n");
}

function validateConfig() {
  const missing = [];
  if (!config.discordToken) {
    missing.push("DISCORD_BOT_TOKEN");
  }
  if (!config.btApiKey) {
    missing.push("BLACKTHORN_BTAPI_KEY");
  }

  if (missing.length > 0) {
    throw new Error(`Missing required environment variable(s): ${missing.join(", ")}`);
  }
}

function env(name, fallback) {
  return process.env[name] ?? fallback;
}

function envBool(name, fallback) {
  const value = process.env[name];
  if (value == null || value === "") {
    return fallback;
  }

  return ["1", "true", "yes", "on"].includes(value.toLowerCase());
}

function csv(value) {
  return value
    .split(",")
    .map((item) => item.trim())
    .filter(Boolean);
}
