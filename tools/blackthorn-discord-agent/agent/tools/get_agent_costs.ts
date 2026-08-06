import { defineTool } from "eve/tools";
import { z } from "zod";
import { costSummary } from "../../lib/observability.js";

export default defineTool({
  description: "Return safe aggregate OpenAI token and estimated-cost telemetry, broken down by operation and day. Contains no prompts or user content.",
  inputSchema: z.object({ days: z.number().int().min(1).max(30).default(7) }),
  async execute({ days }) {
    return costSummary(days);
  },
});
