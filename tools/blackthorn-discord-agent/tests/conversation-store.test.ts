import test from "node:test";
import assert from "node:assert/strict";
import { appendConversationMessage, conversationContext, resolveConversation } from "../lib/conversation-store.js";

test("persists and follows Discord reply chains", () => {
  const nonce = `${Date.now()}-${Math.random()}`;
  const chain = resolveConversation(`channel-${nonce}`, `user-${nonce}`);
  appendConversationMessage({ chainId: chain, role: "user", authorId: "u", content: "Does BAF enable assisting?", discordMessageId: `q-${nonce}` });
  appendConversationMessage({ chainId: chain, role: "assistant", authorId: "bot", content: "BAF controls backup assist.", discordMessageId: `a-${nonce}` });
  assert.equal(resolveConversation(`channel-${nonce}`, `user-${nonce}`, `a-${nonce}`), chain);
  assert.deepEqual(conversationContext(chain).map((message) => message.content), ["Does BAF enable assisting?", "BAF controls backup assist."]);
});
