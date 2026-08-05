import { DatabaseSync } from "node:sqlite";
import { execFile } from "node:child_process";
import fs from "node:fs/promises";
import path from "node:path";
import { promisify } from "node:util";
import { embed, embedMany } from "ai";
import { openai } from "@ai-sdk/openai";
import { listRepositories, readRepositoryFile } from "./local-repository.js";

const run = promisify(execFile);
const database = new DatabaseSync(path.join(process.cwd(), ".eve", "blackthorn-agent.sqlite"));
database.exec(`
  CREATE TABLE IF NOT EXISTS repository_index_state(repository TEXT PRIMARY KEY, commit_sha TEXT NOT NULL, indexed_at TEXT NOT NULL, embeddings INTEGER NOT NULL);
  CREATE TABLE IF NOT EXISTS repository_chunks(id INTEGER PRIMARY KEY, repository TEXT NOT NULL, path TEXT NOT NULL, start_line INTEGER NOT NULL, end_line INTEGER NOT NULL, content TEXT NOT NULL, symbols TEXT NOT NULL, embedding TEXT, UNIQUE(repository,path,start_line));
  CREATE VIRTUAL TABLE IF NOT EXISTS repository_chunks_fts USING fts5(repository, path, content, symbols, content='repository_chunks', content_rowid='id');
  CREATE TRIGGER IF NOT EXISTS repository_chunks_ai AFTER INSERT ON repository_chunks BEGIN INSERT INTO repository_chunks_fts(rowid,repository,path,content,symbols) VALUES(new.id,new.repository,new.path,new.content,new.symbols); END;
  CREATE TRIGGER IF NOT EXISTS repository_chunks_ad AFTER DELETE ON repository_chunks BEGIN INSERT INTO repository_chunks_fts(repository_chunks_fts,rowid,repository,path,content,symbols) VALUES('delete',old.id,old.repository,old.path,old.content,old.symbols); END;
`);

