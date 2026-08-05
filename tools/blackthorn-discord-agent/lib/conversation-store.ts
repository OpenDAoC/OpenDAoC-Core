import { DatabaseSync } from "node:sqlite";
import fs from "node:fs";
import path from "node:path";
import { randomUUID } from "node:crypto";

export type ConversationMessage = { role: "user" | "assistant"; authorId: string; content: string; discordMessageId?: string; createdAt: string };

const dataDirectory = path.join(process.cwd(), ".eve");
fs.mkdirSync(dataDirectory, { recursive: true });
const database = new DatabaseSync(path.join(dataDirectory, "blackthorn-agent.sqlite"));
database.exec(`
  PRAGMA journal_mode = WAL;
  PRAGMA busy_timeout = 5000;
  CREATE TABLE IF NOT EXISTS conversations (
    chain_id TEXT PRIMARY KEY,
    channel_id TEXT NOT NULL,
    owner_id TEXT NOT NULL,
    updated_at TEXT NOT NULL
  );
  CREATE TABLE IF NOT EXISTS conversation_messages (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    chain_id TEXT NOT NULL,
    discord_message_id TEXT UNIQUE,
    parent_message_id TEXT,
    role TEXT NOT NULL CHECK(role IN ('user','assistant')),
    author_id TEXT NOT NULL,
    content TEXT NOT NULL,
    created_at TEXT NOT NULL,
    FOREIGN KEY(chain_id) REFERENCES conversations(chain_id)
  );
  CREATE INDEX IF NOT EXISTS idx_conversation_message_chain ON conversation_messages(chain_id, id);
  CREATE INDEX IF NOT EXISTS idx_conversation_active ON conversations(channel_id, owner_id, updated_at);
`);
const retentionDays = Math.max(1, Number(process.env.DISCORD_CONVERSATION_RETENTION_DAYS ?? "30"));
const retentionCutoff = new Date(Date.now() - retentionDays * 86_400_000).toISOString();
database.prepare("DELETE FROM conversation_messages WHERE chain_id IN (SELECT chain_id FROM conversations WHERE updated_at < ?)").run(retentionCutoff);
database.prepare("DELETE FROM conversations WHERE updated_at < ?").run(retentionCutoff);

const activeConversation = database.prepare(`
  SELECT chain_id FROM conversations
  WHERE channel_id = ? AND owner_id = ? AND updated_at >= ?
  ORDER BY updated_at DESC LIMIT 1
`);
const messageConversation = database.prepare("SELECT chain_id FROM conversation_messages WHERE discord_message_id = ? LIMIT 1");
const insertConversation = database.prepare("INSERT OR IGNORE INTO conversations(chain_id, channel_id, owner_id, updated_at) VALUES (?, ?, ?, ?)");
const touchConversation = database.prepare("UPDATE conversations SET updated_at = ? WHERE chain_id = ?");
const insertMessage = database.prepare(`
  INSERT OR IGNORE INTO conversation_messages(chain_id, discord_message_id, parent_message_id, role, author_id, content, created_at)
  VALUES (?, ?, ?, ?, ?, ?, ?)
`);
const readMessages = database.prepare(`
  SELECT role, author_id, content, discord_message_id, created_at
  FROM conversation_messages WHERE chain_id = ? ORDER BY id DESC LIMIT ?
`);

function cutoff(ttlMinutes: number): string { return new Date(Date.now() - ttlMinutes * 60_000).toISOString(); }

export function resolveConversation(channelId: string, ownerId: string, referencedMessageId?: string, ttlMinutes = 60): string {
  const referenced = referencedMessageId ? messageConversation.get(referencedMessageId) as { chain_id?: string } | undefined : undefined;
  const active = activeConversation.get(channelId, ownerId, cutoff(ttlMinutes)) as { chain_id?: string } | undefined;
  const chainId = referenced?.chain_id ?? active?.chain_id ?? randomUUID();
  const now = new Date().toISOString();
  insertConversation.run(chainId, channelId, ownerId, now);
  touchConversation.run(now, chainId);
  return chainId;
}

export function appendConversationMessage(input: {
  chainId: string; role: "user" | "assistant"; authorId: string; content: string;
  discordMessageId?: string; parentMessageId?: string;
}): void {
  const now = new Date().toISOString();
  insertMessage.run(input.chainId, input.discordMessageId ?? null, input.parentMessageId ?? null, input.role, input.authorId, input.content, now);
  touchConversation.run(now, input.chainId);
}

export function conversationContext(chainId: string, limit = 10, maxCharacters = 6_000): ConversationMessage[] {
  const rows = readMessages.all(chainId, limit) as Array<{ role: "user" | "assistant"; author_id: string; content: string; discord_message_id?: string; created_at: string }>;
  const result: ConversationMessage[] = [];
  let characters = 0;
  for (const row of rows) {
    if (characters + row.content.length > maxCharacters && result.length) break;
    result.push({ role: row.role, authorId: row.author_id, content: row.content.slice(0, maxCharacters), discordMessageId: row.discord_message_id, createdAt: row.created_at });
    characters += row.content.length;
  }
  return result.reverse();
}

export function formatConversationContext(chainId: string): string | undefined {
  const messages = conversationContext(chainId);
  if (!messages.length) return undefined;
  return ["<recent_discord_conversation>", ...messages.map((message) => `${message.role}: ${message.content}`), "</recent_discord_conversation>"].join("\n");
}

export function conversationStats(): { conversations: number; messages: number } {
  const conversations = database.prepare("SELECT COUNT(*) AS count FROM conversations").get() as { count: number };
  const messages = database.prepare("SELECT COUNT(*) AS count FROM conversation_messages").get() as { count: number };
  return { conversations: Number(conversations.count), messages: Number(messages.count) };
}

export function activeConversationInfo(channelId: string, ownerId: string, ttlMinutes = 60) {
  const row = activeConversation.get(channelId, ownerId, cutoff(ttlMinutes)) as { chain_id?: string } | undefined;
  if (!row?.chain_id) return { active: false, ttlMinutes };
  const count = database.prepare("SELECT COUNT(*) AS count FROM conversation_messages WHERE chain_id = ?").get(row.chain_id) as { count: number };
  return { active: true, chainId: row.chain_id, messages: Number(count.count), ttlMinutes };
}

export function forgetConversation(channelId: string, ownerId: string): number {
  const rows = database.prepare("SELECT chain_id FROM conversations WHERE channel_id = ? AND owner_id = ?").all(channelId, ownerId) as Array<{ chain_id: string }>;
  database.exec("BEGIN IMMEDIATE");
  try {
    for (const row of rows) database.prepare("DELETE FROM conversation_messages WHERE chain_id = ?").run(row.chain_id);
    database.prepare("DELETE FROM conversations WHERE channel_id = ? AND owner_id = ?").run(channelId, ownerId);
    database.exec("COMMIT");
  } catch (error) { database.exec("ROLLBACK"); throw error; }
  return rows.length;
}
