import { defineTool } from "eve/tools";
import { z } from "zod";
import { checkPublicHealth } from "../../lib/public-api.js";

const defaultEndpoints = [
  { name: "game-stats", url: "https://game-prod.blackthorn-daoc.com/api/stats" },
  { name: "legion", url: "https://legion.blackthorn-daoc.com" },
];

export default defineTool({
  description: "Check current Blackthorn public service health and latency. Use for server/API/service health questions.",
  inputSchema: z.object({}),
  async execute() {
    const configured = process.env.BLACKTHORN_HEALTH_ENDPOINTS_JSON?.trim();
    const endpoints = configured ? z.array(z.object({ name: z.string(), url: z.string().url() })).parse(JSON.parse(configured)) : defaultEndpoints;
    return checkPublicHealth(endpoints);
  },
});
