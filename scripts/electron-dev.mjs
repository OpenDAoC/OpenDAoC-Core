import { execFileSync, spawn } from "node:child_process";
import { createRequire } from "node:module";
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

const developmentBridgeBuildRoot = path.resolve(
  "native",
  "btui-ingame",
  "build-electron-dev",
);
const developmentBridgePath = path.join(
  developmentBridgeBuildRoot,
  "bin",
  "Release",
  "btui_game_bridge.dll",
);

if (process.platform === "win32") {
  console.log("[Electron dev] Building the x86 CEF bridge...");
  await run("cmake", [
    "-S",
    "native/btui-ingame",
    "-B",
    developmentBridgeBuildRoot,
    "-A",
    "Win32",
    "-DBTUI_BUILD_BRIDGE=ON",
    "-DBTUI_BUILD_CEF_HOST=OFF",
    "-DBUILD_TESTING=OFF",
  ]);
  await run("cmake", [
    "--build",
    developmentBridgeBuildRoot,
    "--config",
    "Release",
    "--target",
    "btui_game_bridge",
    "--parallel",
  ]);
  console.log(`[Electron dev] Bridge ready at ${developmentBridgePath}`);
}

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
        BTUI_CEF_DEV_BRIDGE:
          process.env.BTUI_CEF_DEV_BRIDGE?.trim() || developmentBridgePath,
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
  const command = [
    `$child = Start-Process -Verb RunAs -FilePath ${powershellLiteral(electronPath)} -ArgumentList ${powershellLiteral(".")} -WorkingDirectory ${powershellLiteral(cwd)} -PassThru`,
    "$child.WaitForExit()",
    "exit $child.ExitCode",
  ].join("; ");
  return spawn(
    "powershell.exe",
    ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command],
    { stdio: "inherit", env, windowsHide: true },
  );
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
const electron =
  process.platform === "win32" && !isWindowsElevated()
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
