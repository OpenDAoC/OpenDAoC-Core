import { defineTool } from "eve/tools";
import { z } from "zod";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";
import { postInternalBugTicketNote } from "../../lib/public-api.js";
import { formatInternalTriageNote } from "../../lib/ticket-triage.js";

const relationshipSchema = z.object({
  ticketId: z.string().trim().min(1).max(80),
  reason: z.string().trim().min(10).max(300),
});

export default defineTool({
  description: "Store one evidence-backed Markjacobs root-cause analysis in a bug ticket's staff-only internal notes. Administrators only. This never creates a player-visible comment, Discord post, or reporter notification.",
  inputSchema: z.object({
    ticketId: z.string().trim().min(1).max(80),
    note: z.string().trim().min(80).max(3000),
    evidenceUrls: z.array(z.string().url()).min(1).max(6).describe("Exact GitHub source URLs supporting the analysis."),
    duplicates: z.array(relationshipSchema).max(5).default([]).describe("Tickets describing the same defect and expected fix."),
    sameRootCause: z.array(relationshipSchema).max(10).default([]).describe("Distinct tickets caused by the same underlying mechanism. Do not repeat duplicates here."),
    explicitUserRequest: z.literal(true),
  }),
  async execute({ ticketId, note, evidenceUrls, duplicates, sameRootCause }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required.");
    const githubEvidence = evidenceUrls.filter((url) => /^https:\/\/github\.com\//i.test(url));
    if (!githubEvidence.length || !githubEvidence.every((url) => note.includes(url))) throw new Error("The internal note must include every supplied GitHub evidence URL.");
    const finalNote = formatInternalTriageNote(note, duplicates, sameRootCause);
    if (finalNote.length > 3500) throw new Error("The internal note and related-ticket findings must fit within 3,500 characters.");
    const apiKey = bugApiKey();
    if (!apiKey) throw new Error("BLACKTHORN_BTAPI_KEY is not configured.");
    return postInternalBugTicketNote(bugApiBaseUrl(), apiKey, ticketId, finalNote);
  },
});
