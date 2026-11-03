import { execFile } from "node:child_process";
import fs from "node:fs/promises";
import path from "node:path";
import { promisify } from "node:util";

const run = promisify(execFile);
const defaults = [
  { name: "blackthorn-core", cloneUrl: "https://github.com/daoc-blackthorn/blackthorn.git", githubUrl: "https://github.com/daoc-blackthorn/blackthorn" },
  { name: "bt-launcher", cloneUrl: "https://github.com/daoc-blackthorn/launcher.git", githubUrl: "https://github.com/daoc-blackthorn/launcher" },
  { name: "blackthorn-website", cloneUrl: "https://github.com/daoc-blackthorn/blackthorn-website.git", githubUrl: "https://github.com/daoc-blackthorn/blackthorn-website" },
  { name: "dol-db-editor", cloneUrl: "https://github.com/daoc-blackthorn/dbeditor.git", githubUrl: "https://github.com/daoc-blackthorn/dbeditor" },
  { name: "BTHerald", cloneUrl: "https://github.com/FaFaS/BTHerald.git", githubUrl: "https://github.com/FaFaS/BTHerald" },
  { name: "btclient", cloneUrl: "https://github.com/daoc-blackthorn/btclient.git", githubUrl: "https://github.com/daoc-blackthorn/btclient" },
  { name: "pipelines", cloneUrl: "https://github.com/daoc-blackthorn/pipelines.git", githubUrl: "https://github.com/daoc-blackthorn/pipelines" },
];

const repositoryRoot = path.resolve(process.env.BLACKTHORN_REPOSITORY_ROOT || "/data/repositories");
const outputFile = path.resolve(process.env.BLACKTHORN_REPOSITORIES_FILE || "/data/repositories.json");
const depth = Math.max(1, Math.min(500, Number(process.env.BLACKTHORN_REPOSITORY_GIT_DEPTH || "50")));
const intervalMs = Math.max(60_000, Number(process.env.BLACKTHORN_REPOSITORY_SYNC_MS || "300000"));
const repositories = process.env.BLACKTHORN_REMOTE_REPOSITORIES_JSON
  ? JSON.parse(process.env.BLACKTHORN_REMOTE_REPOSITORIES_JSON)
  : defaults;

function validate(entry) {
  if (!entry || typeof entry.name !== "string" || !/^[A-Za-z0-9._-]+$/.test(entry.name)) throw new Error("Each remote repository needs a safe name.");
  if (typeof entry.cloneUrl !== "string" || !/^https:\/\/github\.com\//.test(entry.cloneUrl)) throw new Error(`Repository ${entry.name} must use an HTTPS GitHub clone URL.`);
  if (typeof entry.githubUrl !== "string" || !/^https:\/\/github\.com\//.test(entry.githubUrl)) throw new Error(`Repository ${entry.name} must use an HTTPS GitHub citation URL.`);
  if (entry.ref !== undefined && (typeof entry.ref !== "string" || !/^[A-Za-z0-9._\/-]+$/.test(entry.ref))) throw new Error(`Repository ${entry.name} has an invalid ref.`);
  return entry;
}

async function git(args, cwd) {
  const gitEnvironment = { ...process.env, GIT_TERMINAL_PROMPT: "0" };
  const githubToken = process.env.GITHUB_TOKEN?.trim() || process.env.GH_TOKEN?.trim();
  if (githubToken) {
    gitEnvironment.GIT_CONFIG_COUNT = "1";
    gitEnvironment.GIT_CONFIG_KEY_0 = "http.https://github.com/.extraHeader";
    gitEnvironment.GIT_CONFIG_VALUE_0 = `Authorization: Basic ${Buffer.from(`x-access-token:${githubToken}`).toString("base64")}`;
  }
  return run("git", args, {
    cwd,
    timeout: 180_000,
    maxBuffer: 5_000_000,
    env: gitEnvironment,
  });
}

async function syncOne(raw) {
  const repository = validate(raw);
  const target = path.join(repositoryRoot, repository.name);
  const marker = path.join(target, ".git", "blackthorn-agent-managed");
  let targetExists = false;
  try {
    const stat = await fs.stat(target);
    if (!stat.isDirectory()) throw new Error(`${target} is not a directory.`);
    targetExists = true;
  } catch (error) {
    if (error?.code !== "ENOENT") throw error;
  }
  if (targetExists) {
    try { await fs.access(marker); }
    catch {
      try {
        const currentOrigin = (await git(["remote", "get-url", "origin"], target)).stdout.trim().replace(/\.git$/, "");
        const expectedOrigin = repository.cloneUrl.replace(/\.git$/, "");
        if (currentOrigin !== expectedOrigin) throw new Error("origin mismatch");
        await fs.writeFile(marker, "Managed by blackthorn-discord-agent.\n", "utf8");
      } catch { throw new Error(`Refusing to modify unmanaged repository directory: ${target}`); }
    }
    await git(["remote", "set-url", "origin", repository.cloneUrl], target);
    await git(["fetch", "--depth", String(depth), "--no-tags", "origin", repository.ref || "HEAD"], target);
    await git(["checkout", "--detach", "--force", "FETCH_HEAD"], target);
  } else {
    await fs.mkdir(repositoryRoot, { recursive: true });
    const args = ["clone", "--depth", String(depth), "--no-tags"];
    if (repository.ref) args.push("--branch", repository.ref);
    args.push(repository.cloneUrl, target);
    try {
      await git(args, repositoryRoot);
      await fs.writeFile(marker, "Managed by blackthorn-discord-agent.\n", "utf8");
    } catch (error) {
      await fs.rm(target, { recursive: true, force: true });
      throw error;
    }
  }
  const { stdout } = await git(["rev-parse", "HEAD"], target);
  return { name: repository.name, path: target, githubUrl: repository.githubUrl, ref: stdout.trim() };
}

async function syncAll() {
  await fs.mkdir(path.dirname(outputFile), { recursive: true });
  const resolved = [];
  for (const repository of repositories) {
    const synced = await syncOne(repository);
    resolved.push(synced);
    console.log(`Repository ready: ${synced.name} @ ${synced.ref.slice(0, 12)}`);
  }
  const temporary = `${outputFile}.tmp`;
  await fs.writeFile(temporary, `${JSON.stringify(resolved, null, 2)}\n`, "utf8");
  await fs.rename(temporary, outputFile);
}

if (process.argv.includes("--watch")) {
  for (;;) {
    await new Promise((resolve) => setTimeout(resolve, intervalMs));
    try { await syncAll(); }
    catch (error) { console.error("Repository refresh failed; retaining the last good checkouts.", error); }
  }
} else await syncAll();
