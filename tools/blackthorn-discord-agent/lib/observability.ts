import { DatabaseSync } from "node:sqlite";
import fs from "node:fs";
import path from "node:path";
import { randomUUID } from "node:crypto";
import { createHash } from "node:crypto";
import { AsyncLocalStorage } from "node:async_hooks";

const directory = path.join(process.cwd(), ".eve");
fs.mkdirSync(directory, { recursive: true });
const database = new DatabaseSync(path.join(directory, "blackthorn-agent.sqlite"));
const modelRequestContext = new AsyncLocalStorage<string>();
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
    occurred_at TEXT NOT NULL, operation TEXT NOT NULL DEFAULT 'agent_response', pricing_source TEXT,
    request_id TEXT, intent TEXT
  );
`);

const modelUsageColumns = new Set((database.prepare("PRAGMA table_info(model_usage)").all() as Array<{ name: string }>).map((column) => column.name));
if (!modelUsageColumns.has("operation")) database.exec("ALTER TABLE model_usage ADD COLUMN operation TEXT NOT NULL DEFAULT 'agent_response'");
if (!modelUsageColumns.has("pricing_source")) database.exec("ALTER TABLE model_usage ADD COLUMN pricing_source TEXT");
if (!modelUsageColumns.has("request_id")) database.exec("ALTER TABLE model_usage ADD COLUMN request_id TEXT");
if (!modelUsageColumns.has("intent")) database.exec("ALTER TABLE model_usage ADD COLUMN intent TEXT");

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

export function withModelRequest<T>(requestId: string, work: () => Promise<T>): Promise<T> {
  return modelRequestContext.run(requestId, work);
}

export function requestTelemetry(requestId: string): { elapsedMs: number; estimatedCostUsd?: number; modelCalls: number; unpricedCalls: number } {
  const request = database.prepare("SELECT started_at,completed_at FROM agent_requests WHERE request_id=?").get(requestId) as { started_at?: string; completed_at?: string } | undefined;
  const usage = database.prepare("SELECT COUNT(*) model_calls,SUM(estimated_cost_usd) estimated_cost_usd,SUM(estimated_cost_usd IS NULL) unpriced_calls FROM model_usage WHERE request_id=?").get(requestId) as { model_calls?: number; estimated_cost_usd?: number; unpriced_calls?: number };
  const startedAt = request?.started_at ? new Date(request.started_at).getTime() : Date.now();
  const endedAt = request?.completed_at ? new Date(request.completed_at).getTime() : Date.now();
  return {
    elapsedMs: Math.max(0, endedAt - startedAt),
    estimatedCostUsd: Number(usage.unpriced_calls ?? 0) > 0 ? undefined : Number(usage.estimated_cost_usd ?? 0),
    modelCalls: Number(usage.model_calls ?? 0),
    unpricedCalls: Number(usage.unpriced_calls ?? 0),
  };
}

export function appendTelemetryFooter(content: string, telemetry: { elapsedMs: number; estimatedCostUsd?: number }): string {
  const seconds = telemetry.elapsedMs < 10_000 ? `${(telemetry.elapsedMs / 1000).toFixed(1)}s` : `${Math.round(telemetry.elapsedMs / 1000)}s`;
  const cost = telemetry.estimatedCostUsd === undefined ? "unavailable" : `$${telemetry.estimatedCostUsd.toFixed(4)}`;
  return `${content.trimEnd()}\n\n-# Cost: ${cost} · Time: ${seconds}`;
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
    alerts: [total >= 5 && failed / total > 0.1 ? "Request failure rate is above 10%." : null, percentile(0.95) !== null && percentile(0.95)! > 60_000 ? "P95 response latency is above 60 seconds." : null, Number(process.env.OPENAI_DAILY_BUDGET_USD ?? 0) > 0 && Number((modelUsage as { estimated_cost_usd?: number }).estimated_cost_usd ?? 0) >= Number(process.env.OPENAI_DAILY_BUDGET_USD) ? "Estimated OpenAI spend reached the configured daily budget." : null].filter(Boolean),
  };
}

