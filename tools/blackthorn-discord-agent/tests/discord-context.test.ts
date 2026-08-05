import test from "node:test";
import assert from "node:assert/strict";
import { buildContextualPrompt } from "../lib/discord-context.js";

test("a terse reply keeps persisted and directly referenced BAF context", () => {
  const prompt = buildContextualPrompt(
    "check the brain code u nooba",
    { author: { username: "Markjacobs" }, content: "BAF controls backup-assist behavior." },
    "<recent_discord_conversation>\nuser: does BAF make a mob baf?\nassistant: BAF controls backup-assist behavior.\n</recent_discord_conversation>",
    "Deterministic route: call the `lookup_game_mechanic` tool before answering this request.",
  );
  assert.match(prompt, /does BAF make a mob baf/);
  assert.match(prompt, /BAF controls backup-assist/);
  assert.match(prompt, /lookup_game_mechanic/);
  assert.match(prompt, /check the brain code/);
});
