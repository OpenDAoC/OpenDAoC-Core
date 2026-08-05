import { defineTool } from "eve/tools";
import { z } from "zod";
import { queryDailyQuestLeaderboard } from "../../lib/database.js";

export default defineTool({
  description: "Return today's Blackthorn quest-completion leaderboard across all three quest persistence systems. Always use this tool for daily/today quest completion counts or rankings instead of constructing ad hoc SQL.",
  inputSchema: z.object({
    limit: z.number().int().min(1).max(25).default(10),
  }),
  async execute({ limit }) {
    return queryDailyQuestLeaderboard(limit);
  },
});
