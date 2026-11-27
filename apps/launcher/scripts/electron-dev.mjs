import { execFileSync, spawn } from "node:child_process";
import { rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import os from "node:os";
import path from "node:path";
import process from "node:process";
import waitOn from "wait-on";
import { context } from "esbuild";

const require = createRequire(import.meta.url);

function run(command, args, options = {}) {
  return new Promise((resolve, reject) => {
    const child = spawn(command, args, { stdio: "inherit", ...options });
    child.once("error", reject);
    child.once("exit", (code, signal) => {
      if (code === 0) resolve();
      else reject(new Error(`${command} exited with ${code ?? signal}`));
    });
  });
}

const developmentNativeBuildRoot = path.resolve(
  "native",
  "btui-ingame",
  "build-electron-dev",
);
const developmentBridgePath = path.join(
  developmentNativeBuildRoot,
  "bin",
  "Release",
  "btui_game_bridge.dll",
);
const developmentStatsPanelPath = path.join(
  developmentNativeBuildRoot,
  "bin",
  "Release",
  "btui_stats_panel.dll",
);

if (process.platform === "win32") {
  console.log(
    "[Electron dev] Building the x86 CEF bridge and weather/tree runtime...",
  );
  await run("cmake", [
    "-S",
    "native/btui-ingame",
    "-B",
    developmentNativeBuildRoot,
    "-A",
    "Win32",
    "-DBTUI_BUILD_BRIDGE=ON",
    "-DBTUI_BUILD_CEF_HOST=OFF",
    "-DBUILD_TESTING=OFF",
  ]);
  await run("cmake", [
    "--build",
    developmentNativeBuildRoot,
    "--config",
    "Release",
    "--target",
    "btui_game_bridge",
    "--parallel",
  ]);
  await run("cmake", [
    "--build",
    developmentNativeBuildRoot,
    "--config",
    "Release",
    "--target",
    "btui_stats_panel",
    "--parallel",
  ]);
  console.log(`[Electron dev] Bridge ready at ${developmentBridgePath}`);
  console.log(
    `[Electron dev] Weather/tree runtime ready at ${developmentStatsPanelPath}`,
  );
}

const forceElevated = process.env.BLACKTHORN_LAUNCHER_ADMIN === "1";

const developmentEnv = {
  ...process.env,
  // The renderer invokes its normal update check during startup. Development
  // runs have no packaged app-update.yml, so leave that check opt-in.
  VITE_SKIP_LAUNCHER_AUTO_UPDATE:
    process.env.VITE_SKIP_LAUNCHER_AUTO_UPDATE ?? "true",
  ...(process.platform === "win32"
    ? {
        BTUI_CEF_MODE: process.env.BTUI_CEF_MODE ?? "1",
        VITE_BTUI_CEF_MODE: process.env.VITE_BTUI_CEF_MODE ?? "true",
        // Electron dev must use the binaries built by this invocation. Do not
        // inherit a stale override from a previous VS Code terminal/session.
        BTUI_CEF_DEV_BRIDGE: developmentBridgePath,
        // The downloaded CEF runtime does not own the source-built weather
        // module. Always load the freshly built module in Electron dev so a
        // stale or incomplete cached runtime cannot silently disable weather
        // and tree animation.
        BTUI_STATS_PANEL_DEV_DLL: developmentStatsPanelPath,
      }
    : {}),
};

const children = new Set();
let terminationPromise;

function isRunning(child) {
  return child.exitCode === null && child.signalCode === null;
}

function isWindowsElevated() {
  if (process.platform !== "win32") return true;
  try {
    return (
      execFileSync(
        "powershell.exe",
        [
          "-NoLogo",
          "-NoProfile",
          "-NonInteractive",
          "-Command",
          "[Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)",
        ],
        { encoding: "utf8", windowsHide: true },
      )
        .trim()
        .toLowerCase() === "true"
    );
  } catch {
    return false;
  }
}

function powershellLiteral(value) {
  return `'${value.replaceAll("'", "''")}'`;
}

function spawnElevatedWindowsElectron(electronPath, cwd, env) {
  // ShellExecute-based elevation starts the child with a fresh environment
  // block, so the development variables (renderer URL, CEF bridge, VITE_*)
  // have to be handed over out of band and re-applied inside the elevated
  // process before Electron starts.
  const envFile = path.join(
    os.tmpdir(),
    `bt-launcher-dev-env-${process.pid}-${Date.now()}.json`,
  );
  const forwardedEnv = Object.fromEntries(
    Object.entries(env).filter(
      ([, value]) => typeof value === "string" && value !== "",
    ),
  );
  writeFileSync(envFile, JSON.stringify(forwardedEnv), "utf8");
  const removeEnvFile = () => {
    try {
      rmSync(envFile, { force: true });
    } catch {
      // The elevated process usually removes it first.
    }
  };
  // The elevated shell owns Electron directly, so it holds a usable process
  // handle and can stop Electron when this dev script goes away. A medium
  // integrity process cannot kill the elevated tree itself.
  const elevatedScript = [
    `$envFile = ${powershellLiteral(envFile)}`,
    "(Get-Content -Raw -LiteralPath $envFile | ConvertFrom-Json).PSObject.Properties | ForEach-Object { Set-Item -Path ('Env:' + $_.Name) -Value $_.Value }",
    "Remove-Item -LiteralPath $envFile -Force -ErrorAction SilentlyContinue",
    `Set-Location -LiteralPath ${powershellLiteral(cwd)}`,
    `$app = Start-Process -FilePath ${powershellLiteral(electronPath)} -ArgumentList '.' -WorkingDirectory ${powershellLiteral(cwd)} -PassThru`,
    `$devPid = ${process.pid}`,
    "while (-not $app.HasExited) { if (-not (Get-Process -Id $devPid -ErrorAction SilentlyContinue)) { try { Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue } catch { } ; break } ; Start-Sleep -Milliseconds 500 }",
    "exit 0",
  ].join("; ");
  const encodedScript = Buffer.from(elevatedScript, "utf16le").toString(
    "base64",
  );
  // Waiting on the elevated process by handle is unreliable from a medium
  // integrity shell, so poll for the process instead.
  const command = [
    `$child = Start-Process -Verb RunAs -WindowStyle Hidden -FilePath 'powershell.exe' -ArgumentList '-NoLogo','-NoProfile','-NonInteractive','-EncodedCommand',${powershellLiteral(encodedScript)} -WorkingDirectory ${powershellLiteral(cwd)} -PassThru`,
    "if (-not $child) { exit 1 }",
    "while (Get-Process -Id $child.Id -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 500 }",
    "exit 0",
  ].join("; ");
  console.log(
    "[Electron dev] Requesting administrator rights for the launcher. Electron output goes to the launcher log; run this terminal as administrator to keep it inline.",
  );
  const child = spawn(
    "powershell.exe",
    ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command],
    { stdio: "inherit", env, windowsHide: true },
  );
  child.once("exit", removeEnvFile);
  child.once("error", removeEnvFile);
  return child;
}

