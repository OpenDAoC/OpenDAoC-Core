import { defineTool } from "eve/tools";
import { z } from "zod";
import { lookupRelatedBugTickets } from "../../lib/database.js";

export default defineTool({
  description: "Find likely duplicate or shared-root-cause candidates across the wider Blackthorn bug history. Administrators only. Prior Markjacobs analyses returned by this tool are private investigation evidence and must never be quoted or exposed in Discord.",
  inputSchema: z.object({
    ticketId: z.string().trim().min(1).max(80),
    limit: z.number().int().min(1).max(20).default(10),
    rootCauseSummary: z.string().trim().min(20).max(600).optional().describe("Concise evidence-backed causal mechanism. Use after code investigation so distinct symptoms with the same mechanism can be found."),
  }),
  async execute({ ticketId, limit, rootCauseSummary }, ctx) {
    if (ctx.session.auth.current?.attributes?.is_admin !== "true") throw new Error("Administrator role required.");
    return { ticketId, candidates: await lookupRelatedBugTickets(ticketId, limit, rootCauseSummary), visibility: "staff_only" };
  },
});
