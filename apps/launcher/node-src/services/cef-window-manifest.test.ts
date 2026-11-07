import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import { validateCefWindowManifest } from "./cef-coordinator.ts";

const manifestPath = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "../../src/btui/runtime/cefWindowManifest.json",
);

// The launcher refuses to start on a manifest the coordinator rejects (a
// repeated key, for one), so the shipped manifest is checked here too.
test("the shipped CEF window manifest passes the launcher's validation", async () => {
  const manifest = JSON.parse(await readFile(manifestPath, "utf8"));
  assert.doesNotThrow(() => validateCefWindowManifest(manifest));
});
