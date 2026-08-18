import test from "node:test";
import assert from "node:assert/strict";
import { toJsonSafe } from "../lib/database.js";

test("normalizes MySQL-native values for Eve tool output", () => {
  const result = toJsonSafe({ played: new Date("2026-08-05T19:00:00Z"), points: 123n, bytes: Buffer.from("x") });
  assert.deepEqual(result, { played: "2026-08-05T19:00:00.000Z", points: "123", bytes: "eA==" });
  assert.doesNotThrow(() => JSON.stringify(result));
});
