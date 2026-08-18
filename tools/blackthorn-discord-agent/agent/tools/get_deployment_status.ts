import { defineTool } from "eve/tools";
import { z } from "zod";
import fs from "node:fs/promises";
import path from "node:path";
import { listRepositories } from "../../lib/local-repository.js";

export default defineTool({
  description: "Summarize locally checked-out Blackthorn component versions and commits for deployment/release questions. This reports repository state, not proof that production deployed it.",
  inputSchema: z.object({}),
  async execute() {
    const repositories = await listRepositories();
    const githubToken = process.env.GITHUB_TOKEN?.trim() ?? process.env.GH_TOKEN?.trim();
    const headers: Record<string, string> = { Accept: "application/vnd.github+json", "User-Agent": "blackthorn-discord-agent" };
    if (githubToken) headers.Authorization = `Bearer ${githubToken}`;
    const components = await Promise.all(repositories.map(async (repository) => {
      let version: string | undefined;
      for (const relative of ["package.json", "src-tauri/tauri.conf.json", "cef/manifest.json"]) {
        try {
          const parsed = JSON.parse(await fs.readFile(path.join(repository.path, relative), "utf8")) as { version?: string };
          if (parsed.version) { version = parsed.version; break; }
        } catch { /* Component does not use this manifest. */ }
      }
      const match = /github\.com\/([^/]+)\/([^/]+?)(?:\.git)?$/.exec(repository.githubUrl);
      let remoteHead: string | undefined;
      let latestWorkflow: Record<string, unknown> | undefined;
      if (match) {
        try {
          const [commitResponse, workflowResponse] = await Promise.all([
            fetch(`https://api.github.com/repos/${match[1]}/${match[2]}/commits?per_page=1`, { headers, signal: AbortSignal.timeout(8_000) }),
            fetch(`https://api.github.com/repos/${match[1]}/${match[2]}/actions/runs?per_page=1`, { headers, signal: AbortSignal.timeout(8_000) }),
          ]);
          if (commitResponse.ok) remoteHead = ((await commitResponse.json()) as Array<{ sha: string }>)[0]?.sha;
          if (workflowResponse.ok) {
            const run = ((await workflowResponse.json()) as { workflow_runs?: Array<{ name: string; status: string; conclusion: string | null; html_url: string; head_sha: string; updated_at: string }> }).workflow_runs?.[0];
            if (run) latestWorkflow = run;
          }
        } catch { /* GitHub status is supplemental to local state. */ }
      }
      return { repository: repository.name, localCommit: repository.commit, remoteHead, version, latestWorkflow, source: `${repository.githubUrl.replace(/\.git$/, "")}/commit/${repository.commit}` };
    }));
    const liveArtifacts: Record<string, unknown> = {};
    try { const response = await fetch(`${process.env.BLACKTHORN_API_BASE_URL?.replace(/\/$/, "") ?? "https://game-prod.blackthorn-daoc.com/api"}/agent/version`, { signal: AbortSignal.timeout(8_000) }); if (response.ok) liveArtifacts.gameServer = await response.json(); } catch {}
    try { const response = await fetch("https://blackthorn.b-cdn.net/version.txt", { signal: AbortSignal.timeout(8_000) }); if (response.ok) liveArtifacts.launcherVersion = (await response.text()).trim(); } catch {}
    try { const response = await fetch("https://client.blackthorn-daoc.com/cef/manifest.json", { signal: AbortSignal.timeout(8_000) }); if (response.ok) liveArtifacts.cefRuntime = await response.json(); } catch {}
    const configuredEndpoints = process.env.BLACKTHORN_VERSION_ENDPOINTS_JSON?.trim();
    if (configuredEndpoints) {
      const endpoints = z.array(z.object({ name: z.string().min(1), url: z.string().url() })).parse(JSON.parse(configuredEndpoints));
      liveArtifacts.services = await Promise.all(endpoints.map(async ({ name, url }) => {
        try {
          const response = await fetch(url, { signal: AbortSignal.timeout(8_000) });
          return response.ok ? { name, url, deployed: await response.json() } : { name, url, error: `HTTP ${response.status}` };
        } catch (error) { return { name, url, error: error instanceof Error ? error.message : String(error) }; }
      }));
    }
    return { components, liveArtifacts, limitation: "Workflow and CDN manifests are live evidence; a repository head alone does not prove production deployment." };
  },
});
