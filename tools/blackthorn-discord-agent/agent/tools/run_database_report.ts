import { defineTool } from "eve/tools";
import { z } from "zod";
import { databaseReportNames, runDatabaseReport } from "../../lib/database-reports.js";

export default defineTool({
  description: "Run an allowlisted, parameterized, audited read-only Blackthorn database report. Prefer this over arbitrary SQL.",
  inputSchema: z.object({
    report: z.enum(databaseReportNames),
    characterName: z.string().trim().min(1).max(64).optional(),
    limit: z.number().int().min(1).max(25).optional(),
  }),
  async execute({ report, ...parameters }) { return runDatabaseReport(report, parameters); },
});
