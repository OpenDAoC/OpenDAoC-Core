import { defineTool } from "eve/tools";
import { z } from "zod";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";
import { postInternalBugTicketNote } from "../../lib/public-api.js";

export default defineTool({
  description: "Store one evidence-backed Markjacobs root-cause analysis in a bug ticket's staff-only internal notes. Administrators only. This never creates a player-visible comment, Discord post, or reporter notification.",
  inputSchema: z.object({
    ticketId: z.string().trim().min(1).max(80),
    note: z.string().trim().min(80).max(3500),
    evidenceUrls: z.array(z.string().url()).min(1).max(6).describe("Exact GitHub source URLs supporting the analysis."),
    explicitUserRequest: z.literal(true),
  }),
  async execute({ ticketId, note, evidenceUrls }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required.");
    const githubEvidence = evidenceUrls.filter((url) => /^https:\/\/github\.com\//i.test(url));
    if (!githubEvidence.length || !githubEvidence.every((url) => note.includes(url))) throw new Error("The internal note must include every supplied GitHub evidence URL.");
    const apiKey = bugApiKey();
    if (!apiKey) throw new Error("BLACKTHORN_BTAPI_KEY is not configured.");
    return postInternalBugTicketNote(bugApiBaseUrl(), apiKey, ticketId, note);
  },
});