export type ModelUsageOperation = "agent_response" | "attachment_analysis" | "repository_index_embedding" | "repository_search_embedding";

function finiteRate(name: string): number | undefined {
  const value = process.env[name]?.trim();
  if (!value) return undefined;
  const parsed = Number(value);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : undefined;
}

export function estimateModelCost(usage: { inputTokens?: number; outputTokens?: number; cacheReadTokens?: number }, operation: ModelUsageOperation = "agent_response"): { cost?: number; source?: string } {
  const input = usage.inputTokens ?? 0, output = usage.outputTokens ?? 0, cacheRead = usage.cacheReadTokens ?? 0;
  if (operation.endsWith("_embedding")) {
    const rate = finiteRate("OPENAI_EMBEDDING_COST_PER_MILLION");
    return rate === undefined ? {} : { cost: input * rate / 1_000_000, source: "configured_embedding_rate" };
  }
  const inputRate = finiteRate("OPENAI_INPUT_COST_PER_MILLION");
  const outputRate = finiteRate("OPENAI_OUTPUT_COST_PER_MILLION");
  const cacheRate = finiteRate("OPENAI_CACHE_READ_COST_PER_MILLION") ?? inputRate;
  if (inputRate === undefined || outputRate === undefined || cacheRate === undefined) return {};
  const nonCachedInput = Math.max(0, input - cacheRead);
  return { cost: (nonCachedInput * inputRate + cacheRead * cacheRate + output * outputRate) / 1_000_000, source: "configured_token_rates" };
}

export function recordModelUsage(model: string, usage: { inputTokens?: number; outputTokens?: number; cacheReadTokens?: number }, operation: ModelUsageOperation = "agent_response"): void {
  const input = usage.inputTokens ?? 0, output = usage.outputTokens ?? 0, cacheRead = usage.cacheReadTokens ?? 0;
  const estimate = estimateModelCost(usage, operation);
  const contextualRequestId = modelRequestContext.getStore();
  const contextual = contextualRequestId ? database.prepare("SELECT request_id,intent FROM agent_requests WHERE request_id=?").get(contextualRequestId) as { request_id: string; intent?: string } | undefined : undefined;
  const running = contextual ? [] : database.prepare("SELECT request_id,intent FROM agent_requests WHERE status='running' AND started_at>=? ORDER BY started_at DESC LIMIT 2").all(new Date(Date.now() - 600_000).toISOString()) as Array<{ request_id: string; intent?: string }>;
  const attribution = contextual ?? (running.length === 1 ? running[0] : undefined);
  database.prepare("INSERT INTO model_usage(model,input_tokens,output_tokens,cache_read_tokens,estimated_cost_usd,occurred_at,operation,pricing_source,request_id,intent) VALUES(?,?,?,?,?,?,?,?,?,?)")
    .run(model, input, output, cacheRead, estimate.cost ?? null, new Date().toISOString(), operation, estimate.source ?? null, attribution?.request_id ?? null, attribution?.intent ?? null);
}

export function repriceUnpricedModelUsage(): number {
  const rows = database.prepare("SELECT id,input_tokens,output_tokens,cache_read_tokens,operation FROM model_usage WHERE estimated_cost_usd IS NULL").all() as Array<{ id: number; input_tokens: number; output_tokens: number; cache_read_tokens: number; operation: ModelUsageOperation }>;
  const update = database.prepare("UPDATE model_usage SET estimated_cost_usd=?,pricing_source=? WHERE id=?");
  let updated = 0;
  for (const row of rows) {
    const estimate = estimateModelCost({ inputTokens: row.input_tokens, outputTokens: row.output_tokens, cacheReadTokens: row.cache_read_tokens }, row.operation);
    if (estimate.cost === undefined) continue;
    update.run(estimate.cost, `${estimate.source}_retroactive`, row.id);
    updated++;
  }
  return updated;
}

