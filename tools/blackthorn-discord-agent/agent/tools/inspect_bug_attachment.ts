import { defineTool } from "eve/tools";
import { openai } from "@ai-sdk/openai";
import { generateText } from "ai";
import { z } from "zod";
import { recordModelUsage } from "../../lib/observability.js";

export default defineTool({
  description: "Inspect a Discord-hosted bug screenshot or image attachment and extract visible error text and relevant UI details. Use only for attachment URLs supplied in recent Discord history.",
  inputSchema: z.object({ url: z.string().url(), question: z.string().trim().max(500).default("Extract visible errors and describe the bug evidence concisely.") }),
  async execute({ url, question }) {
    const parsed = new URL(url);
    if (!["cdn.discordapp.com", "media.discordapp.net"].includes(parsed.hostname)) throw new Error("Only Discord CDN attachments are allowed.");
    const response = await fetch(parsed, { signal: AbortSignal.timeout(10_000) });
    if (!response.ok) throw new Error(`Attachment download failed (HTTP ${response.status}).`);
    const contentType = response.headers.get("content-type") ?? "";
    if (!contentType.startsWith("image/") || Number(response.headers.get("content-length") ?? 0) > 10_000_000) throw new Error("Attachment must be an image under 10 MB.");
    const image = new Uint8Array(await response.arrayBuffer());
    if (image.byteLength > 10_000_000) throw new Error("Attachment must be under 10 MB.");
    const result = await generateText({ model: openai(process.env.OPENAI_MODEL ?? "gpt-5.6-luna"), messages: [{ role: "user", content: [{ type: "text", text: question }, { type: "image", image, mediaType: contentType }] }] });
    recordModelUsage(process.env.OPENAI_MODEL ?? "gpt-5.6-luna", { inputTokens: result.usage.inputTokens, outputTokens: result.usage.outputTokens, cacheReadTokens: 0 }, "attachment_analysis");
    return { evidence: result.text.slice(0, 3000), source: url };
  },
});
