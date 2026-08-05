import test from "node:test";
import assert from "node:assert/strict";
import { tryFastAnswer } from "../lib/fast-answer.js";

test("ignores prompts that require the model", async () => assert.equal(await tryFastAnswer("How does BAF work?"), undefined));
