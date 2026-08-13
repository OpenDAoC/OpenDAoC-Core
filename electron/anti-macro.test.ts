import assert from "node:assert/strict";
import test from "node:test";
import { parseAntiMacroLine } from "./anti-macro.ts";

test("anti-macro helper protocol accepts a minimal injected keyboard record", () => {
  assert.deepEqual(
    parseAntiMacroLine(
      JSON.stringify({
        type: "injected-input",
        eventKind: "keyboard",
        detectedAtMs: 123,
        summaryLine: "Pressed A",
        keyName: "A",
        keyDirection: "down",
      }),
    ),
    {
      type: "injected-input",
      eventKind: "keyboard",
      detectedAtMs: 123,
      summaryLine: "Pressed A",
      keyName: "A",
      keyDirection: "down",
    },
  );
});

test("anti-macro helper protocol rejects malformed input records", () => {
  assert.throws(
    () =>
      parseAntiMacroLine(
        '{"type":"injected-input","eventKind":"keyboard","detectedAtMs":"now"}',
      ),
    /malformed/,
  );
});
