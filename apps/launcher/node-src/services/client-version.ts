import { readFile, stat } from "node:fs/promises";
import path from "node:path";
import type { Platform, ProcessAdapter } from "./types.ts";

export interface WindowsFileVersionAdapter {
  getFileVersion(file: string): Promise<string | undefined>;
}

export class PowerShellFileVersionAdapter implements WindowsFileVersionAdapter {
  private readonly processes: Pick<ProcessAdapter, "run">;

  constructor(processes: Pick<ProcessAdapter, "run">) {
    this.processes = processes;
  }

  async getFileVersion(file: string): Promise<string | undefined> {
    if (
      !(await stat(file).then(
        (value) => value.isFile(),
        () => false,
      ))
    )
      return undefined;
    const result = await this.processes.run(
      "powershell.exe",
      [
        "-NoLogo",
        "-NoProfile",
        "-NonInteractive",
        "-Command",
        "[System.Diagnostics.FileVersionInfo]::GetVersionInfo($env:BT_CLIENT_VERSION_FILE).FileVersion",
      ],
      {
        env: { ...process.env, BT_CLIENT_VERSION_FILE: file },
        windowsHide: true,
      },
    );
    if (result.exitCode !== 0) return undefined;
    const version = result.stdout.trim();
    return /^\d+\.\d+\.\d+\.\d+$/.test(version) ? version : undefined;
  }
}

async function legacyVersionFile(gamePath: string): Promise<string> {
  return readFile(path.join(gamePath, "version.txt"), "utf8").catch(() => "0");
}

export async function getClientVersion(
  gamePath: string,
  options: { platform?: Platform; windows?: WindowsFileVersionAdapter } = {},
): Promise<string> {
  if (!gamePath.trim()) return "0";
  if ((options.platform ?? process.platform) === "win32" && options.windows) {
    const version = await options.windows.getFileVersion(
      path.join(gamePath, "game1127.dll"),
    );
    if (version) return version;
  }
  return legacyVersionFile(gamePath);
}
