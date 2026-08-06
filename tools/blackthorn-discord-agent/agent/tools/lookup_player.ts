import { defineTool } from "eve/tools";
import { z } from "zod";
import { lookupPlayerReport } from "../../lib/reports.js";

export default defineTool({
  description: "Look up a Blackthorn player character and every character on the same account using one parameterized read-only query. Never exposes the account identifier.",
  inputSchema: z.object({ characterName: z.string().trim().min(1).max(48) }),
  async execute({ characterName }) { return lookupPlayerReport(characterName); },
});