function waitForExit(child, timeout = 2_000) {
  if (!isRunning(child)) return Promise.resolve();
  return new Promise((resolve) => {
    const timer = setTimeout(resolve, timeout);
    child.once("exit", () => {
      clearTimeout(timer);
      resolve();
    });
  });
}

async function terminateChild(child) {
  if (!child.pid || !isRunning(child)) return;

  if (process.platform === "win32") {
    // npm run dev creates cmd.exe and Vite underneath the process we spawned.
    // child.kill() only terminates the immediate process on Windows, leaving
    // Vite attached to the VS Code terminal. Kill the complete tree instead.
    await new Promise((resolve) => {
      const killer = spawn(
        "taskkill",
        ["/PID", String(child.pid), "/T", "/F"],
        { stdio: "ignore", windowsHide: true },
      );
      killer.once("error", resolve);
      killer.once("exit", resolve);
    });
  } else {
    child.kill();
  }

  await waitForExit(child);
  if (isRunning(child)) child.kill();
}

function terminate() {
  terminationPromise ??= Promise.all(
    [...children].map((child) => terminateChild(child)),
  ).then(() => undefined);
  return terminationPromise;
}

process.once("SIGINT", () => void terminate());
process.once("SIGTERM", () => void terminate());
// This is only a synchronous last-resort fallback. Normal shutdown awaits
// terminate() before reaching process exit, so Windows gets tree cleanup.
process.once("exit", () => {
  for (const child of children) child.kill();
});

const shared = {
  bundle: true,
  platform: "node",
  target: "node16",
  sourcemap: true,
  loader: {
    ".dat": "text",
  },
};
const main = await context({
  ...shared,
  entryPoints: ["electron/main.ts"],
  outfile: "dist-electron/main.cjs",
  format: "cjs",
  external: [
    "electron",
    "electron-updater",
    "koffi",
    "@xhayper/discord-rpc",
    "unzipper",
  ],
});
const preload = await context({
  ...shared,
  entryPoints: ["electron/preload.ts"],
  outfile: "dist-electron/preload.cjs",
  format: "cjs",
  external: ["electron"],
});
// A watch context does not guarantee that an existing output file has been
// refreshed before Electron is spawned. Rebuild both entry points first so a
// stale dist-electron/main.cjs cannot silently run old launcher behavior.
await Promise.all([main.rebuild(), preload.rebuild()]);
await Promise.all([main.watch(), preload.watch()]);

const npmCli = process.env.npm_execpath;
const vite = npmCli
  ? spawn(
      process.execPath,
      [npmCli, "run", "dev", "--", "--host", "127.0.0.1"],
      {
        stdio: "inherit",
        env: developmentEnv,
      },
    )
  : spawn(
      process.platform === "win32" ? "npm.cmd" : "npm",
      ["run", "dev", "--", "--host", "127.0.0.1"],
      {
        stdio: "inherit",
        shell: process.platform === "win32",
        env: developmentEnv,
      },
    );
children.add(vite);
vite.once("error", (error) => {
  console.error("Failed to start the Vite renderer:", error);
  void terminate();
});
await waitOn({ resources: ["http-get://127.0.0.1:1420"], timeout: 60_000 });

const electronPath = require("electron");
const electronEnv = {
  ...developmentEnv,
  ELECTRON_RENDERER_URL: "http://127.0.0.1:1420/",
};
// The launcher normally de-elevates itself, so only ask for administrator
// rights when the run explicitly opted in with BLACKTHORN_LAUNCHER_ADMIN=1.
const electron =
  forceElevated && process.platform === "win32" && !isWindowsElevated()
    ? spawnElevatedWindowsElectron(electronPath, process.cwd(), electronEnv)
    : spawn(electronPath, ["."], {
        stdio: "inherit",
        env: electronEnv,
      });
children.add(electron);
electron.once("error", (error) => {
  console.error("Failed to start Electron:", error);
  void terminate();
});
electron.once("exit", async (code) => {
  children.delete(electron);
  await terminate();
  await Promise.all([main.dispose(), preload.dispose()]);
  process.exitCode = code ?? 0;
});
