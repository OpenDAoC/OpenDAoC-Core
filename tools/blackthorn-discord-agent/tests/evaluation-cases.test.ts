import test from "node:test";
import assert from "node:assert/strict";
import { routeIntent } from "../lib/intent-router.js";

const evaluations = [
  { prompt: "How many players are online right now?", tool: "get_online_player_count" },
  { prompt: "Show me Empty's alts", tool: "lookup_player" },
  { prompt: "Who completed the most quests today?", tool: "quest_completion_leaderboard" },
  { prompt: "Which commit is deployed?", tool: "get_deployment_status" },
  { prompt: "Is the API down?", tool: "get_server_health" },
  { prompt: "Are TPS or the thread pool under pressure?", tool: "get_runtime_metrics" },
  { prompt: "Where is BAF implemented in the brain code?", tool: "lookup_game_mechanic" },
];

for (const evaluation of evaluations) test(`evaluation routes: ${evaluation.prompt}`, () => assert.equal(routeIntent(evaluation.prompt).requiredTool, evaluation.tool));
