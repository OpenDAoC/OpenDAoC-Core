import { defineTool } from "eve/tools";
import { z } from "zod";
import { searchRepository } from "../../lib/local-repository.js";

export default defineTool({
  description: "Locate implementation evidence for a Blackthorn game mechanic across every configured repository. Returns exact commit-pinned source links; read the strongest files before answering.",
  inputSchema: z.object({ terms: z.array(z.string().trim().min(2).max(100)).min(1).max(5) }),
  async execute({ terms }) {
    return { searches: await Promise.all(terms.map(async (term) => ({ term, ...await searchRepository(term) }))) };
  },
});
