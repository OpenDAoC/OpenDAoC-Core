// Measures how long a server OpenWindow (/craft, /btmap) takes to put a BTUI
// companion window on screen in the Electron launcher.
//
//   npm run electron:build && node scripts/bench-btui-open.mjs [--runs 5] [Craft Map ...]
//
// Each run launches a fresh launcher (cold renderer cache, like a real game
// session), waits for the launcher to settle, then times
// open_webview_window -> BrowserWindow visible, plus a second open after hiding
// (the reuse path).
import path from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";
import { _electron as electron } from "playwright";

const projectRoot = path.resolve(
  path.dirname(fileURLToPath(import.meta.url)),
  "..",
);
const argv = process.argv.slice(2);
const runsIndex = argv.indexOf("--runs");
const runs = runsIndex >= 0 ? Number(argv[runsIndex + 1]) : 3;
if (runsIndex >= 0) argv.splice(runsIndex, 2);
const names = argv.length ? argv : ["Craft", "Map"];
const env = { ...process.env, BLACKTHORN_SMOKE_TEST: "1", NODE_ENV: "test" };
delete env.ELECTRON_RUN_AS_NODE;
delete env.ELECTRON_RENDERER_URL;

async function openAndWait(app, launcher, name) {
  await app.evaluate(({ BrowserWindow }) => {
    globalThis.__benchSeen = new Set(
      BrowserWindow.getAllWindows()
        .filter((w) => w.isVisible())
        .map((w) => w.id),
    );
  });
  const started = Date.now();
  await launcher.evaluate(
    (windowName) =>
      window.blackthorn.invoke("open_webview_window", {
        dto: { WindowName: windowName },
      }),
    name,
  );
  for (;;) {
    const id = await app.evaluate(({ BrowserWindow }) => {
      const shown = BrowserWindow.getAllWindows().find(
        (w) => !w.isDestroyed() && w.isVisible() && !globalThis.__benchSeen.has(w.id),
      );
      return shown?.id ?? null;
    });
    if (id !== null) return { ms: Date.now() - started, id };
    if (Date.now() - started > 15_000) return { ms: NaN, id: null };
    await new Promise((resolve) => setTimeout(resolve, 5));
  }
}

async function pageForWindow(app, id) {
  const label = await app.evaluate(
    ({ BrowserWindow }, windowId) =>
      new URL(BrowserWindow.fromId(windowId).webContents.getURL()).pathname,
    id,
  );
  for (const page of app.context().pages())
    if (!page.isClosed() && new URL(page.url()).pathname === label) return page;
  throw new Error(`no page for window ${id}`);
}

const results = Object.fromEntries(names.map((n) => [n, { first: [], again: [] }]));
for (let run = 0; run < runs; run++) {
  const app = await electron.launch({
    args: [projectRoot],
    cwd: projectRoot,
    env,
    timeout: 30_000,
  });
  try {
    let launcher;
    for (const deadline = Date.now() + 20_000; !launcher && Date.now() < deadline; ) {
      for (const page of app.context().pages()) {
        const label = await page
          .evaluate(() => window.blackthorn?.window.label)
          .catch(() => undefined);
        if (label === "launcher") launcher = page;
      }
      if (!launcher) await new Promise((r) => setTimeout(r, 100));
    }
    if (!launcher) throw new Error("launcher window not found");
    await launcher.waitForLoadState("load");
    if (process.env.BENCH_PREWARM === "1")
      await launcher.evaluate(() =>
        window.blackthorn.invoke("prewarm_companion_windows"),
      );
    // Let launcher startup (and any warm-up it schedules) finish first.
    await launcher.waitForTimeout(Number(process.env.BENCH_SETTLE_MS ?? 4000));
    for (const name of names) {
      const first = await openAndWait(app, launcher, name);
      results[name].first.push(first.ms);
      // Close it the way the player does (the window's X button).
      const page = await pageForWindow(app, first.id);
      await page
        .evaluate(() => window.blackthorn.invoke("window_close"))
        .catch(() => undefined); // the old path destroys the page mid-call
      await launcher.waitForTimeout(300);
      const again = await openAndWait(app, launcher, name);
      results[name].again.push(again.ms);
    }
  } finally {
    await app.close().catch(() => undefined);
  }
}

const median = (v) => [...v].sort((a, b) => a - b)[Math.floor(v.length / 2)];
for (const [name, r] of Object.entries(results)) {
  console.log(
    `${name}: first open median ${median(r.first)} ms [${r.first.join(", ")}], reopen median ${median(r.again)} ms [${r.again.join(", ")}]`,
  );
}
