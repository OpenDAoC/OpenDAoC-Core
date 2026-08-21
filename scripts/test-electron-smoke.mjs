import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { createServer } from "node:http";
import { access, readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import path from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";
import { _electron as electron } from "playwright";

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
);
const executableArgument = process.argv.indexOf("--executable");
const executablePath =
  executableArgument >= 0
    ? path.resolve(process.argv[executableArgument + 1] ?? "")
    : undefined;
if (executablePath) await access(executablePath);
else
  await access(path.join(projectRoot, "dist-electron", "main.cjs")).catch(
    () => {
      throw new Error(
        "Electron output is missing. Run `npm run electron:build` before the smoke test.",
      );
    },
  );

const fixture = `<!doctype html>
<html><head><meta charset="utf-8"><title>Blackthorn smoke fixture</title></head>
<body><main id="ready">ready</main></body></html>`;
const server = createServer((request, response) => {
  if (request.url === "/api-smoke") {
    response.writeHead(200, { "content-type": "application/json" });
    response.end(JSON.stringify({ nativeFetch: true }));
    return;
  }
  response.writeHead(200, {
    "content-type": "text/html; charset=utf-8",
    "cache-control": "no-store",
  });
  response.end(fixture);
});
await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
const address = server.address();
assert(address && typeof address === "object");
const rendererUrl = `http://127.0.0.1:${address.port}/`;
const smokeEnvironment = { ...process.env };
delete smokeEnvironment.ELECTRON_RUN_AS_NODE;

const electronPackage = JSON.parse(
  await readFile(
    path.join(projectRoot, "node_modules", "electron", "package.json"),
    "utf8",
  ),
);
const electronMajor = Number(String(electronPackage.version).split(".")[0]);

async function runLegacyElectronStartupSmoke() {
  const electronExecutable =
    executablePath ?? String(createRequire(import.meta.url)("electron"));
  const child = spawn(electronExecutable, executablePath ? [] : [projectRoot], {
    cwd: projectRoot,
    env: {
      ...smokeEnvironment,
      ELECTRON_RENDERER_URL: rendererUrl,
      BLACKTHORN_SMOKE_TEST: "1",
      BTUI_CEF_MODE: "0",
      NODE_ENV: "test",
    },
    stdio: ["ignore", "pipe", "pipe"],
  });
  let output = "";
  child.stdout.on("data", (value) => {
    output += String(value);
  });
  child.stderr.on("data", (value) => {
    output += String(value);
  });

  const result = await new Promise((resolve, reject) => {
    const timer = setTimeout(() => resolve({ running: true }), 5_000);
    child.once("error", (error) => {
      clearTimeout(timer);
      reject(error);
    });
    child.once("exit", (code, signal) => {
      clearTimeout(timer);
      resolve({ running: false, code, signal });
    });
  });
  if (!result.running) {
    throw new Error(
      `Electron 22 exited during startup (code=${result.code}, signal=${result.signal}).\n${output}`,
    );
  }
  if (process.platform === "win32")
    spawnSync("taskkill.exe", ["/PID", String(child.pid), "/T", "/F"]);
  else child.kill();
}

// Playwright's Electron bridge injects --remote-debugging-port=0, which is
// rejected by Electron 22 before the application entrypoint is evaluated.
// Keep a direct process smoke for the Windows 8.1-compatible runtime and use
// the richer renderer/IPC smoke below for newer Electron versions.
if (electronMajor < 25) {
  try {
    await runLegacyElectronStartupSmoke();
    console.log("Electron 22 startup smoke test passed");
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
  process.exit(0);
}

let application;
try {
  application = await electron.launch({
    executablePath,
    args: executablePath ? [] : [projectRoot],
    cwd: projectRoot,
    env: {
      ...smokeEnvironment,
      ELECTRON_RENDERER_URL: rendererUrl,
      BLACKTHORN_SMOKE_TEST: "1",
      NODE_ENV: "test",
    },
    timeout: 30_000,
  });

  const context = application.context();
  await context
    .waitForEvent("page", { timeout: 15_000 })
    .catch(() => undefined);

  const findWindow = async (label) => {
    const deadline = Date.now() + 15_000;
    while (Date.now() < deadline) {
      for (const page of context.pages()) {
        if (page.isClosed()) continue;
        await page.waitForLoadState("domcontentloaded").catch(() => undefined);
        const actual = await page
          .evaluate(() => window.blackthorn?.window.label)
          .catch(() => undefined);
        if (actual === label) return page;
      }
      await new Promise((resolve) => setTimeout(resolve, 50));
    }
    const diagnostics = await Promise.all(
      context.pages().map(async (page) => ({
        url: page.url(),
        closed: page.isClosed(),
        label: await page
          .evaluate(() => window.blackthorn?.window.label)
          .catch((error) => `bridge-error:${String(error)}`),
      })),
    );
    throw new Error(
      `Timed out waiting for Electron window '${label}': ${JSON.stringify(diagnostics)}`,
    );
  };

  const launcher = await findWindow("launcher");
  const splash = await findWindow("splashscreen");
  await launcher.locator("#ready").waitFor({ state: "visible" });

  const bridge = await launcher.evaluate(async () => ({
    exists: typeof window.blackthorn === "object",
    version: await window.blackthorn?.app.getVersion(),
    platform: window.blackthorn?.app.platform(),
  }));
  assert.equal(bridge.exists, true, "preload bridge should be exposed");
  assert.match(
    bridge.version ?? "",
    /^\d+\.\d+\.\d+/,
    "app version should be available",
  );

  const nativeFetch = await launcher.evaluate(async (url) => {
    const result = await window.blackthorn.invoke("runtime_http_fetch", {
      url,
      options: { method: "GET", headers: [] },
    });
    return {
      status: result.status,
      body: new TextDecoder().decode(result.body),
    };
  }, `${rendererUrl}api-smoke`);
  assert.equal(nativeFetch.status, 200);
  assert.deepEqual(JSON.parse(nativeFetch.body), { nativeFetch: true });
  assert.ok(
    ["windows", "linux", "macos"].includes(bridge.platform),
    "platform should be normalized",
  );

  const unknownError = await launcher.evaluate(async () => {
    try {
      await window.blackthorn.invoke("__smoke_unknown_command__");
      return "";
    } catch (error) {
      return String(error);
    }
  });
  assert.match(
    unknownError,
    /unknown|not registered|unsupported/i,
    "unknown commands must be rejected",
  );

  const originalUrl = launcher.url();
  await launcher.evaluate(() => {
    window.open("https://example.com/blocked", "_blank");
    window.location.assign("https://example.com/blocked");
  });
  await launcher.waitForTimeout(250);
  assert.equal(
    launcher.url(),
    originalUrl,
    "external top-level navigation must be blocked",
  );
  assert.equal(
    context.pages().filter((page) => !page.isClosed()).length,
    2,
    "window.open must not create a page",
  );

  await launcher.evaluate(() => window.blackthorn.invoke("close_splashscreen"));
  await splash.waitForEvent("close", { timeout: 5_000 });
  assert.equal(
    launcher.isClosed(),
    false,
    "closing splash must leave launcher alive",
  );

  await launcher.evaluate(() => window.blackthorn.window.close());
  await launcher.waitForEvent("close", { timeout: 5_000 });
  console.log("Electron smoke test passed");
} finally {
  await application?.close().catch(() => undefined);
  await new Promise((resolve) => server.close(resolve));
}
