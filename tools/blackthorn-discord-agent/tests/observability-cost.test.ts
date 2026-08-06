import assert from "node:assert/strict";
import test from "node:test";
import { appendTelemetryFooter, estimateModelCost } from "../lib/observability.js";

test("estimates cached and uncached model tokens separately", () => {
  process.env.OPENAI_INPUT_COST_PER_MILLION = "5";
  process.env.OPENAI_CACHE_READ_COST_PER_MILLION = "0.5";
  process.env.OPENAI_OUTPUT_COST_PER_MILLION = "30";
  const result = estimateModelCost({ inputTokens: 1_000_000, cacheReadTokens: 200_000, outputTokens: 100_000 });
  assert.equal(result.cost, 7.1);
});

test("does not claim zero cost when pricing is unconfigured", () => {
  delete process.env.OPENAI_INPUT_COST_PER_MILLION;
  delete process.env.OPENAI_OUTPUT_COST_PER_MILLION;
  delete process.env.OPENAI_CACHE_READ_COST_PER_MILLION;
  assert.equal(estimateModelCost({ inputTokens: 100 }).cost, undefined);
});

test("estimates embedding calls with their separate rate", () => {
  process.env.OPENAI_EMBEDDING_COST_PER_MILLION = "0.02";
  assert.equal(estimateModelCost({ inputTokens: 500_000 }, "repository_index_embedding").cost, 0.01);
});

test("formats a compact Discord cost and timing footer", () => {
  assert.equal(appendTelemetryFooter("Answer.\n", { elapsedMs: 8234, estimatedCostUsd: 0.00136 }), "Answer.\n\n-# Cost: $0.0014 · Time: 8.2s");
});
