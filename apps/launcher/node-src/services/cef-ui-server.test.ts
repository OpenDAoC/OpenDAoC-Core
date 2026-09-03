import assert from "node:assert/strict";
import { mkdtemp, mkdir, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { CefUiServer } from "./cef-ui-server.ts";

test("CEF UI server serves assets, falls back to the SPA and blocks traversal", async () => {
  const root = await mkdtemp(path.join(os.tmpdir(), "bt-cef-ui-"));
  await mkdir(path.join(root, "assets"));
  await writeFile(path.join(root, "index.html"), "<main>launcher</main>");
  await writeFile(path.join(root, "assets", "app.js"), "export default 1");
  const server = new CefUiServer(root);
  const origin = await server.start();
  try {
    const route = await fetch(`${origin}/btui/craft`);
    assert.equal(route.status, 200);
    assert.equal(await route.text(), "<main>launcher</main>");
    const asset = await fetch(`${origin}/assets/app.js`);
    assert.equal(
      asset.headers.get("content-type"),
      "text/javascript; charset=utf-8",
    );
    assert.equal(await asset.text(), "export default 1");
    const missing = await fetch(`${origin}/missing.js`);
    assert.equal(missing.status, 404);
    const traversal = await fetch(`${origin}/%2e%2e/%2e%2e/secret.txt`);
    assert.notEqual(traversal.status, 200);
  } finally {
    await server.stop();
  }
});