export function costSummary(days = 7) {
  const boundedDays = Math.max(1, Math.min(30, Math.floor(days)));
  const since = new Date(Date.now() - boundedDays * 86_400_000).toISOString();
  const totals = database.prepare(`SELECT COUNT(*) calls, SUM(input_tokens) input_tokens, SUM(output_tokens) output_tokens, SUM(cache_read_tokens) cache_read_tokens, SUM(estimated_cost_usd) estimated_cost_usd, SUM(estimated_cost_usd IS NULL) unpriced_calls FROM model_usage WHERE occurred_at >= ?`).get(since);
  const byOperation = database.prepare(`SELECT operation, COUNT(*) calls, SUM(input_tokens) input_tokens, SUM(output_tokens) output_tokens, SUM(cache_read_tokens) cache_read_tokens, SUM(estimated_cost_usd) estimated_cost_usd, SUM(estimated_cost_usd IS NULL) unpriced_calls FROM model_usage WHERE occurred_at >= ? GROUP BY operation ORDER BY COALESCE(SUM(estimated_cost_usd),0) DESC`).all(since);
  const byIntent = database.prepare(`SELECT COALESCE(intent,'unattributed') intent, COUNT(*) calls, SUM(input_tokens) input_tokens, SUM(output_tokens) output_tokens, SUM(estimated_cost_usd) estimated_cost_usd FROM model_usage WHERE occurred_at >= ? GROUP BY COALESCE(intent,'unattributed') ORDER BY COALESCE(SUM(estimated_cost_usd),0) DESC`).all(since);
  const expensiveRequests = database.prepare(`SELECT request_id,COALESCE(intent,'unattributed') intent,COUNT(*) calls,SUM(input_tokens) input_tokens,SUM(output_tokens) output_tokens,SUM(estimated_cost_usd) estimated_cost_usd FROM model_usage WHERE occurred_at >= ? AND request_id IS NOT NULL GROUP BY request_id,intent ORDER BY COALESCE(SUM(estimated_cost_usd),0) DESC LIMIT 10`).all(since);
  const byDay = database.prepare(`SELECT substr(occurred_at,1,10) day, COUNT(*) calls, SUM(input_tokens) input_tokens, SUM(output_tokens) output_tokens, SUM(estimated_cost_usd) estimated_cost_usd, SUM(estimated_cost_usd IS NULL) unpriced_calls FROM model_usage WHERE occurred_at >= ? GROUP BY substr(occurred_at,1,10) ORDER BY day DESC`).all(since);
  const recent = database.prepare(`SELECT occurred_at,model,operation,input_tokens,cache_read_tokens,output_tokens,estimated_cost_usd FROM model_usage ORDER BY occurred_at DESC LIMIT 20`).all();
  return { periodDays: boundedDays, totals, byOperation, byIntent, expensiveRequests, byDay, recent };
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
    "# HELP blackthorn_agent_model_tokens Model tokens used in the last 24 hours.",
    "# TYPE blackthorn_agent_model_tokens gauge",
    `blackthorn_agent_model_tokens{kind=\"input\"} ${Number((summary.modelUsage as { input_tokens?: number }).input_tokens ?? 0)}`,
    `blackthorn_agent_model_tokens{kind=\"cached_input\"} ${Number((summary.modelUsage as { cache_read_tokens?: number }).cache_read_tokens ?? 0)}`,
    `blackthorn_agent_model_tokens{kind=\"output\"} ${Number((summary.modelUsage as { output_tokens?: number }).output_tokens ?? 0)}`,
    "# HELP blackthorn_agent_estimated_cost_usd Estimated OpenAI cost in the last 24 hours.",
    "# TYPE blackthorn_agent_estimated_cost_usd gauge",
    `blackthorn_agent_estimated_cost_usd ${Number((summary.modelUsage as { estimated_cost_usd?: number }).estimated_cost_usd ?? 0)}`,
  ];
  for (const tool of summary.tools as Array<{ tool_name: string; calls: number; failures: number }>) {
    const name = tool.tool_name.replaceAll("\\", "\\\\").replaceAll('"', '\\"');
    lines.push(`blackthorn_agent_tool_calls_total{tool=\"${name}\"} ${Number(tool.calls)}`);
    lines.push(`blackthorn_agent_tool_failures_total{tool=\"${name}\"} ${Number(tool.failures ?? 0)}`);
  }
  return `${lines.join("\n")}\n`;
}
