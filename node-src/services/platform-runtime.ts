import { constants } from "node:fs";
import { access, readFile, stat } from "node:fs/promises";
import path from "node:path";
import type { Environment, Platform, ProcessAdapter } from "./types.ts";

export interface LinuxRuntimeStatus {
  isLinux: boolean;
  displayServer: "x11" | "wayland" | null;
  x11Available: boolean;
  waylandDetected: boolean;
  wineAvailable: boolean;
  selectedGameRunner: string | null;
}

export interface LinuxWinePreflightCheck {
  key:
    | "executable"
    | "version"
    | "prefix"
    | "windowsRuntime"
    | "gamePath"
    | "gameDependencies";
  status: "pass" | "warning" | "fail";
  message: string;
}

export interface LinuxWinePreflightResult {
  ready: boolean;
  executable: string;
  prefix: string | null;
  prefixArchitecture: "win32" | "win64" | null;
  checks: LinuxWinePreflightCheck[];
}

async function prefixArchitecture(
  prefix: string,
): Promise<"win32" | "win64" | null> {
  const header = await readFile(path.join(prefix, "system.reg"), "utf8").catch(
    () => "",
  );
  const match = /^#arch=(win32|win64)$/m.exec(header);
  return (match?.[1] as "win32" | "win64" | undefined) ?? null;
}

export async function checkLinuxWineSetup(options: {
  processes: Pick<ProcessAdapter, "commandExists" | "run">;
  platform?: Platform;
  environment?: Environment;
  wineExecutable?: string | null;
  winePrefix?: string | null;
  gamePath?: string | null;
  runWindowsRuntime?: boolean;
}): Promise<LinuxWinePreflightResult> {
  const platform = options.platform ?? process.platform;
  if (platform !== "linux")
    throw new Error("Wine setup checks are only available on Linux.");

  const environment = options.environment ?? process.env;
  const executable =
    options.wineExecutable?.trim() ||
    environment.BT_LAUNCHER_WINE_BINARY?.trim() ||
    "wine";
  const configuredPrefix =
    options.winePrefix?.trim() || environment.WINEPREFIX?.trim();
  const prefix =
    configuredPrefix ||
    (environment.HOME ? path.join(environment.HOME, ".wine") : null);
  const checks: LinuxWinePreflightCheck[] = [];

  const executableAvailable = await options.processes.commandExists(executable);
  checks.push({
    key: "executable",
    status: executableAvailable ? "pass" : "fail",
    message: executableAvailable
      ? `Wine executable found: ${executable}`
      : `Wine executable was not found or is not executable: ${executable}`,
  });

  let versionSucceeded = false;
  if (executableAvailable) {
    const version = await options.processes.run(executable, ["--version"], {
      env: { ...process.env, ...environment },
      timeout: 15_000,
    });
    versionSucceeded = version.exitCode === 0;
    checks.push({
      key: "version",
      status: versionSucceeded ? "pass" : "fail",
      message: versionSucceeded
        ? `Wine responded: ${version.stdout.trim() || executable}`
        : `Wine failed to start: ${version.stderr.trim() || `exit code ${version.exitCode}`}`,
    });
  } else {
    checks.push({
      key: "version",
      status: "fail",
      message: "Wine version could not be checked.",
    });
  }

  let prefixWritable = false;
  let architecture: "win32" | "win64" | null = null;
  if (!prefix) {
    checks.push({
      key: "prefix",
      status: "fail",
      message:
        "HOME and WINEPREFIX are unset, so Wine's prefix cannot be resolved.",
    });
  } else {
    const existing = await stat(prefix).catch(() => null);
    if (existing && !existing.isDirectory()) {
      checks.push({
        key: "prefix",
        status: "fail",
        message: `Wine prefix is not a directory: ${prefix}`,
      });
    } else {
      let writableTarget = existing ? prefix : path.dirname(prefix);
      while (!(await stat(writableTarget).catch(() => null))) {
        const parent = path.dirname(writableTarget);
        if (parent === writableTarget) break;
        writableTarget = parent;
      }
      prefixWritable = await access(writableTarget, constants.W_OK).then(
        () => true,
        () => false,
      );
      architecture = existing ? await prefixArchitecture(prefix) : null;
      checks.push({
        key: "prefix",
        status: prefixWritable ? "pass" : "fail",
        message: prefixWritable
          ? `${existing ? "Wine prefix is writable" : "Wine prefix can be created"}: ${prefix}${architecture ? ` (${architecture})` : ""}`
          : `Wine prefix is not writable and cannot be created: ${prefix}`,
      });
    }
  }

  let runtimeSucceeded = false;
  const runWindowsRuntime = options.runWindowsRuntime ?? true;
  if (
    runWindowsRuntime &&
    executableAvailable &&
    versionSucceeded &&
    prefix &&
    prefixWritable
  ) {
    const runtime = await options.processes.run(
      executable,
      ["cmd.exe", "/d", "/c", "exit", "0"],
      {
        env: {
          ...process.env,
          ...environment,
          WINEPREFIX: prefix,
          WINEDEBUG: "-all",
        },
        timeout: 45_000,
      },
    );
    runtimeSucceeded = runtime.exitCode === 0;
    checks.push({
      key: "windowsRuntime",
      status: runtimeSucceeded ? "pass" : "fail",
      message: runtimeSucceeded
        ? "Wine successfully ran a Windows command in this prefix."
        : `Wine could not run a Windows command in this prefix: ${runtime.stderr.trim() || `exit code ${runtime.exitCode}`}`,
    });
  } else if (runWindowsRuntime) {
    checks.push({
      key: "windowsRuntime",
      status: "fail",
      message:
        "Windows runtime check was skipped until Wine and the prefix are valid.",
    });
  }

  const gamePath = options.gamePath?.trim();
  let gameDependenciesReady = false;
  if (!gamePath) {
    checks.push({
      key: "gamePath",
      status: "warning",
      message: "No DAoC game directory is configured yet.",
    });
    checks.push({
      key: "gameDependencies",
      status: "warning",
      message: "DAoC runtime dependencies cannot be checked yet.",
    });
  } else {
    const camelot = path.join(gamePath, "camelot.exe");
    const gameExists = await stat(camelot).then(
      (value) => value.isFile(),
      () => false,
    );
    checks.push({
      key: "gamePath",
      status: gameExists ? "pass" : "warning",
      message: gameExists
        ? `DAoC client found: ${camelot}`
        : `camelot.exe was not found under ${gamePath}`,
    });
    const requiredDependencies = ["game1127.dll", "libxml2.dll", "mss32.dll"];
    const missingDependencies = (
      await Promise.all(
        requiredDependencies.map(async (file) => ({
          file,
          exists: await stat(path.join(gamePath, file)).then(
            (value) => value.isFile(),
            () => false,
          ),
        })),
      )
    )
      .filter(({ exists }) => !exists)
      .map(({ file }) => file);
    gameDependenciesReady = missingDependencies.length === 0;
    checks.push({
      key: "gameDependencies",
      status: gameDependenciesReady ? "pass" : "fail",
      message: gameDependenciesReady
        ? "DAoC runtime dependencies are present."
        : `The installed client is incomplete. Patch or reinstall it; missing: ${missingDependencies.join(", ")}.`,
    });
  }

  return {
    ready:
      executableAvailable &&
      versionSucceeded &&
      prefixWritable &&
      (runWindowsRuntime ? runtimeSucceeded : true) &&
      gameDependenciesReady,
    executable,
    prefix,
    prefixArchitecture: architecture,
    checks,
  };
}

