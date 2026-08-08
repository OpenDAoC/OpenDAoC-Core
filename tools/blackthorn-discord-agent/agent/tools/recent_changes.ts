import { defineTool } from "eve/tools";
import { z } from "zod";
import { listRepositories, recentRepositoryChanges } from "../../lib/local-repository.js";

export default defineTool({
  description: "Return recent local Git commits with exact GitHub links across all configured Blackthorn repositories or one named repository.",
  inputSchema: z.object({ repository: z.string().trim().min(1).max(80).optional(), limit: z.number().int().min(1).max(25).default(10) }),
  async execute({ repository, limit }) {
    const local = await recentRepositoryChanges(repository, limit);
    const configured = (await listRepositories()).filter((entry) => !repository || entry.name.toLowerCase() === repository.toLowerCase());
    const token = process.env.GITHUB_TOKEN?.trim() ?? process.env.GH_TOKEN?.trim();
    const headers: Record<string, string> = { Accept: "application/vnd.github+json", "User-Agent": "blackthorn-discord-agent" };
    if (token) headers.Authorization = `Bearer ${token}`;
    const mergedPullRequests = (await Promise.all(configured.map(async (entry) => {
      const match = /github\.com\/([^/]+)\/([^/]+?)(?:\.git)?$/.exec(entry.githubUrl);
      if (!match) return [];
      try {
        const response = await fetch(`https://api.github.com/repos/${match[1]}/${match[2]}/pulls?state=closed&sort=updated&direction=desc&per_page=${limit}`, { headers, signal: AbortSignal.timeout(8_000) });
        if (!response.ok) return [];
        const pulls = await response.json() as Array<{ number: number; title: string; html_url: string; merged_at: string | null; user?: { login?: string }; merge_commit_sha?: string }>;
        return pulls.filter((pull) => pull.merged_at).map((pull) => ({ repository: entry.name, number: pull.number, title: pull.title, url: pull.html_url, mergedAt: pull.merged_at, author: pull.user?.login, commit: pull.merge_commit_sha }));
      } catch { return []; }
    }))).flat().sort((a, b) => String(b.mergedAt).localeCompare(String(a.mergedAt))).slice(0, limit);
    return { repositories: local, mergedPullRequests };
  },
});