const textExtensions = new Set([".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".rs", ".php", ".py", ".json", ".md", ".yml", ".yaml", ".toml", ".xml", ".sql"]);
const symbolPattern = /\b(?:class|interface|record|struct|enum|function|def|fn|public|private|protected|internal|export)\s+(?:static\s+|async\s+|sealed\s+|abstract\s+)*([A-Za-z_$][\w$]*)/g;

function symbols(content: string): string {
  return [...content.matchAll(symbolPattern)].map((match) => match[1]).join(" ");
}

function cosine(a: number[], b: number[]): number {
  let dot = 0, aa = 0, bb = 0;
  for (let index = 0; index < Math.min(a.length, b.length); index++) { dot += a[index] * b[index]; aa += a[index] ** 2; bb += b[index] ** 2; }
  return aa && bb ? dot / Math.sqrt(aa * bb) : 0;
}

export async function rebuildRepositoryIndex(includeEmbeddings = false) {
  const repositories = await listRepositories();
  const model = openai.embedding(process.env.OPENAI_EMBEDDING_MODEL ?? "text-embedding-3-small");
  const summary: Array<{ repository: string; chunks: number; skipped: boolean }> = [];
  for (const repository of repositories) {
    const state = database.prepare("SELECT commit_sha, embeddings FROM repository_index_state WHERE repository=?").get(repository.name) as { commit_sha?: string; embeddings?: number } | undefined;
    if (state?.commit_sha === repository.commit && (!includeEmbeddings || state.embeddings === 1)) { summary.push({ repository: repository.name, chunks: 0, skipped: true }); continue; }
    const listed = await run("rg", ["--files", "-g", "!**/bin/**", "-g", "!**/obj/**", "-g", "!**/node_modules/**", "-g", "!**/.git/**"], { cwd: repository.path, timeout: 30_000, maxBuffer: 10_000_000, windowsHide: true });
    const chunks: Array<{ path: string; start: number; end: number; content: string; symbols: string; embedding?: number[] }> = [];
    for (const relative of listed.stdout.split(/\r?\n/).filter(Boolean)) {
      if (!textExtensions.has(path.extname(relative).toLowerCase())) continue;
      try {
        const absolute = path.join(repository.path, relative);
        const stat = await fs.stat(absolute);
        if (stat.size > 1_000_000) continue;
        const content = await fs.readFile(absolute, "utf8");
        if (content.includes("\0")) continue;
        const lines = content.split(/\r?\n/);
        for (let start = 0; start < lines.length; start += 70) {
          const slice = lines.slice(start, start + 80).join("\n").trim();
          if (slice.length < 40) continue;
          chunks.push({ path: relative.replaceAll("\\", "/"), start: start + 1, end: Math.min(lines.length, start + 80), content: slice.slice(0, 12_000), symbols: symbols(slice) });
        }
      } catch { /* Ignore files that change while indexing. */ }
    }
    if (includeEmbeddings) {
      for (let offset = 0; offset < chunks.length; offset += 64) {
        const batch = chunks.slice(offset, offset + 64);
        const result = await embedMany({ model, values: batch.map((chunk) => `${repository.name}/${chunk.path}\n${chunk.content}`), abortSignal: AbortSignal.timeout(60_000) });
        result.embeddings.forEach((embedding, index) => { batch[index].embedding = embedding; });
      }
    }
    database.exec("BEGIN IMMEDIATE");
    try {
      database.prepare("DELETE FROM repository_chunks WHERE repository=?").run(repository.name);
      const insert = database.prepare("INSERT INTO repository_chunks(repository,path,start_line,end_line,content,symbols,embedding) VALUES(?,?,?,?,?,?,?)");
      for (const chunk of chunks) insert.run(repository.name, chunk.path, chunk.start, chunk.end, chunk.content, chunk.symbols, chunk.embedding ? JSON.stringify(chunk.embedding) : null);
      database.prepare("INSERT OR REPLACE INTO repository_index_state(repository,commit_sha,indexed_at,embeddings) VALUES(?,?,?,?)").run(repository.name, repository.commit, new Date().toISOString(), includeEmbeddings ? 1 : 0);
      database.exec("COMMIT");
    } catch (error) { database.exec("ROLLBACK"); throw error; }
    summary.push({ repository: repository.name, chunks: chunks.length, skipped: false });
  }
  return summary;
}

export async function hybridRepositorySearch(query: string, limit = 12) {
  const configured = await listRepositories();
  const states = database.prepare("SELECT repository,commit_sha,embeddings FROM repository_index_state").all() as Array<{ repository: string; commit_sha: string; embeddings: number }>;
  const stateByRepository = new Map(states.map((state) => [state.repository, state]));
  if (configured.some((repository) => stateByRepository.get(repository.name)?.commit_sha !== repository.commit)) {
    await rebuildRepositoryIndex(states.some((state) => state.embeddings === 1));
  }
  const terms = [...new Set(query.match(/[A-Za-z_][\w-]{1,}/g) ?? [])].slice(0, 12);
  if (!terms.length) return { results: [], indexed: false };
  const ftsQuery = terms.map((term) => `"${term.replaceAll('"', '""')}"`).join(" OR ");
  type IndexedRow = { id: number; repository: string; path: string; start_line: number; end_line: number; content: string; embedding?: string; score: number };
  const lexical = database.prepare(`SELECT c.id,c.repository,c.path,c.start_line,c.end_line,c.content,c.embedding,bm25(repository_chunks_fts,2,1,0.4,0.2) score FROM repository_chunks_fts JOIN repository_chunks c ON c.id=repository_chunks_fts.rowid WHERE repository_chunks_fts MATCH ? ORDER BY score LIMIT 60`).all(ftsQuery) as unknown as IndexedRow[];
  let queryEmbedding: number[] | undefined;
  if (lexical.some((row) => row.embedding)) queryEmbedding = (await embed({ model: openai.embedding(process.env.OPENAI_EMBEDDING_MODEL ?? "text-embedding-3-small"), value: query, abortSignal: AbortSignal.timeout(20_000) })).embedding;
  const ranked = lexical.map((row) => {
    const semantic = queryEmbedding && row.embedding ? cosine(queryEmbedding, JSON.parse(String(row.embedding)) as number[]) : 0;
    return { ...row, rank: -Number(row.score) + semantic * 8 };
  }).sort((a, b) => Number(b.rank) - Number(a.rank)).slice(0, limit);
  return { indexed: true, results: await Promise.all(ranked.map(async (row) => {
    const source = await readRepositoryFile(String(row.path), Number(row.start_line), Number(row.end_line), String(row.repository));
    return { repository: row.repository, path: row.path, startLine: row.start_line, endLine: row.end_line, excerpt: String(row.content).slice(0, 2500), url: source.url, score: row.rank };
  })) };
}

export function repositoryIndexStatus() {
  return database.prepare("SELECT repository,commit_sha,indexed_at,embeddings FROM repository_index_state ORDER BY repository").all();
}

export async function refreshRepositoryIndexIfStale() {
  const configured = await listRepositories();
  const states = repositoryIndexStatus() as Array<{ repository: string; commit_sha: string; embeddings: number }>;
  const byRepository = new Map(states.map((state) => [state.repository, state]));
  if (!configured.some((repository) => byRepository.get(repository.name)?.commit_sha !== repository.commit)) return [];
  return rebuildRepositoryIndex(states.some((state) => state.embeddings === 1));
}

export function startRepositoryIndexMonitor(intervalMs = Number(process.env.BLACKTHORN_INDEX_REFRESH_MS ?? "60000")) {
  const globalMonitor = globalThis as typeof globalThis & { __blackthornIndexMonitor?: ReturnType<typeof setInterval> };
  globalMonitor.__blackthornIndexMonitor ??= setInterval(() => {
    void refreshRepositoryIndexIfStale().catch((error) => console.error("Repository index refresh failed", error));
  }, Math.max(15_000, intervalMs));
  globalMonitor.__blackthornIndexMonitor.unref?.();
}
