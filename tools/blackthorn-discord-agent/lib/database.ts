import fs from "node:fs";
import mysql from "mysql2/promise";
import { auditDatabaseQuery } from "./observability.js";
import { rankRelatedBugTickets, type BugTicketForComparison } from "./ticket-triage.js";

type Entity = "mob" | "item" | "zone" | "area";

export function toJsonSafe<T>(value: T): T {
  const normalize = (item: unknown): unknown => {
    if (typeof item === "bigint") return item.toString();
    if (item instanceof Date) return item.toISOString();
    if (Buffer.isBuffer(item)) return item.toString("base64");
    if (Array.isArray(item)) return item.map(normalize);
    if (item && typeof item === "object") return Object.fromEntries(Object.entries(item).map(([key, child]) => [key, normalize(child)]));
    return item;
  };
  return normalize(value) as T;
}

const statements: Record<Entity, string> = {
  mob: `SELECT Mob_ID, Name, Guild, Level, Realm, Region, X, Y, Z, Model, ClassType
        FROM mob WHERE Name LIKE ? OR Mob_ID = ? ORDER BY Name, Mob_ID LIMIT ?`,
  item: `SELECT Id_nb, Name, Level, Realm, Model, Object_Type, Item_Type, Quality, Description
         FROM itemtemplate WHERE Name LIKE ? OR Id_nb = ? ORDER BY Name, Id_nb LIMIT ?`,
  zone: `SELECT ZoneID, RegionID, Name, Realm, OffsetX, OffsetY, Width, Height, InGame
         FROM zones WHERE Name LIKE ? OR CAST(ZoneID AS CHAR) = ? ORDER BY Name, ZoneID LIMIT ?`,
  area: `SELECT Area_ID, Description, Region, X, Y, Z, Radius, ClassType
         FROM area WHERE Description LIKE ? OR Area_ID = ? ORDER BY Description, Area_ID LIMIT ?`,
};

function required(name: string): string {
  const value = process.env[name]?.trim();
  if (!value) throw new Error(`${name} is not configured.`);
  return value;
}

async function connect() {
  const sslCa = process.env.BLACKTHORN_DB_SSL_CA?.trim();
  const connection = await mysql.createConnection({
    host: required("BLACKTHORN_DB_HOST"),
    port: Number(process.env.BLACKTHORN_DB_PORT ?? "3306"),
    database: required("BLACKTHORN_DB_NAME"),
    user: required("BLACKTHORN_DB_USER"),
    password: required("BLACKTHORN_DB_PASSWORD"),
    connectTimeout: 8_000,
    ssl: sslCa ? { ca: fs.readFileSync(sslCa, "utf8"), rejectUnauthorized: true } : undefined,
  });
  await connection.query("SET SESSION TRANSACTION READ ONLY");
  try {
    // MySQL expresses this limit in milliseconds.
    await connection.query("SET SESSION MAX_EXECUTION_TIME = 5000");
  } catch (error) {
    const databaseError = error as { code?: string };
    if (databaseError.code !== "ER_UNKNOWN_SYSTEM_VARIABLE") throw error;
    // MariaDB uses seconds and does not expose MySQL's MAX_EXECUTION_TIME.
    await connection.query("SET SESSION max_statement_time = 5");
  }
  return connection;
}

const forbiddenSql = /\b(?:insert|update|delete|replace|merge|alter|create|drop|truncate|rename|grant|revoke|call|execute|handler|load\s+data|outfile|dumpfile|into|for\s+update|lock\s+in\s+share|sleep|benchmark|load_file|get_lock|release_lock)\b/i;
const sensitiveSql = /\b(?:password|passwd|access_?token|refresh_?token|secret|api_?key|mail|email|lastloginip|ipaddress|discord(?:id|name)|notes|credential|private_?key)\b/i;

