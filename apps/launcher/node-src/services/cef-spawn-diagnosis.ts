import { open } from "node:fs/promises";
import path from "node:path";
import { resolveWindowsPowerShellPath } from "./processes.ts";
import type { ProcessAdapter } from "./types.ts";

/**
 * Why Windows refused to start the CEF host.
 *
 * Node reports most CreateProcess refusals that libuv has no errno for as
 * `spawn UNKNOWN` and drops the Win32 code, so the launcher looks for the
 * usual culprits itself: a host exe that antivirus removed or emptied, a
 * Defender detection naming the host, or Smart App Control (which blocks
 * unsigned programs with no reputation).
 */
export type CefSpawnBlockCause =
  | "missing"
  | "damaged"
  | "defender"
  | "smart-app-control";

export interface CefSpawnBlock {
  cause: CefSpawnBlockCause;
  detail: string;
}

/** Error carrying the diagnosis, so the IPC layer can give precise guidance. */
export type CefSpawnBlockError = Error & { cefSpawnBlock?: CefSpawnBlock };

const QUERY_TIMEOUT_MS = 8000;

/**
 * Lists Defender detections whose resources name `executable`'s file name.
 * Prints one `threat|resource` line each; no output when Defender is not the
 * active antivirus.
 */
function defenderQuery(fileName: string): string {
  const needle = fileName.replaceAll("'", "''");
  return [
    "$ErrorActionPreference = 'SilentlyContinue'",
    `$needle = '${needle}'`,
    "$names = @{}",
    "Get-MpThreat | ForEach-Object { $names[[string]$_.ThreatID] = $_.ThreatName }",
    "Get-MpThreatDetection | Where-Object { ($_.Resources -join ' ') -like ('*' + $needle + '*') } |",
    "  Sort-Object InitialDetectionTime -Descending | Select-Object -First 3 | ForEach-Object {",
    "    $resource = @($_.Resources | Where-Object { $_ -like ('*' + $needle + '*') })[0]",
    "    '{0}|{1}' -f $names[[string]$_.ThreatID], $resource",
    "  }",
  ].join("\n");
}

async function readHeader(file: string): Promise<Buffer | "missing"> {
  let handle;
  try {
    handle = await open(file, "r");
  } catch (error) {
    const code = (error as NodeJS.ErrnoException).code;
    if (code === "ENOENT" || code === "ENOTDIR") return "missing";
    throw error;
  }
  try {
    const buffer = Buffer.alloc(2);
    const { bytesRead } = await handle.read(buffer, 0, 2, 0);
    return buffer.subarray(0, bytesRead);
  } finally {
    await handle.close();
  }
}

async function checkFile(
  executable: string,
): Promise<CefSpawnBlock | undefined> {
  let header;
  try {
    header = await readHeader(executable);
  } catch {
    // Locked or unreadable: leave it to the other checks.
    return undefined;
  }
  if (header === "missing")
    return {
      cause: "missing",
      detail: `${path.win32.basename(executable)} is missing from the runtime folder`,
    };
  if (header.length < 2 || header[0] !== 0x4d || header[1] !== 0x5a)
    return {
      cause: "damaged",
      detail: `${path.win32.basename(executable)} is empty or not a Windows program`,
    };
  return undefined;
}

async function checkDefender(
  executable: string,
  processes: Pick<ProcessAdapter, "run">,
  environment: NodeJS.ProcessEnv,
): Promise<CefSpawnBlock | undefined> {
  const fileName = path.win32.basename(executable);
  const result = await processes.run(
    resolveWindowsPowerShellPath(environment),
    [
      "-NoProfile",
      "-NonInteractive",
      "-ExecutionPolicy",
      "Bypass",
      "-Command",
      defenderQuery(fileName),
    ],
    { timeout: QUERY_TIMEOUT_MS },
  );
  const line = result.stdout
    .split(/\r?\n/)
    .map((item) => item.trim())
    .find((item) => item.includes("|"));
  if (!line) return undefined;
  const [threat] = line.split("|");
  return {
    cause: "defender",
    detail: threat
      ? `Microsoft Defender flagged ${fileName} as ${threat}`
      : `Microsoft Defender flagged ${fileName}`,
  };
}

async function checkSmartAppControl(
  processes: Pick<ProcessAdapter, "run">,
  environment: NodeJS.ProcessEnv,
): Promise<CefSpawnBlock | undefined> {
  const systemRoot = environment.SystemRoot ?? environment.windir;
  const reg = systemRoot
    ? path.win32.join(systemRoot, "System32", "reg.exe")
    : "reg.exe";
  const result = await processes.run(
    reg,
    [
      "query",
      "HKLM\\SYSTEM\\CurrentControlSet\\Control\\CI\\Policy",
      "/v",
      "VerifiedAndReputablePolicyState",
    ],
    { timeout: QUERY_TIMEOUT_MS },
  );
  // 0 = off, 1 = on (enforcing), 2 = evaluation (does not block).
  const match =
    /VerifiedAndReputablePolicyState\s+REG_DWORD\s+0x([0-9a-f]+)/i.exec(
      result.stdout,
    );
  if (!match || Number.parseInt(match[1], 16) !== 1) return undefined;
  return {
    cause: "smart-app-control",
    detail: "Windows Smart App Control is on",
  };
}

/**
 * Best-effort diagnosis of a Windows `spawn UNKNOWN` for the CEF host.
 * Never throws; returns undefined when no cause was found (for example a
 * third-party antivirus, which the launcher cannot query).
 */
export async function diagnoseCefHostSpawnBlock(
  executable: string,
  options: {
    processes: Pick<ProcessAdapter, "run">;
    environment?: NodeJS.ProcessEnv;
  },
): Promise<CefSpawnBlock | undefined> {
  const environment = options.environment ?? process.env;
  const file = await checkFile(executable);
  if (file) return file;
  const [defender, smartAppControl] = await Promise.all([
    checkDefender(executable, options.processes, environment).catch(
      () => undefined,
    ),
    checkSmartAppControl(options.processes, environment).catch(() => undefined),
  ]);
  return defender ?? smartAppControl;
}
