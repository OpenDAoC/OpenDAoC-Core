import { defineTool } from "eve/tools";
import { z } from "zod";
import { conversationStats } from "../../lib/conversation-store.js";
import { operationalSummary } from "../../lib/observability.js";
import { listRepositories } from "../../lib/local-repository.js";
import { repositoryIndexStatus } from "../../lib/repository-index.js";

export default defineTool({
  description: "Return safe aggregate status for this Blackthorn agent: model, uptime, repositories, conversation counts, and 24-hour request/tool health. Contains no logs or user content.",
  inputSchema: z.object({}),
  async execute() {
    const repositories = await listRepositories();
    return {
      model: process.env.OPENAI_MODEL ?? "gpt-5.6-luna", uptimeSeconds: Math.round(process.uptime()),
      repositories: repositories.map(({ name, commit }) => ({ name, commit })),
      repositoryIndex: repositoryIndexStatus(),
      conversations: conversationStats(), operations: operationalSummary(),
    };
  },
});
