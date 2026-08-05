import { defineChannel, GET } from "eve/channels";
import { operationalSummary, prometheusMetrics } from "../../lib/observability.js";
import { conversationStats } from "../../lib/conversation-store.js";
import { repositoryIndexStatus } from "../../lib/repository-index.js";

function authorized(request: Request): boolean {
  const expected = process.env.BLACKTHORN_AGENT_METRICS_TOKEN?.trim();
  return Boolean(expected && request.headers.get("authorization") === `Bearer ${expected}`);
}

export default defineChannel({
  routes: [
    GET("/dashboard", async (request) => authorized(request)
      ? Response.json({ status: "ready", model: process.env.OPENAI_MODEL ?? "gpt-5.6-luna", uptimeSeconds: Math.round(process.uptime()), operations: operationalSummary(), conversations: conversationStats(), repositoryIndex: repositoryIndexStatus() })
      : new Response("Unauthorized", { status: process.env.BLACKTHORN_AGENT_METRICS_TOKEN ? 401 : 503 })),
    GET("/metrics", async (request) => authorized(request)
      ? new Response(prometheusMetrics(), { headers: { "Content-Type": "text/plain; version=0.0.4; charset=utf-8" } })
      : new Response("Unauthorized", { status: process.env.BLACKTHORN_AGENT_METRICS_TOKEN ? 401 : 503 })),
  ],
});
