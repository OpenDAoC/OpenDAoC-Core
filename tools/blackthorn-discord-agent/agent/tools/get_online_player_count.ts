import { defineTool } from "eve/tools";
import { z } from "zod";
import { fetchOnlineStats } from "../../lib/public-api.js";

export default defineTool({
  description: "Get the current live Blackthorn online player count, including Albion, Midgard, Hibernia, and the overall total. Always use this tool when someone asks who/how many are online, the online count, current population, or player count.",
  inputSchema: z.object({}),
  async execute() { return fetchOnlineStats(); },
});
