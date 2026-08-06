import { defineTool } from "eve/tools";
import { z } from "zod";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";

export default defineTool({
  description: "Get a live, authenticated Blackthorn server runtime snapshot including TPS, clients, memory, GC, and thread-pool pressure.",
  inputSchema: z.object({}),
  async execute() {
    const key = bugApiKey();
    if (!key) throw new Error("BLACKTHORN_BTAPI_KEY is not configured.");
    const response = await fetch(`${bugApiBaseUrl()}/agent/runtime`, { headers: { BTAPI_KEY: key }, signal: AbortSignal.timeout(8_000) });
    if (!response.ok) throw new Error(`Runtime metrics endpoint returned HTTP ${response.status}. It may not be deployed yet.`);
    return { ...(await response.json() as Record<string, unknown>), source: `${bugApiBaseUrl()}/agent/runtime` };
  },
});
