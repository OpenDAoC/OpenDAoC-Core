import { spawnSync } from "node:child_process";
import path from "node:path";

/**
 * Chromium's Windows renderer sandbox cannot create its restricted child from
 * an unnecessarily elevated browser process on some Windows configurations.
 * Keep the UI at the user's normal integrity level by asking Explorer to
 * launch it, which is the same de-elevation mechanism used by Chromium.
 */
const UNELEVATED_RELAUNCH_SWITCH = "--blackthorn-unelevated-relaunch";
export const ELEVATED_CLIENT_WORKER_SWITCH =
  "--blackthorn-elevated-client-worker";

export function resolveWindowsPowerShellPath(): string {
  const systemRoot = process.env.SystemRoot ?? process.env.windir;
  return systemRoot
    ? path.win32.join(
        systemRoot,
        "System32",
        "WindowsPowerShell",
        "v1.0",
        "powershell.exe",
      )
    : "powershell.exe";
}

function isElevated(): boolean {
  try {
    const result = spawnSync(
      resolveWindowsPowerShellPath(),
      [
        "-NoLogo",
        "-NoProfile",
        "-NonInteractive",
        "-Command",
        "$p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent()); if ($p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { exit 0 }; exit 1",
      ],
      { windowsHide: true, timeout: 5_000 },
    );
    return result.status === 0;
  } catch {
    return false;
  }
}

function windowsCommandLine(arguments_: readonly string[]): string {
  return arguments_
    .map((value) => {
      if (!/[\s\t"]/.test(value) && value.length > 0) return value;
      return `"${value.replace(/(\\*)"/g, '$1$1\\"').replace(/(\\+)$/g, "$1$1")}"`;
    })
    .join(" ");
}

function relaunchThroughExplorer(): boolean {
  try {
    const result = spawnSync(
      resolveWindowsPowerShellPath(),
      [
        "-NoLogo",
        "-NoProfile",
        "-NonInteractive",
        "-Command",
        "$shell = New-Object -ComObject Shell.Application; $shell.ShellExecute($env:BLACKTHORN_LAUNCHER_EXE, $env:BLACKTHORN_LAUNCHER_ARGS, $env:BLACKTHORN_LAUNCHER_CWD, 'open', 1)",
      ],
      {
        windowsHide: true,
        timeout: 5_000,
        env: {
          ...process.env,
          BLACKTHORN_LAUNCHER_EXE: process.execPath,
          BLACKTHORN_LAUNCHER_ARGS: windowsCommandLine([
            ...process.argv.slice(1),
            UNELEVATED_RELAUNCH_SWITCH,
          ]),
          BLACKTHORN_LAUNCHER_CWD: process.cwd(),
        },
      },
    );
    return result.status === 0;
  } catch {
    return false;
  }
}

/**
 * Returns true when the current process launched a replacement and should
 * terminate immediately. It is intentionally a no-op outside Windows.
 */
export function relaunchUnelevatedIfNeeded(): boolean {
  if (process.platform !== "win32") return false;
  if (process.argv.includes(ELEVATED_CLIENT_WORKER_SWITCH)) return false;
  if (process.argv.includes(UNELEVATED_RELAUNCH_SWITCH)) {
    process.argv = process.argv.filter(
      (argument) => argument !== UNELEVATED_RELAUNCH_SWITCH,
    );
    console.info("Launcher is running at the normal user integrity level");
    return false;
  }

  if (!isElevated()) return false;
  if (relaunchThroughExplorer()) {
    console.warn(
      "Launcher was started elevated; relaunching through Windows Explorer to preserve the Chromium sandbox",
    );
    return true;
  }

  console.error(
    "Launcher is elevated and could not be relaunched through Windows Explorer; Chromium renderer sandbox startup may fail",
  );
  return false;
}
