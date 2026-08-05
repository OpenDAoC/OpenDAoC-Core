export type AgentIntent = "online_players" | "player_lookup" | "quest_leaderboard" | "deployment" | "recent_changes" | "bug_ticket" | "server_health" | "runtime_metrics" | "code_or_mechanic" | "general";

const routes: Array<{ intent: AgentIntent; pattern: RegExp; tool: string }> = [
  { intent: "bug_ticket", pattern: /\b(?:create|open|file|make)\b[\s\S]{0,30}\b(?:bug|ticket|report)\b/i, tool: "create_bug_ticket" },
  { intent: "online_players", pattern: /\b(?:online|player\s*count|current\s+population|how\s+many\s+players)\b/i, tool: "get_online_player_count" },
  { intent: "quest_leaderboard", pattern: /\b(?:(?:quest|completed).{0,40}(?:leaderboard|most|top|today)|(?:top|most|leaderboard|who).{0,40}(?:quest|completed))\b/i, tool: "quest_completion_leaderboard" },
  { intent: "deployment", pattern: /\b(?:deployed|deployment|release|version|pipeline)\b/i, tool: "get_deployment_status" },
  { intent: "recent_changes", pattern: /\b(?:recent\s+changes|what\s+changed|latest\s+commits?|recent\s+commits?)\b/i, tool: "recent_changes" },
  { intent: "server_health", pattern: /\b(?:server\s+health|service\s+health|api\s+health|is\s+(?:the\s+)?(?:server|api)\s+(?:up|down))\b/i, tool: "get_server_health" },
  { intent: "runtime_metrics", pattern: /\b(?:tps|tick\s+(?:latency|time)|gc\s+pressure|thread\s*pool|runtime\s+performance|server\s+performance)\b/i, tool: "get_runtime_metrics" },
  { intent: "player_lookup", pattern: /\b(?:other\s+characters?|alts?|realm\s*rank|player\s+(?:lookup|details?|info(?:rmation)?)|character\s+(?:lookup|details?|info(?:rmation)?))\b/i, tool: "lookup_player" },
  { intent: "code_or_mechanic", pattern: /\b(?:code|implementation|mechanic|how\s+does|where\s+is|brain|service|class|method)\b/i, tool: "lookup_game_mechanic" },
];

export function routeIntent(prompt: string): { intent: AgentIntent; requiredTool?: string; directive?: string } {
  const route = routes.find((candidate) => candidate.pattern.test(prompt));
  if (!route) return { intent: "general" };
  const directive = route.intent === "bug_ticket"
    ? "Deterministic route: call `find_similar_bug_tickets` first, then search the relevant repositories to identify likely components and evidence. If there is no likely duplicate, call `create_bug_ticket`; ticket creation requires explicit approval."
    : `Deterministic route: call the \`${route.tool}\` tool before answering this request.`;
  return { intent: route.intent, requiredTool: route.tool, directive };
}
