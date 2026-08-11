import { execFile } from "node:child_process";
import fs from "node:fs/promises";
import fsSync from "node:fs";
import path from "node:path";
import { promisify } from "node:util";

const run = promisify(execFile);

export type RepositoryConfig = {
  name: string;
  path: string;
  githubUrl: string;
  ref?: string;
};

type ResolvedRepository = RepositoryConfig & { root: string; commit: string };

let repositoryCache: Promise<ResolvedRepository[]> | undefined;
let repositoryCacheExpiresAt = 0;

function legacyConfig(): RepositoryConfig[] {
  const repositoryPath = process.env.BLACKTHORN_REPOSITORY_PATH?.trim();
  if (!repositoryPath) return [];
  return [{
    name: "blackthorn-core",
    path: repositoryPath,
    githubUrl: process.env.BLACKTHORN_GITHUB_REPOSITORY_URL?.trim() || "https://github.com/joshlit/blackthorn",
    ref: process.env.BLACKTHORN_GITHUB_REF?.trim(),
  }];
}

function configuredRepositories(): RepositoryConfig[] {
  const configFile = process.env.BLACKTHORN_REPOSITORIES_FILE?.trim();
  const raw = configFile ? fsSync.readFileSync(path.resolve(configFile), "utf8") : process.env.BLACKTHORN_REPOSITORIES_JSON?.trim();
  if (!raw) return legacyConfig();
  const parsed = JSON.parse(raw) as unknown;
  if (!Array.isArray(parsed)) throw new Error("BLACKTHORN_REPOSITORIES_JSON must be a JSON array.");
  return parsed.map((entry) => {
    const value = entry as Partial<RepositoryConfig>;
    if (!value.name?.trim() || !value.path?.trim() || !value.githubUrl?.trim()) {
      throw new Error("Each repository requires name, path, and githubUrl.");
    }
    return { name: value.name.trim(), path: value.path.trim(), githubUrl: value.githubUrl.trim(), ref: value.ref?.trim() };
  });
}

async function resolveRepository(config: RepositoryConfig): Promise<ResolvedRepository> {
  if (!path.isAbsolute(config.path)) throw new Error(`Repository ${config.name} path must be absolute.`);
  const root = await fs.realpath(config.path);
  let commit = config.ref || "HEAD";
  try {
    const result = await run("git", ["-C", root, "rev-parse", "HEAD"], { timeout: 5_000, windowsHide: true });
    commit = result.stdout.trim() || commit;
  } catch {
    // Non-Git documentation directories may use an explicitly configured ref.
  }
  return { ...config, root, commit };
}

export async function listRepositories(): Promise<Array<{ name: string; path: string; githubUrl: string; commit: string }>> {
  return (await resolvedRepositories()).map(({ name, root: repositoryPath, githubUrl, commit }) => ({ name, path: repositoryPath, githubUrl, commit }));
}

async function resolvedRepositories(): Promise<ResolvedRepository[]> {
  if (!repositoryCache || Date.now() >= repositoryCacheExpiresAt) {
    repositoryCache = Promise.all(configuredRepositories().map(resolveRepository));
    repositoryCacheExpiresAt = Date.now() + Math.max(5_000, Number(process.env.BLACKTHORN_REPOSITORY_STATE_CACHE_MS ?? "30000"));
    repositoryCache.catch(() => { repositoryCache = undefined; repositoryCacheExpiresAt = 0; });
  }
  return repositoryCache;
}

async function repositories(): Promise<ResolvedRepository[]> {
  const result = await resolvedRepositories();
  if (!result.length) throw new Error("No Blackthorn repositories are configured.");
  return result;
}

async function repository(name?: string): Promise<ResolvedRepository> {
  const all = await repositories();
  if (!name) return all.find((entry) => entry.name === "blackthorn-core") ?? all[0];
  const match = all.find((entry) => entry.name.toLowerCase() === name.toLowerCase());
  if (!match) throw new Error(`Unknown repository: ${name}.`);
  return match;
}

function githubUrl(repo: ResolvedRepository, relativePath: string, startLine: number, endLine = startLine): string {
  const base = repo.githubUrl.replace(/\.git$/, "").replace(/\/$/, "");
  const ref = encodeURIComponent(repo.commit);
  const encodedPath = relativePath.split("/").map(encodeURIComponent).join("/");
  const anchor = endLine > startLine ? `#L${startLine}-L${endLine}` : `#L${startLine}`;
  return `${base}/blob/${ref}/${encodedPath}${anchor}`;
}

async function safeFile(repo: ResolvedRepository, relativePath: string): Promise<{ absolute: string; relative: string }> {
  if (!relativePath || path.isAbsolute(relativePath) || relativePath.includes("..")) throw new Error("Only repository-relative paths are allowed.");
  const absolute = await fs.realpath(path.join(repo.root, relativePath));
  if (absolute !== repo.root && !absolute.startsWith(`${repo.root}${path.sep}`)) throw new Error("Path escapes the configured repository.");
  const stat = await fs.stat(absolute);
  if (!stat.isFile() || stat.size > 2_000_000) throw new Error("File is not a bounded text file.");
  return { absolute, relative: path.relative(repo.root, absolute).replaceAll("\\", "/") };
}