export async function getLinuxRuntimeStatus(
  processes: Pick<ProcessAdapter, "commandExists">,
  platform: Platform = process.platform,
  environment: Environment = process.env,
  wineExecutable?: string | null,
): Promise<LinuxRuntimeStatus> {
  if (platform !== "linux") {
    return {
      isLinux: false,
      displayServer: null,
      x11Available: false,
      waylandDetected: false,
      wineAvailable: false,
      selectedGameRunner: null,
    };
  }
  const x11Available = Boolean(environment.DISPLAY);
  const waylandDetected = Boolean(environment.WAYLAND_DISPLAY);
  const wineCommand =
    wineExecutable?.trim() ||
    environment.BT_LAUNCHER_WINE_BINARY?.trim() ||
    "wine";
  const wineAvailable = await processes.commandExists(wineCommand);
  return {
    isLinux: true,
    displayServer: waylandDetected ? "wayland" : x11Available ? "x11" : null,
    x11Available,
    waylandDetected,
    wineAvailable,
    selectedGameRunner: wineCommand,
  };
}

export async function resolveLinuxGameRunner(
  processes: Pick<ProcessAdapter, "commandExists">,
  environment: Environment = process.env,
): Promise<string> {
  const configured =
    environment.BT_LAUNCHER_WINE_BINARY?.trim() ||
    environment.BT_LAUNCHER_GAME_RUNNER?.trim();
  if (configured) return configured;
  if (await processes.commandExists("wine")) return "wine";
  throw new Error(
    "Wine was not found. Install wine or configure the Wine executable in launcher settings.",
  );
}
