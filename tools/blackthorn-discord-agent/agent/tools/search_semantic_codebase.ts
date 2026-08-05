import { defineTool } from "eve/tools";
import { z } from "zod";
import { hybridRepositorySearch } from "../../lib/repository-index.js";

export default defineTool({
  description: "Hybrid full-text, symbol, and embedding search across the persistent Blackthorn repository index. Use for conceptual code questions or when literal search does not find the implementation.",
  inputSchema: z.object({ query: z.string().trim().min(3).max(300), limit: z.number().int().min(1).max(20).default(10) }),
  async execute({ query, limit }) { return hybridRepositorySearch(query, limit); },
});
