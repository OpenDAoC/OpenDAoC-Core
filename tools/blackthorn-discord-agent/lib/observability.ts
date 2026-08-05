import { DatabaseSync } from "node:sqlite";
import fs from "node:fs";
import path from "node:path";
import { randomUUID } from "node:crypto";
import { createHash } from "node:crypto";

const directory = path.join(process.cwd(), ".eve");
fs.mkdirSync(directory, { recursive: true });
const database = new DatabaseSync(path.join(directory, "blackthorn-agent.sqlite"));
database.exec(`
  CREATE TABLE IF NOT EXISTS agent_requests (
    request_id TEXT PRIMARY KEY, channel_kind TEXT NOT NULL, channel_id TEXT NOT NULL,
    principal_id TEXT NOT NULL, intent TEXT, status TEXT NOT NULL, started_at TEXT NOT NULL,
    completed_at TEXT, latency_ms INTEGER, error_code TEXT
  );
  CREATE TABLE IF NOT EXISTS agent_tool_events (
    id INTEGER PRIMARY KEY AUTOINCREMENT, request_id TEXT, session_id TEXT, tool_name TEXT NOT NULL,
    status TEXT NOT NULL, duration_ms INTEGER, occurred_at TEXT NOT NULL
  );
  CREATE TABLE IF NOT EXISTS database_query_audit (
    id INTEGER PRIMARY KEY AUTOINCREMENT, query_hash TEXT NOT NULL, status TEXT NOT NULL,
    row_count INTEGER, duration_ms INTEGER, occurred_at TEXT NOT NULL
  );
  CREATE TABLE IF NOT EXISTS model_usage (
    id INTEGER PRIMARY KEY AUTOINCREMENT, model TEXT NOT NULL, input_tokens INTEGER NOT NULL,
    output_tokens INTEGER NOT NULL, cache_read_tokens INTEGER NOT NULL, estimated_cost_usd REAL,
    occurred_at TEXT NOT NULL
  );
`);

export function startRequest(channelKind: string, channelId: string, principalId: string, intent?: string): string {
  const requestId = randomUUID();
  database.prepare("INSERT INTO agent_requests(request_id, channel_kind, channel_id, principal_id, intent, status, started_at) VALUES (?, ?, ?, ?, ?, 'running', ?)")
    .run(requestId, channelKind, channelId, principalId, intent ?? null, new Date().toISOString());
  return requestId;
}

export function finishRequest(requestId: string, status: "completed" | "failed", errorCode?: string): void {
  const row = database.prepare("SELECT started_at FROM agent_requests WHERE request_id = ?").get(requestId) as { started_at?: string } | undefined;
  const completedAt = new Date();
  const latency = row?.started_at ? completedAt.getTime() - new Date(row.started_at).getTime() : undefined;
  database.prepare("UPDATE agent_requests SET status = ?, completed_at = ?, latency_ms = ?, error_code = ? WHERE request_id = ?")
    .run(status, completedAt.toISOString(), latency ?? null, errorCode ?? null, requestId);
}

export function recordToolEvent(sessionId: string, toolName: string, status: string, durationMs?: number): void {
  database.prepare("INSERT INTO agent_tool_events(session_id, tool_name, status, duration_ms, occurred_at) VALUES (?, ?, ?, ?, ?)")
    .run(sessionId, toolName, status, durationMs ?? null, new Date().toISOString());
}

export function operationalSummary() {
  const requests = database.prepare(`SELECT COUNT(*) total, SUM(status='failed') failed, ROUND(AVG(latency_ms)) average_latency_ms FROM agent_requests WHERE started_at >= ?`).get(new Date(Date.now() - 86_400_000).toISOString());
  const latencies = (database.prepare(`SELECT latency_ms FROM agent_requests WHERE started_at >= ? AND latency_ms IS NOT NULL ORDER BY latency_ms`).all(new Date(Date.now() - 86_400_000).toISOString()) as Array<{ latency_ms: number }>).map((row) => row.latency_ms);
  const percentile = (p: number) => latencies.length ? latencies[Math.min(latencies.length - 1, Math.floor((latencies.length - 1) * p))] : null;
  const tools = database.prepare(`SELECT tool_name, COUNT(*) calls, SUM(status='failed') failures FROM agent_tool_events WHERE occurred_at >= ? GROUP BY tool_name ORDER BY calls DESC LIMIT 20`).all(new Date(Date.now() - 86_400_000).toISOString());
  const modelUsage = database.prepare(`SELECT SUM(input_tokens) input_tokens, SUM(output_tokens) output_tokens, SUM(cache_read_tokens) cache_read_tokens, ROUND(SUM(estimated_cost_usd),4) estimated_cost_usd FROM model_usage WHERE occurred_at >= ?`).get(new Date(Date.now() - 86_400_000).toISOString());
  const requestData = requests as { total?: number; failed?: number; average_latency_ms?: number };
  const total = Number(requestData.total ?? 0), failed = Number(requestData.failed ?? 0);
  return {
    period: "last 24 hours", requests: { ...requestData, failureRate: total ? failed / total : 0, p50LatencyMs: percentile(0.5), p95LatencyMs: percentile(0.95), p99LatencyMs: percentile(0.99) },
    tools, modelUsage,
    alerts: [total >= 5 && failed / total > 0.1 ? "Request failure rate is above 10%." : null, percentile(0.95) !== null && percentile(0.95)! > 60_000 ? "P95 response latency is above 60 seconds." : null].filter(Boolean),
  };
}

