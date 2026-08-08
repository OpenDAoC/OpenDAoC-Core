import { defineTool } from "eve/tools";
import { z } from "zod";
import { activeConversationInfo } from "../../lib/conversation-store.js";

export default defineTool({
  description: "Show the authenticated Discord user's active conversation context metadata without exposing message contents.",
  inputSchema: z.object({}),
  async execute(_input, ctx) {
    const auth = ctx.session.auth.current;
    const rawChannelId = auth?.attributes?.channel_id;
    const channelId = typeof rawChannelId === "string" ? rawChannelId : rawChannelId?.[0];
    if (!auth?.principalId || !channelId) throw new Error("Discord conversation context is unavailable.");
    return activeConversationInfo(channelId, auth.principalId);
  },
});
