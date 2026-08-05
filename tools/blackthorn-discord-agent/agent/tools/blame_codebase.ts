import { defineTool } from "eve/tools";
import { z } from "zod";
import { blameRepositoryFile } from "../../lib/local-repository.js";

export default defineTool({
  description: "Show Git blame metadata and exact commit links for a bounded source range in a configured Blackthorn repository. Use when asked who/when/why code changed.",
  inputSchema: z.object({ repository: z.string().trim().min(1).max(80), path: z.string().trim().min(1).max(500), startLine: z.number().int().min(1), endLine: z.number().int().min(1) }),
  async execute({ repository, path, startLine, endLine }) { return blameRepositoryFile(repository, path, startLine, endLine); },
});
