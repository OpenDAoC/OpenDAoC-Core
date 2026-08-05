import test from "node:test";
import assert from "node:assert/strict";
import { routeIntent } from "../lib/intent-router.js";

const cases = [
  ["how many are online?", "get_online_player_count"],
  ["show Empty's other characters", "lookup_player"],
  ["top quest completions today", "quest_completion_leaderboard"],
  ["what version is deployed?", "get_deployment_status"],
  ["create a bug ticket for this", "create_bug_ticket"],
  ["is the server health okay?", "get_server_health"],
  ["what is the server TPS and GC pressure?", "get_runtime_metrics"],
] as const;
for (const [prompt, tool] of cases) test(`routes ${prompt}`, () => assert.equal(routeIntent(prompt).requiredTool, tool));
test("does not turn diagnosis into a bug write", () => assert.notEqual(routeIntent("is this a bug?").requiredTool, "create_bug_ticket"));
