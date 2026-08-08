import { defineTool } from "eve/tools";
import { z } from "zod";
import { findSimilarBugTickets } from "../../lib/public-api.js";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";

export default defineTool({
  description: "Search open Blackthorn bug tickets for possible duplicates before creating a new ticket. Returns only safe ticket metadata, not descriptions or comments.",
  inputSchema: z.object({ query: z.string().trim().min(5).max(500) }),
  async execute({ query }) {
    const apiKey = bugApiKey();
    if (!apiKey) throw new Error("BLACKTHORN_BTAPI_KEY is not configured.");
    return { matches: await findSimilarBugTickets(bugApiBaseUrl(), apiKey, query) };
  },
});
