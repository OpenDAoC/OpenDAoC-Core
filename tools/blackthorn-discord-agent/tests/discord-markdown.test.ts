import test from "node:test";
import assert from "node:assert/strict";
import { normalizeDiscordMarkdown, splitDiscordMarkdown } from "../lib/discord-markdown.js";

test("normalizes OpenAI private-use citations", () => {
  assert.equal(normalizeDiscordMarkdown("x \uE200cite\uE202https://github.com/a/b#L1-L2\uE201"), "x [source](https://github.com/a/b#L1-L2)");
});
test("never splits a Markdown source link", () => {
  const link = "[timing](https://github.com/joshlit/blackthorn/blob/abc/GameServer/Test.cs#L151-L158)";
  const chunks = splitDiscordMarkdown(`${"word ".repeat(370)}${link} trailing`, 1900);
  assert.ok(chunks.length > 1);
  assert.ok(chunks.every((chunk) => chunk.length <= 1900));
  assert.equal(chunks.filter((chunk) => chunk.includes(link)).length, 1);
});
