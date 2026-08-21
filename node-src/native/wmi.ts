import { execFile, type ExecFileException } from "node:child_process";
import { promisify } from "node:util";
import type { WindowsInventoryQuery } from "../services/hwid.ts";
import { resolveWindowsPowerShellPath } from "../services/processes.ts";

export interface CommandExecutor {
  run(
    file: string,
    args: readonly string[],
  ): Promise<{ stdout: string; stderr: string }>;
}

const execFileAsync = promisify(execFile);

export function createPowerShellExecutor(): CommandExecutor {
  return {
    async run(file, args) {
      try {
        const resolvedFile =
          process.platform === "win32" &&
          file.toLowerCase() === "powershell.exe"
            ? resolveWindowsPowerShellPath()
            : file;
        const result = await execFileAsync(resolvedFile, [...args], {
          encoding: "utf8",
          windowsHide: true,
          maxBuffer: 4 * 1024 * 1024,
        });
        return { stdout: result.stdout, stderr: result.stderr };
      } catch (error) {
        const failure = error as ExecFileException & { stderr?: string };
        throw new Error(
          `WMI PowerShell query failed: ${failure.stderr?.trim() || failure.message}`,
          {
            cause: error,
          },
        );
      }
    },
  };
}

/** WMI/CIM adapter with no shell interpolation; the WQL travels as base64 JSON. */
export class PowerShellWmiQuery implements WindowsInventoryQuery {
  private readonly executor: CommandExecutor;

  public constructor(executor: CommandExecutor = createPowerShellExecutor()) {
    this.executor = executor;
  }

  async query(wql: string): Promise<Record<string, unknown>[]> {
    if (!wql.trim()) throw new Error("WMI query cannot be empty.");
    const encoded = Buffer.from(wql, "utf8").toString("base64");
    const script = [
      `$q=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('${encoded}'))`,
      "@(Get-CimInstance -Query $q -ErrorAction Stop) | ConvertTo-Json -Compress -Depth 4",
    ].join("; ");
    const { stdout } = await this.executor.run("powershell.exe", [
      "-NoLogo",
      "-NoProfile",
      "-NonInteractive",
      "-ExecutionPolicy",
      "Bypass",
      "-Command",
      script,
    ]);
    if (!stdout.trim()) return [];
    let value: unknown;
    try {
      value = JSON.parse(stdout);
    } catch (error) {
      throw new Error("WMI returned invalid JSON.", { cause: error });
    }
    const rows = Array.isArray(value) ? value : [value];
    if (
      !rows.every(
        (row) => row !== null && typeof row === "object" && !Array.isArray(row),
      )
    )
      throw new Error("WMI returned an unexpected result shape.");
    return rows as Record<string, unknown>[];
  }
}
