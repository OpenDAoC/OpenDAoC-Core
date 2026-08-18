import { defineTool } from "eve/tools";
import { z } from "zod";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";
import { fetchPendingBugTickets } from "../../lib/public-api.js";
import { lookupPendingBugTickets } from "../../lib/database.js";

export default defineTool({
  description: "Load recent open Blackthorn bug tickets that do not yet have a Markjacobs staff-only root-cause note. Administrators only. Returns ticket evidence and public comments for triage, but never exposes internal notes.",
  inputSchema: z.object({ limit: z.number().int().min(1).max(10).default(3), includeTriaged: z.boolean().default(false) }),
  async execute({ limit, includeTriaged }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required.");
    const apiKey = bugApiKey();
    if (!apiKey) throw new Error("BLACKTHORN_BTAPI_KEY is not configured.");
    try {
      return { source: "protected_api", tickets: await fetchPendingBugTickets(bugApiBaseUrl(), apiKey, { limit, includeTriaged }) };
    } catch (error) {
      if (includeTriaged) throw error;
      return { source: "readonly_database_fallback", tickets: await lookupPendingBugTickets(limit), warning: "The protected queue API was unavailable; used the equivalent read-only production query." };
    }
  },
});
