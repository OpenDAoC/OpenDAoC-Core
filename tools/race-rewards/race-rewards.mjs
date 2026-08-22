import fs from "node:fs/promises";
import path from "node:path";
import process from "node:process";
import dotenv from "dotenv";
import mysql from "mysql2/promise";

dotenv.config({ path: process.env.BLACKTHORN_PROD_DB_ENV_FILE ?? "C:/Users/joshg/.codex/secrets/blackthorn-prod-db.env" });

const RACE_MODE = 16;
const START = new Date(process.env.RACE_EVENT_START ?? "2026-07-24T00:00:00Z");
const END = new Date(process.env.RACE_EVENT_END ?? "2026-08-25T00:00:00Z");
const outputPath = path.resolve(process.argv[2] ?? "race-rewards.json");
const disqualifiedAccounts = new Set(
  (process.env.DISQUALIFIED_ACCOUNTS ?? "mordstinks,sms,jonl")
    .split(",").map(x => x.trim().toLowerCase()).filter(Boolean)
);

const connection = await mysql.createConnection({
  host: process.env.BLACKTHORN_PROD_DB_HOST,
  port: Number(process.env.BLACKTHORN_PROD_DB_PORT ?? 3306),
  database: process.env.BLACKTHORN_PROD_DB_NAME,
  user: process.env.BLACKTHORN_PROD_DB_USER,
  password: process.env.BLACKTHORN_PROD_DB_PASSWORD,
  connectTimeout: Number(process.env.BLACKTHORN_PROD_DB_CONNECT_TIMEOUT ?? 10000),
  family: 4,
  ssl: process.env.BLACKTHORN_PROD_DB_SSL_CA
    ? { ca: await fs.readFile(process.env.BLACKTHORN_PROD_DB_SSL_CA) }
    : undefined
});

try {
  await connection.query("SET SESSION TRANSACTION READ ONLY");
  const [rows] = await connection.query(`
    SELECT
      t.Character_ID AS characterId, t.Character_Name AS characterName,
      t.Character_Realm AS realm, t.Character_Class AS className,
      t.Character_Level AS level, t.SecondsToLevel AS secondsToLevel,
      t.RecordedAt AS recordedAt, t.AccountName AS accountName,
      t.ExperienceSourceData AS experienceSourceData,
      c.Level AS currentLevel, c.PlayedTime AS currentPlayedTime,
      c.Name AS currentName, c.AccountName AS currentAccountName,
      c.Realm AS currentRealm, c.Class AS currentClass
    FROM timexlevel t
    LEFT JOIN dolcharacters c ON c.ObjectId = t.Character_ID
    WHERE (t.CharacterModes & ?) <> 0
      AND t.Character_Level BETWEEN 1 AND 50
    ORDER BY t.Character_ID, t.Character_Level, t.SecondsToLevel
  `, [RACE_MODE]);

  const runs = new Map();
  for (const row of rows) {
    if (!row.characterId) continue;
    let run = runs.get(row.characterId);
    if (!run) {
      run = { characterId: row.characterId, characterName: row.characterName, accountName: row.accountName,
        realm: Number(row.realm), className: row.className, levels: new Map(), finish: null, soloQualified: true };
      runs.set(row.characterId, run);
    }
    if (!run.levels.has(Number(row.level))) run.levels.set(Number(row.level), row);
    if (Number(row.level) === 50 && Number(row.secondsToLevel) > 0 && !run.finish) run.finish = row;
  }

  const completed = [...runs.values()].filter(run => {
    if (!run.finish) return false;
    const reachedAt = new Date(run.finish.RecordedAt);
    if (Number.isNaN(reachedAt.getTime()) || reachedAt < START || reachedAt >= END) return false;
    for (const row of run.levels.values()) {
      let data;
      try { data = JSON.parse(row.experienceSourceData || "{}"); } catch { data = {}; }
      const total = Number(data.total ?? 0);
      const sizes = data.groupSize;
      const solo = sizes && typeof sizes === "object" ? Number(sizes["1"] ?? 0) : 0;
      if (total <= 0 || !sizes || solo * 100 < total * 100) run.soloQualified = false;
    }
    return true;
  }).map(run => ({
    characterId: run.characterId,
    characterName: run.finish.Character_Name || run.characterName,
    accountName: run.finish.AccountName || run.accountName,
    realm: Number(run.finish.Character_Realm || run.realm),
    className: run.finish.Character_Class || run.className,
    secondsTo50: Number(run.finish.SecondsToLevel),
    reachedAt: run.finish.RecordedAt,
    category: run.soloQualified ? "solo" : "group"
  }));

  const sort = (a, b) => a.secondsTo50 - b.secondsTo50 || new Date(a.reachedAt) - new Date(b.reachedAt);
  const rr7Eligible = x => !disqualifiedAccounts.has(String(x.accountName ?? "").trim().toLowerCase());
  const groupedCandidates = new Map([1, 2, 3].map(realm => [realm,
    completed.filter(x => x.realm === realm && x.category === "group" && rr7Eligible(x)).sort(sort)]));
  const soloCandidates = new Map([1, 2, 3].map(realm => {
    const byClass = new Map();
    for (const candidate of completed.filter(x => x.realm === realm && x.category === "solo" && rr7Eligible(x)).sort(sort)) {
      const key = xKey(candidate.className);
      if (!byClass.has(key)) byClass.set(key, []);
      byClass.get(key).push(candidate);
    }
    return [realm, byClass];
  }));

  const { winners, accountUniqueness } = enforceUniqueAccounts(groupedCandidates, soloCandidates, sort);

  const result = { generatedAt: new Date().toISOString(), event: { start: START.toISOString(), end: END.toISOString() },
    rules: { raceModeBit: RACE_MODE, groupWinnersPerRealm: 10, soloWinnersPerClassPerRealm: true,
      disqualifiedAccounts: [...disqualifiedAccounts] },
    accountUniqueness,
    winners };
  await fs.mkdir(path.dirname(outputPath), { recursive: true });
  await fs.writeFile(outputPath, `${JSON.stringify(result, null, 2)}\n`);
  console.log(`Wrote ${result.winners.length} winners to ${outputPath}`);
} finally { await connection.end(); }

