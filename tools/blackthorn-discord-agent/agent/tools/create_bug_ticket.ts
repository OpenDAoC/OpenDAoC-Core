import { defineTool } from "eve/tools";
import { z } from "zod";
import { always } from "eve/tools/approval";
import { postBugTicket } from "../../lib/public-api.js";
import { bugApiBaseUrl, bugApiKey } from "../../lib/configuration.js";

export default defineTool({
  description: "Create a Blackthorn bug ticket only when the user explicitly asks to create/open/file/make one. Never call for discussion or diagnosis alone.",
  inputSchema: z.object({
    title: z.string().trim().min(8).max(100),
    description: z.string().trim().min(20).max(3500),
    priority: z.number().int().min(0).max(3).default(0),
    explicitUserRequest: z.literal(true).describe("Must be true only when the current user explicitly requested ticket creation."),
  }),
  approval: always(),
  async execute({ title, description, priority }) {
    const baseUrl = bugApiBaseUrl();
    const apiKey = bugApiKey();
    if (!apiKey) throw new Error("BLACKTHORN_BTAPI_KEY is not configured; no ticket was created.");
    return postBugTicket(baseUrl, apiKey, { title, description, priority, category: 0, reporterId: "discord-agent", reporterName: "Markjacobs" });
  },
});