export function validateSelect(sql: string): string {
  const statement = sql.trim();
  if (!/^(?:select|with)\b/i.test(statement)) throw new Error("Only SELECT queries are allowed.");
  if (statement.includes(";") || /--|#|\/\*/.test(statement)) throw new Error("Comments and multiple statements are not allowed.");
  const normalized = statement.replaceAll("`", "");
  if (forbiddenSql.test(normalized)) throw new Error("The query contains a forbidden SQL operation or function.");
  if (sensitiveSql.test(normalized)) throw new Error("Sensitive credential, contact, IP, token, Discord, or notes columns cannot be queried.");
  if (/\bselect\s+(?:distinct\s+)?(?:[a-z_][\w$]*\.)?\*|,\s*(?:[a-z_][\w$]*\.)?\*\s*(?:,|\bfrom\b)/i.test(normalized)) {
    throw new Error("SELECT * is not allowed; name the required columns explicitly.");
  }
  return statement;
}

export async function selectDatabase(sql: string) {
  const statement = validateSelect(sql);
  const started = Date.now();
  const connection = await connect();
  try {
    const capped = `SELECT * FROM (${statement}) AS blackthorn_readonly_query LIMIT 100`;
    const [result] = await connection.query(capped);
    const rows = result as Record<string, unknown>[];
    const playerLinks = /\bdolcharacters\b/i.test(statement)
      ? rows.flatMap((row) => Object.entries(row)
          .filter(([key, value]) => /^(?:name|charactername)$/i.test(key) && typeof value === "string" && value.length > 0)
          .map(([, value]) => ({
            name: value as string,
            url: `https://legion.blackthorn-daoc.com/players/${encodeURIComponent(value as string)}`,
          })))
      : [];
    auditDatabaseQuery(statement, "completed", rows.length, Date.now() - started);
    return toJsonSafe({ rows, rowCount: rows.length, cappedAt: 100, playerLinks });
  } catch (error) {
    auditDatabaseQuery(statement, "failed", undefined, Date.now() - started);
    throw error;
  } finally {
    await connection.end();
  }
}

export async function inspectDatabaseSchema(search: string) {
  const connection = await connect();
  try {
    const pattern = `%${search}%`;
    const [result] = await connection.execute(
      `SELECT table_name, column_name, data_type, column_key
       FROM information_schema.columns
       WHERE table_schema = DATABASE()
         AND (table_name LIKE ? OR column_name LIKE ?)
       ORDER BY table_name, ordinal_position
       LIMIT 300`,
      [pattern, pattern],
    );
    return toJsonSafe((result as Record<string, unknown>[]).filter((row) => !sensitiveSql.test(String(row.column_name ?? ""))));
  } finally {
    await connection.end();
  }
}

export async function queryWorldData(entity: Entity, search: string, limit: number) {
  const connection = await connect();

  try {
    const [rows] = await connection.execute(statements[entity], [`%${search}%`, search, limit]);
    return toJsonSafe(rows as Record<string, unknown>[]);
  } finally {
    await connection.end();
  }
}

export async function queryDailyQuestLeaderboard(limit: number) {
  const connection = await connect();
  try {
    const [result] = await connection.execute(
      `SELECT dc.Name AS character_name, SUM(src.completions) AS quests_completed
       FROM (
         SELECT Character_ID, COUNT(*) AS completions
         FROM quest
         WHERE Step = -2
           AND LastTimeRowUpdated >= CURRENT_DATE
           AND LastTimeRowUpdated < CURRENT_DATE + INTERVAL 1 DAY
         GROUP BY Character_ID
         UNION ALL
         SELECT Character_ID, COUNT(*) AS completions
         FROM characterxrewardquest
         WHERE Step = 0
           AND LastTimeRowUpdated >= CURRENT_DATE
           AND LastTimeRowUpdated < CURRENT_DATE + INTERVAL 1 DAY
         GROUP BY Character_ID
         UNION ALL
         SELECT Character_ID, COUNT(*) AS completions
         FROM characterxdataquest
         WHERE Step = 0
           AND LastTimeRowUpdated >= CURRENT_DATE
           AND LastTimeRowUpdated < CURRENT_DATE + INTERVAL 1 DAY
         GROUP BY Character_ID
       ) AS src
       JOIN dolcharacters AS dc ON dc.DOLCharacters_ID = src.Character_ID
       GROUP BY dc.DOLCharacters_ID, dc.Name
       ORDER BY quests_completed DESC, dc.Name
       LIMIT ?`,
      [limit],
    );
    const rows = (result as Array<{ character_name: string; quests_completed: number }>).map((row) => ({
      name: row.character_name,
      questsCompleted: Number(row.quests_completed),
      url: `https://legion.blackthorn-daoc.com/players/${encodeURIComponent(row.character_name)}`,
    }));
    return toJsonSafe({
      rows,
      dateBasis: "database server CURRENT_DATE",
      methodology: "Legacy quest Step=-2 plus reward/data quest Step=0 rows whose LastTimeRowUpdated is today.",
      limitation: "Repeatable quest Count is cumulative, so this counts qualifying quest rows, not multiple same-day repeats of one quest.",
    });
  } finally {
    await connection.end();
  }
}

export async function lookupPlayerCharacters(characterName: string) {
  const connection = await connect();
  try {
    const [result] = await connection.execute(
      `SELECT Name, Realm, Level, Class, RealmLevel, RealmPoints, LastPlayed, GuildID
       FROM dolcharacters
       WHERE AccountName = (
         SELECT AccountName FROM dolcharacters WHERE Name = ? LIMIT 1
       )
       ORDER BY LastPlayed DESC, Name
       LIMIT 50`,
      [characterName],
    );
    const rows = (result as Array<Record<string, unknown>>).map((row) => ({
      name: String(row.Name), realm: Number(row.Realm), realmName: ({ 1: "Albion", 2: "Midgard", 3: "Hibernia" } as Record<number, string>)[Number(row.Realm)] ?? "Unknown",
      level: Number(row.Level), classId: Number(row.Class), realmLevel: Number(row.RealmLevel),
      realmRank: `${Math.floor((Number(row.RealmLevel) + 10) / 10)}L${(Number(row.RealmLevel) + 10) % 10}`,
      realmPoints: Number(row.RealmPoints), lastPlayed: row.LastPlayed instanceof Date ? row.LastPlayed.toISOString() : row.LastPlayed == null ? null : String(row.LastPlayed),
      guildId: row.GuildID || undefined,
      url: `https://legion.blackthorn-daoc.com/players/${encodeURIComponent(String(row.Name))}`,
    }));
    return toJsonSafe({ found: rows.length > 0, requestedCharacter: characterName, characters: rows });
  } finally { await connection.end(); }
}

export async function lookupPendingBugTickets(limit: number, triageOwnerId = "agent-markjacobs-root-cause") {
  const connection = await connect();
  try {
    const boundedLimit = Math.max(1, Math.min(10, Math.floor(limit)));
    const [ticketResult] = await connection.execute(
      `SELECT t.ID, t.Title, t.Description, t.Status, t.Category, t.Priority, t.Votes, t.CreatedAt, t.Metadata
       FROM ticket t
       WHERE t.Type = 1
         AND LOWER(COALESCE(t.Status, '')) IN ('confirmed', 'in_progress')
         AND COALESCE(t.DevNotes, '') NOT LIKE ?
       ORDER BY t.Priority DESC, t.Votes DESC, t.CreatedAt ASC
       LIMIT ?`,
      [`%[agent:${triageOwnerId}]%`, boundedLimit],
    );
    const tickets = ticketResult as Array<Record<string, unknown>>;
    if (!tickets.length) return [];
    const ids = tickets.map((ticket) => String(ticket.ID));
    const placeholders = ids.map(() => "?").join(",");
    const [commentResult] = await connection.execute(
      `SELECT TicketID, OwnerName, OwnerType, Text, CreatedAt
       FROM ticketcomment
       WHERE TicketID IN (${placeholders})
       ORDER BY CreatedAt ASC`,
      ids,
    );
    const commentsByTicket = new Map<string, Array<Record<string, unknown>>>();
    for (const comment of commentResult as Array<Record<string, unknown>>) {
      const ticketId = String(comment.TicketID);
      const comments = commentsByTicket.get(ticketId) ?? [];
      comments.push({ ownerName: comment.OwnerName, ownerType: comment.OwnerType, text: comment.Text, createdAt: comment.CreatedAt });
      commentsByTicket.set(ticketId, comments);
    }
    return toJsonSafe(tickets.map((ticket) => {
      let metadata: unknown = null;
      try { metadata = ticket.Metadata ? JSON.parse(String(ticket.Metadata)) : null; } catch { metadata = null; }
      return {
        id: String(ticket.ID), title: String(ticket.Title), description: String(ticket.Description), status: ticket.Status,
        category: ticket.Category, priority: ticket.Priority, votes: ticket.Votes, createdAt: ticket.CreatedAt,
        metadata, comments: commentsByTicket.get(String(ticket.ID)) ?? [],
      };
    }));
  } finally { await connection.end(); }
}

export async function lookupRelatedBugTickets(ticketId: string, limit: number, rootCauseSummary?: string) {
  const connection = await connect();
  try {
    const [result] = await connection.execute(
      `SELECT ID, Title, Description, Status, CreatedAt, DevNotes
       FROM ticket
       WHERE Type = 1
       ORDER BY CreatedAt DESC
       LIMIT 2000`,
    );
    return toJsonSafe(rankRelatedBugTickets(result as BugTicketForComparison[], ticketId, limit, rootCauseSummary));
  } finally { await connection.end(); }
}
