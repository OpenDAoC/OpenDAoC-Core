import { defineTool } from "eve/tools";
import { z } from "zod";
import { forgetConversation } from "../../lib/conversation-store.js";

export default defineTool({
  description: "Forget the authenticated Discord user's saved conversation context in the current channel.",
  inputSchema: z.object({ confirm: z.literal(true) }),
  async execute(_input, ctx) {
    const auth = ctx.session.auth.current;
    const rawChannelId = auth?.attributes?.channel_id;
    const channelId = typeof rawChannelId === "string" ? rawChannelId : rawChannelId?.[0];
    if (!auth?.principalId || !channelId) throw new Error("Discord conversation context is unavailable.");
    return { forgotten: forgetConversation(channelId, auth.principalId) };
  },
});
