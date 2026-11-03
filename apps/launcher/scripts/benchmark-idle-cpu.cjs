// Run with node_modules/electron/dist/electron.exe scripts/benchmark-idle-cpu.cjs
// [--software] [--no-leaves] [--samples=60] [--warmup=30] [--output=path.json]
// --intro measures 20 seconds immediately after the login appears (no warmup).
// --root=path selects another production bundle for before/after comparisons.
// Uses the production renderer, an isolated session, and no remote services.
const { app, BrowserWindow, session } = require("electron");
const { createServer } = require("node:http");
const { readFileSync, existsSync, writeFileSync } = require("node:fs");
const path = require("node:path");
const os = require("node:os");
const args = process.argv.slice(2);
const option = (key, fallback) =>
  args
    .find((x) => x.startsWith(`--${key}=`))
    ?.split("=")
    .slice(1)
    .join("=") ?? fallback;
const software = args.includes("--software");
const intro = args.includes("--intro");
// Keep the visible case reproducible when another desktop window overlaps it.
// Explicit hide() still exercises normal background throttling.
app.commandLine.appendSwitch("disable-features", "CalculateNativeWinOcclusion");
setTimeout(() => {
  console.error("Benchmark timed out");
  app.exit(1);
}, 300000).unref();
if (software) app.disableHardwareAcceleration();
const delay = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const root = path.resolve(option("root", path.resolve(__dirname, "../dist")));
const types = {
  ".html": "text/html",
  ".js": "text/javascript",
  ".css": "text/css",
  ".webp": "image/webp",
  ".png": "image/png",
  ".svg": "image/svg+xml",
  ".woff2": "font/woff2",
};
const server = createServer((req, res) => {
  const candidate = path.resolve(
    root,
    "." + decodeURIComponent(new URL(req.url, "http://localhost").pathname),
  );
  if (!candidate.startsWith(root + path.sep) && candidate !== root) {
    res.writeHead(403).end();
    return;
  }
  const file =
    candidate !== root && existsSync(candidate)
      ? candidate
      : path.join(root, "index.html");
  try {
    res.setHeader(
      "Content-Type",
      types[path.extname(file)] ?? "application/octet-stream",
    );
    res.end(readFileSync(file));
  } catch {
    res.writeHead(404).end();
  }
});
async function main() {
  await app.whenReady();
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const origin = `http://127.0.0.1:${server.address().port}`;
  const isolated = session.fromPartition("cpu-benchmark");
  isolated.webRequest.onBeforeRequest((details, callback) =>
    callback({
      cancel:
        !details.url.startsWith(origin + "/") &&
        !details.url.startsWith("data:"),
    }),
  );
  const win = new BrowserWindow({
    width: 1280,
    height: 800,
    frame: false,
    transparent: true,
    webPreferences: {
      session: isolated,
      sandbox: true,
      contextIsolation: true,
      spellcheck: false,
    },
  });
  win.webContents.on("console-message", (_event, level, message) => {
    if (level >= 2) console.error(message);
  });
  console.log("Loading production login renderer", origin);
  await win.loadURL(origin);
  for (let i = 0; i < 120; i++) {
    if (
      await win.webContents.executeJavaScript(
        '!!document.querySelector(".login-bg-img")',
      )
    )
      break;
    if (i === 119) throw new Error("Login did not render");
    await delay(250);
  }
  if (args.includes("--no-leaves"))
    await win.webContents.insertCSS(
      ".login-autumn-leaves { display: none !important; }",
    );
  const introAnimationStartMs = intro
    ? await win.webContents.executeJavaScript(
        'document.querySelector(".login-autumn-leaf")?.getAnimations()[0]?.currentTime ?? null',
      )
    : null;
  if (!intro) await delay(Number(option("warmup", 30)) * 1000);
  if (option("screenshot", ""))
    writeFileSync(
      path.resolve(option("screenshot", "")),
      (await win.webContents.capturePage()).toPNG(),
    );
  const results = [];
  for (const state of intro ? ["intro"] : ["visible", "hidden"]) {
    if (state === "hidden") win.hide();
    if (!intro) await delay(2000);
    app.getAppMetrics();
    const samples = [];
    for (
      let i = 0;
      i < (intro || state === "hidden" ? 20 : Number(option("samples", 60)));
      i++
    ) {
      await delay(1000);
      const metrics = app.getAppMetrics();
      samples.push({
        total: metrics.reduce((n, m) => n + m.cpu.percentCPUUsage, 0),
        processes: metrics.map((m) => ({
          type: m.type,
          cpu: m.cpu.percentCPUUsage,
        })),
      });
    }
    const mean = samples.reduce((n, s) => n + s.total, 0) / samples.length;
    results.push({
      state,
      meanCpuOneCorePercent: mean,
      machineCpuPercent: mean / os.cpus().length,
      samples,
    });
    console.log(JSON.stringify({ state, meanCpuOneCorePercent: mean }));
  }
  const result = {
    date: new Date().toISOString(),
    electron: process.versions.electron,
    chromium: process.versions.chrome,
    cpu: os.cpus()[0].model,
    logicalCpus: os.cpus().length,
    platform: process.platform,
    gpuFeatureStatus: app.getGPUFeatureStatus(),
    software,
    intro,
    introAnimationStartMs,
    noLeaves: args.includes("--no-leaves"),
    warmupSeconds: intro ? 0 : Number(option("warmup", 30)),
    viewport: [1280, 800],
    results,
  };
  writeFileSync(
    path.resolve(option("output", "idle-cpu.json")),
    JSON.stringify(result, null, 2),
  );
  win.destroy();
}
main()
  .catch((error) => {
    console.error(error);
    process.exitCode = 1;
  })
  .finally(() => {
    server.close();
    app.quit();
  });
