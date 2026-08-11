import { openai } from "@ai-sdk/openai";
import { defineAgent } from "eve";
import { wrapLanguageModel, type LanguageModelMiddleware } from "ai";
import { recordModelUsage, repriceUnpricedModelUsage } from "../lib/observability.js";
import { startRepositoryIndexMonitor } from "../lib/repository-index.js";
import { startOperationalAlertMonitor, startScheduledDigest } from "../lib/scheduled-digest.js";

startRepositoryIndexMonitor();
startScheduledDigest();
startOperationalAlertMonitor();
repriceUnpricedModelUsage();

const contextWindow = Number(process.env.OPENAI_MODEL_CONTEXT_WINDOW ?? "1050000");
const modelName = process.env.OPENAI_MODEL ?? "gpt-5.6-luna";
const usageMiddleware: LanguageModelMiddleware = {
  async wrapGenerate({ doGenerate }) {
    const result = await doGenerate();
    recordModelUsage(modelName, { inputTokens: result.usage.inputTokens.total, outputTokens: result.usage.outputTokens.total, cacheReadTokens: result.usage.inputTokens.cacheRead });
    return result;
  },
  async wrapStream({ doStream }) {
    const result = await doStream();
    return {
      ...result,
      stream: result.stream.pipeThrough(new TransformStream({
        transform(part, controller) {
          if (part.type === "finish") recordModelUsage(modelName, { inputTokens: part.usage.inputTokens.total, outputTokens: part.usage.outputTokens.total, cacheReadTokens: part.usage.inputTokens.cacheRead });
          controller.enqueue(part);
        },
      })),
    };
  },
};

export default defineAgent({
  model: wrapLanguageModel({ model: openai(modelName), middleware: usageMiddleware }),
  modelContextWindowTokens: contextWindow,
  compaction: {
    modelContextWindowTokens: contextWindow,
  },
});
