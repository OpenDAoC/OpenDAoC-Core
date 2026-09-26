import {
  access,
  copyFile,
  mkdir,
  readFile,
  readdir,
  rename,
  rm,
} from "node:fs/promises";
import { spawn } from "node:child_process";
import path from "node:path";
import process from "node:process";

const CEF_VERSION = "150.0.11+gb887805+chromium-150.0.7871.115";
const archiveName = `cef_binary_${CEF_VERSION}_windows32_minimal.tar.bz2`;
const cefDirectoryName = `cef_binary_${CEF_VERSION}_windows32_minimal`;
const cacheRoot = path.resolve(".cache", "cef");
const archive = path.join(cacheRoot, archiveName);
const cefRoot = path.join(cacheRoot, cefDirectoryName);
const buildRoot = path.resolve("native", "btui-ingame", "build-cef-dev");
const runtime = path.join(buildRoot, "bin", "Release");
const developmentBridgeOverride = process.env.BTUI_CEF_DEV_BRIDGE?.trim();
const commandArguments = process.argv.slice(2);
const runAsAdministrator =
  commandArguments.includes("--admin") ||
  process.env.BLACKTHORN_LAUNCHER_ADMIN === "1";
const positionalArguments = commandArguments.filter(
  (argument) => !argument.startsWith("--"),
);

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

async function exists(target) {
  return access(target).then(
    () => true,
    () => false,
  );
}

async function ensureCefSdk() {
  if (await exists(path.join(cefRoot, "CMakeLists.txt"))) return;
  if (process.platform !== "win32")
    throw new Error(
      "The automatic CEF development build currently supports Windows only.",
    );
  await mkdir(cacheRoot, { recursive: true });
  if (!(await exists(archive))) {
    const url = `https://cef-builds.spotifycdn.com/${archiveName}`;
    const partialArchive = `${archive}.part`;
    console.log(`[CEF dev] Downloading pinned Windows x86 SDK to ${archive}`);
    await rm(partialArchive, { force: true });
    await run("curl.exe", [
      "--fail",
      "--location",
      "--output",
      partialArchive,
      url,
    ]);
    await rename(partialArchive, archive);
  }
  console.log("[CEF dev] Extracting SDK (this only happens once).");
  await run("tar.exe", ["-xf", archive, "-C", cacheRoot]);
  if (!(await exists(path.join(cefRoot, "CMakeLists.txt")))) {
    const entries = await readdir(cacheRoot);
    throw new Error(
      `CEF SDK extraction failed. Cache contains: ${entries.join(", ")}`,
    );
  }
}

async function stopDevelopmentCefHost() {
  if (process.platform !== "win32") return;
  const hostPath = path.join(runtime, "btui_cef_host.exe");
  const script = `
$resolvedHost = [System.IO.Path]::GetFullPath($env:BTUI_CEF_STOP_HOST)
$hosts = Get-CimInstance Win32_Process -Filter "Name = 'btui_cef_host.exe'" |
  Where-Object {
    $_.ExecutablePath -and
    [System.IO.Path]::GetFullPath($_.ExecutablePath).Equals(
      $resolvedHost,
      [System.StringComparison]::OrdinalIgnoreCase
    )
  }
foreach ($hostProcess in $hosts) {
  Write-Host "[CEF dev] Stopping stale development host PID $($hostProcess.ProcessId)."
  Stop-Process -Id $hostProcess.ProcessId -Force
}
`;
  await run(
    "powershell.exe",
    ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
    { env: { ...process.env, BTUI_CEF_STOP_HOST: hostPath } },
  );
}

async function build() {
  await ensureCefSdk();
  await stopDevelopmentCefHost();
  console.log("[CEF dev] Configuring native host and x86 bridge.");
  await run("cmake", [
    "-S",
    "native/btui-ingame",
    "-B",
    buildRoot,
    "-A",
    "Win32",
    "-DBTUI_BUILD_BRIDGE=ON",
    "-DBTUI_BUILD_CEF_HOST=ON",
    `-DBTUI_CEF_ROOT=${cefRoot}`,
  ]);
  await run("cmake", [
    "--build",
    buildRoot,
    "--config",
    "Release",
    "--parallel",
  ]);
  console.log(`[CEF dev] Runtime ready at ${runtime}`);
}

async function installDevelopmentBridge() {
  const appData = process.env.APPDATA;
  if (!appData)
    throw new Error("APPDATA is not set; cannot locate the launcher config.");
  const configPath = path.join(appData, "bt-launcher", "config.json");
  const config = JSON.parse(await readFile(configPath, "utf8"));
  if (typeof config.gamePath !== "string" || !config.gamePath.trim())
    throw new Error(
      `No game path is configured in ${configPath}. Select the game directory in the launcher first.`,
    );

  const gameRoot = path.resolve(config.gamePath);
  const gameExecutable = path.join(gameRoot, "game1127.dll");
  if (!(await exists(gameExecutable)))
    throw new Error(`game1127.dll was not found in ${gameRoot}.`);

  const source = developmentBridgeOverride
    ? path.resolve(developmentBridgeOverride)
    : path.join(runtime, "btui_game_bridge.dll");
  const destination = path.join(gameRoot, "btui_game_bridge.dll");
  const backup = path.join(gameRoot, "btui_game_bridge.dll.pre-local-cef.bak");
  if (!(await exists(source)))
    throw new Error(`Development bridge was not found at ${source}.`);
  if ((await exists(destination)) && !(await exists(backup)))
    await copyFile(destination, backup);

  try {
    await copyFile(source, destination);
  } catch (error) {
    throw new Error(
      `Could not install the development bridge at ${destination}. Close DAoC and run npm run local:cef again.`,
      { cause: error },
    );
  }
  console.log(
    `[CEF dev] Installed ${source} as the development bridge at ${destination}`,
  );
}

await build();
if (positionalArguments[0] === "run") {
  const environment = positionalArguments[1] ?? "local";
  if (environment !== "local" && environment !== "prod") {
    throw new Error(
      `Unknown CEF launcher environment '${environment}'. Use 'local' or 'prod'.`,
    );
  }
  await installDevelopmentBridge();
  console.log(
    `[CEF dev] Starting ${environment} launcher with client patching disabled.`,
  );
  if (runAsAdministrator)
    console.log(
      "[CEF dev] Administrator mode requested; Windows will prompt for elevation and the Chromium sandbox stays off.",
    );
  const npmCli = process.env.npm_execpath;
  const command = npmCli
    ? process.execPath
    : process.platform === "win32"
      ? "npm.cmd"
      : "npm";
  const args = npmCli
    ? [npmCli, "run", environment]
    : ["run", environment];
  await run(command, args, {
    env: {
      ...process.env,
      BTUI_CEF_DEV_RUNTIME: runtime,
      VITE_SKIP_CLIENT_PATCHING: "true",
      ...(runAsAdministrator ? { BLACKTHORN_LAUNCHER_ADMIN: "1" } : {}),
    },
  });
}