export function recordModelUsage(model: string, usage: { inputTokens?: number; outputTokens?: number; cacheReadTokens?: number }): void {
  const input = usage.inputTokens ?? 0, output = usage.outputTokens ?? 0, cacheRead = usage.cacheReadTokens ?? 0;
  const inputRate = Number(process.env.OPENAI_INPUT_COST_PER_MILLION ?? "0");
  const outputRate = Number(process.env.OPENAI_OUTPUT_COST_PER_MILLION ?? "0");
  const cacheRate = Number(process.env.OPENAI_CACHE_READ_COST_PER_MILLION ?? String(inputRate));
  const nonCachedInput = Math.max(0, input - cacheRead);
  const estimatedCost = (nonCachedInput * inputRate + cacheRead * cacheRate + output * outputRate) / 1_000_000;
  database.prepare("INSERT INTO model_usage(model,input_tokens,output_tokens,cache_read_tokens,estimated_cost_usd,occurred_at) VALUES(?,?,?,?,?,?)")
    .run(model, input, output, cacheRead, estimatedCost || null, new Date().toISOString());
}

export function recentOperationalFailures(limit = 20) {
  return database.prepare("SELECT request_id, channel_kind, intent, started_at, latency_ms, error_code FROM agent_requests WHERE status='failed' ORDER BY started_at DESC LIMIT ?").all(limit);
}

export function auditDatabaseQuery(sql: string, status: "completed" | "failed", rowCount?: number, durationMs?: number): void {
  const hash = createHash("sha256").update(sql).digest("hex");
  database.prepare("INSERT INTO database_query_audit(query_hash, status, row_count, duration_ms, occurred_at) VALUES (?, ?, ?, ?, ?)")
    .run(hash, status, rowCount ?? null, durationMs ?? null, new Date().toISOString());
}

export function prometheusMetrics(): string {
  const summary = operationalSummary();
  const requests = summary.requests as { total?: number; failed?: number; average_latency_ms?: number; p50LatencyMs?: number | null; p95LatencyMs?: number | null; p99LatencyMs?: number | null };
  const lines = [
    "# HELP blackthorn_agent_requests_total Requests handled in the last 24 hours.",
    "# TYPE blackthorn_agent_requests_total gauge",
    `blackthorn_agent_requests_total ${Number(requests.total ?? 0)}`,
    "# HELP blackthorn_agent_request_failures_total Failed requests in the last 24 hours.",
    "# TYPE blackthorn_agent_request_failures_total gauge",
    `blackthorn_agent_request_failures_total ${Number(requests.failed ?? 0)}`,
    "# HELP blackthorn_agent_request_latency_ms Request latency percentiles in milliseconds.",
    "# TYPE blackthorn_agent_request_latency_ms gauge",
    `blackthorn_agent_request_latency_ms{quantile=\"0.50\"} ${Number(requests.p50LatencyMs ?? 0)}`,
    `blackthorn_agent_request_latency_ms{quantile=\"0.95\"} ${Number(requests.p95LatencyMs ?? 0)}`,
    `blackthorn_agent_request_latency_ms{quantile=\"0.99\"} ${Number(requests.p99LatencyMs ?? 0)}`,
  ];
  for (const tool of summary.tools as Array<{ tool_name: string; calls: number; failures: number }>) {
    const name = tool.tool_name.replaceAll("\\", "\\\\").replaceAll('"', '\\"');
    lines.push(`blackthorn_agent_tool_calls_total{tool=\"${name}\"} ${Number(tool.calls)}`);
    lines.push(`blackthorn_agent_tool_failures_total{tool=\"${name}\"} ${Number(tool.failures ?? 0)}`);
  }
  return `${lines.join("\n")}\n`;
}