async function searchOne(repo: ResolvedRepository, query: string) {
  let stdout = "";
  try {
    const result = await run("rg", [
      "--line-number", "--fixed-strings", "--ignore-case", "--no-heading", "--color", "never",
      "--glob", "!**/bin/**", "--glob", "!**/obj/**", "--glob", "!**/node_modules/**", "--glob", "!**/.git/**",
      "--max-count", "3", "--", query, repo.root,
    ], { timeout: 8_000, maxBuffer: 1_000_000, windowsHide: true });
    stdout = result.stdout;
  } catch (error) {
    const failure = error as { code?: number; stdout?: string; killed?: boolean };
    if (failure.killed) throw new Error(`Repository search timed out in ${repo.name}.`);
    if (failure.code !== 1) throw new Error(`Repository search failed in ${repo.name}.`);
    stdout = failure.stdout ?? "";
  }
  const grouped = new Map<string, Array<{ line: number; fragment: string }>>();
  for (const raw of stdout.split(/\r?\n/)) {
    const match = /^(.*?):(\d+):(.*)$/.exec(raw);
    if (!match) continue;
    const relative = path.relative(repo.root, match[1]).replaceAll("\\", "/");
    const entries = grouped.get(relative) ?? [];
    entries.push({ line: Number(match[2]), fragment: match[3].slice(0, 1200) });
    grouped.set(relative, entries);
    if (grouped.size >= 8) break;
  }
  return [...grouped].map(([filePath, matches]) => ({
    repository: repo.name, path: filePath, line: matches[0].line,
    url: githubUrl(repo, filePath, matches[0].line), matches,
  }));
}

export async function searchRepository(query: string, repositoryName?: string) {
  const targets = repositoryName ? [await repository(repositoryName)] : await repositories();
  const settled = await Promise.allSettled(targets.map((repo) => searchOne(repo, query)));
  const results = settled.flatMap((result) => result.status === "fulfilled" ? result.value : []).slice(0, 30);
  const warnings = settled.flatMap((result, index) => result.status === "rejected" ? [`${targets[index].name}: ${result.reason instanceof Error ? result.reason.message : "search failed"}`] : []);
  if (repositoryName && warnings.length) throw new Error(warnings[0]);
  return { results, truncated: results.length >= 30, repositoriesSearched: targets.map((repo) => repo.name), warnings };
}

export async function readRepositoryFile(relativePath: string, startLine: number, endLine: number, repositoryName?: string) {
  const repo = await repository(repositoryName);
  const file = await safeFile(repo, relativePath);
  const content = await fs.readFile(file.absolute, "utf8");
  if (content.includes("\0")) throw new Error("Binary files cannot be read.");
  const lines = content.split(/\r?\n/);
  const actualEnd = Math.min(endLine, lines.length);
  return {
    repository: repo.name, commit: repo.commit, path: file.relative, startLine, endLine: actualEnd,
    totalLines: lines.length, url: githubUrl(repo, file.relative, startLine, actualEnd),
    content: lines.slice(startLine - 1, endLine).map((line, index) => `${startLine + index}: ${line}`).join("\n"),
  };
}

export async function recentRepositoryChanges(repositoryName?: string, limit = 10) {
  const targets = repositoryName ? [await repository(repositoryName)] : await repositories();
  return Promise.all(targets.map(async (repo) => {
    try {
      const result = await run("git", ["-C", repo.root, "log", `-${limit}`, "--date=iso-strict", "--pretty=format:%H%x09%ad%x09%s"], { timeout: 8_000, windowsHide: true });
      return { repository: repo.name, changes: result.stdout.split(/\r?\n/).filter(Boolean).map((line) => {
        const [sha, date, ...subject] = line.split("\t");
        return { sha, date, subject: subject.join("\t"), url: `${repo.githubUrl.replace(/\.git$/, "").replace(/\/$/, "")}/commit/${sha}` };
      }) };
    } catch { return { repository: repo.name, changes: [] }; }
  }));
}

export async function blameRepositoryFile(repositoryName: string, relativePath: string, startLine: number, endLine: number) {
  const repo = await repository(repositoryName);
  const file = await safeFile(repo, relativePath);
  if (endLine < startLine || endLine - startLine > 99) throw new Error("Blame at most 100 consecutive lines.");
  const result = await run("git", ["-C", repo.root, "blame", "--line-porcelain", `-L${startLine},${endLine}`, "--", file.relative], { timeout: 10_000, maxBuffer: 2_000_000, windowsHide: true });
  const records: Array<{ commit: string; author?: string; authorTime?: string; line: number; content?: string; url: string }> = [];
  let current: { commit: string; line: number; author?: string; authorTime?: string } | undefined;
  for (const line of result.stdout.split(/\r?\n/)) {
    const header = /^([0-9a-f]{40}) \d+ (\d+)/.exec(line);
    if (header) { current = { commit: header[1], line: Number(header[2]) }; continue; }
    if (!current) continue;
    if (line.startsWith("author ")) current.author = line.slice(7);
    else if (line.startsWith("author-time ")) current.authorTime = new Date(Number(line.slice(12)) * 1000).toISOString();
    else if (line.startsWith("\t")) {
      records.push({ ...current, content: line.slice(1), url: `${repo.githubUrl.replace(/\.git$/, "").replace(/\/$/, "")}/commit/${current.commit}` });
      current = undefined;
    }
  }
  return { repository: repo.name, path: file.relative, lines: records };
}