function xKey(value) { return String(value ?? "").trim().toLowerCase(); }

function enforceUniqueAccounts(grouped, solo, compare) {
  const tracks = [];
  for (const [realm, entries] of grouped) {
    for (let index = 0; index < Math.min(entries.length, 10); index++) {
      tracks.push({ key: `group:${realm}:${index + 1}`, category: "group", realm, entries, index });
    }
  }
  for (const [realm, byClass] of solo) {
    for (const [classKey, entries] of byClass) {
      tracks.push({ key: `solo:${realm}:${classKey}`, category: "solo", realm, entries, index: 0 });
    }
  }

  const selected = tracks.map(track => ({ ...track, candidate: track.entries[track.index] }));
  const before = selected.filter(x => x.candidate);
  const byAccount = new Map();
  for (const seat of before) {
    const account = xKey(seat.candidate.accountName);
    if (!byAccount.has(account)) byAccount.set(account, []);
    byAccount.get(account).push(seat.candidate);
  }
  const duplicateAccounts = [...byAccount.entries()]
    .filter(([, candidates]) => candidates.length > 1)
    .map(([accountName, candidates]) => ({ accountName, candidates: candidates.sort(compare) }));

  const retained = new Map();
  const replacements = [];
  const skippedCandidates = [];
  const orderedSeats = selected.sort((a, b) => compare(a.candidate, b.candidate));
  for (const seat of orderedSeats) {
    const initialCandidate = seat.candidate;
    while (seat.index < seat.entries.length) {
      const candidate = seat.entries[seat.index];
      const account = xKey(candidate.accountName);
      if (!retained.has(account)) {
        seat.candidate = candidate;
        retained.set(account, candidate);
        break;
      }
      skippedCandidates.push({ accountName: account, candidate, track: seat.key });
      seat.index++;
    }
    if (seat.candidate && seat.candidate.characterId !== initialCandidate.characterId)
      replacements.push({ track: seat.key, displaced: initialCandidate, replacement: seat.candidate });
  }
  const finalAccounts = new Set([...retained.keys()]);
  const actualReplacements = replacements.filter(entry => !finalAccounts.has(xKey(entry.displaced?.accountName)));
  return {
    winners: [...retained.values()].map(winner => ({ ...winner, categories: [winner.category], rewards: {
      tier: "competitive",
      character: ["Trailblazer title"],
      account: ["Realm Rank 6 during Instant 50", "Realm Rank 7 during Instant 50"]
    }})),
    accountUniqueness: {
      policy: "One competitive reward per unique accountName; retain the lowest secondsTo50 and backfill the displaced track from its next qualifying entry.",
      preDedupWinnerCount: before.length,
      finalWinnerCount: retained.size,
      duplicateAccounts,
      replacements: actualReplacements,
      skippedCandidates
    }
  };
}
