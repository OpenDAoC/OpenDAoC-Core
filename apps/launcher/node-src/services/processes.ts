import { execFile, spawn, type SpawnOptions } from "node:child_process";
import { constants } from "node:fs";
import { access, readdir, readFile, readlink } from "node:fs/promises";
import path from "node:path";
import { promisify } from "node:util";
import type {
  CommandResult,
  Environment,
  Platform,
  ProcessAdapter,
  ProcessRecord,
} from "./types.ts";

const execFileAsync = promisify(execFile);
const DAOC_PROCESS_NAME = "game1127.dll";
const CAMELOT_PROCESS_NAMES = new Set(["camelot.exe", "camelot.bin"]);
const GAME_PROCESS_WRAPPER_NAMES = new Set([
  "umu-run",
  "wine",
  "wine64",
  "wine-preloader",
  "wineserver",
]);

/**
 * Resolve Windows' built-in process listing utility without relying on the
 * launcher's inherited PATH. Packaged Electron apps can be started with a
 * restricted PATH, while SystemRoot is still provided by Windows.
 */
export function resolveWindowsTasklistPath(
  environment: Environment = process.env,
): string {
  const systemRoot = environment.SystemRoot ?? environment.windir;
  return systemRoot
    ? path.win32.join(systemRoot, "System32", "tasklist.exe")
    : "tasklist.exe";
}

/**
 * Resolve Windows PowerShell without relying on the launcher's inherited PATH.
 *
 * A packaged Electron app can be started with a restricted PATH even though
 * Windows still provides the inbox PowerShell executable. The launcher uses
 * PowerShell for hardware identity and a few Windows fallbacks, so a
 * missing PATH entry must not make those features look unavailable.
 */
export function resolveWindowsPowerShellPath(
  environment: Environment = process.env,
): string {
  const systemRoot =
    environment.SystemRoot ?? environment.windir ?? environment.WINDIR;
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

/** Resolve Windows' built-in registry utility without relying on PATH. */
export function resolveWindowsRegPath(
  environment: Environment = process.env,
): string {
  const systemRoot =
    environment.SystemRoot ?? environment.windir ?? environment.WINDIR;
  return systemRoot
    ? path.win32.join(systemRoot, "System32", "reg.exe")
    : "reg.exe";
}

function parseTasklistCsv(text: string): ProcessRecord[] {
  const records: ProcessRecord[] = [];
  for (const line of text.split(/\r?\n/)) {
    const match = /^"((?:[^"]|"")*)","(\d+)"/.exec(line.trim());
    if (match)
      records.push({
        name: match[1].replaceAll('""', '"'),
        pid: Number(match[2]),
      });
  }
  return records;
}

function parsePs(text: string): ProcessRecord[] {
  const records: ProcessRecord[] = [];
  for (const line of text.split(/\r?\n/)) {
    const match = /^\s*(\d+)\s+(\S+)\s*(.*)$/.exec(line);
    if (!match) continue;
    const commandLine = match[3].trim();
    records.push({
      pid: Number(match[1]),
      name: path.basename(match[2]),
      executable: match[2],
      commandLine,
    });
  }
  return records;
}

async function listProcfs(): Promise<ProcessRecord[]> {
  const entries = await readdir("/proc", { withFileTypes: true });
  const records = await Promise.all(
    entries
      .filter((entry) => entry.isDirectory() && /^\d+$/.test(entry.name))
      .map(async (entry): Promise<ProcessRecord | undefined> => {
        const pid = Number(entry.name);
        const base = path.join("/proc", entry.name);
        try {
          const [name, commandLine, executable] = await Promise.all([
            readFile(path.join(base, "comm"), "utf8").then((value) =>
              value.trim(),
            ),
            readFile(path.join(base, "cmdline"), "utf8")
              .then((value) => value.replaceAll("\0", " ").trim())
              .catch(() => ""),
            readlink(path.join(base, "exe")).catch(() => undefined),
          ]);
          return { pid, name, commandLine, executable };
        } catch {
          // Processes may exit or be inaccessible while /proc is enumerated.
          return undefined;
        }
      }),
  );
  return records.filter((value): value is ProcessRecord => Boolean(value));
}

export function createSystemProcessAdapter(
  platform: Platform = process.platform,
  environment: Environment = process.env,
): ProcessAdapter {
  // Several pollers (activity monitor, launch wait, CEF lifecycle, position
  // attach) list processes at overlapping times. Callers that arrive while a
  // listing is running share it instead of spawning another tasklist.
  let inFlight: Promise<ProcessRecord[]> | undefined;
  const listShared = (): Promise<ProcessRecord[]> => {
    inFlight ??= listUncached().finally(() => {
      inFlight = undefined;
    });
    return inFlight.then((records) => [...records]);
  };
  async function listUncached(): Promise<ProcessRecord[]> {
      if (platform === "win32") {
        const { stdout } = await execFileAsync(
          resolveWindowsTasklistPath(environment),
          ["/FO", "CSV", "/NH"],
          { windowsHide: true },
        );
        return parseTasklistCsv(stdout);
      }
      try {
        const { stdout } = await execFileAsync("ps", [
          "-eo",
          "pid=,comm=,args=",
        ]);
        return parsePs(stdout);
      } catch (error) {
        if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
        return listProcfs();
      }
  }
  return {
    list: listShared,
    async commandExists(command) {
      const accessMode = platform === "win32" ? constants.F_OK : constants.X_OK;
      if (path.isAbsolute(command))
        return access(command, accessMode).then(
          () => true,
          () => false,
        );
      const separator = platform === "win32" ? ";" : ":";
      const extensions =
        platform === "win32"
          ? (environment.PATHEXT ?? ".EXE;.CMD;.BAT;.COM").split(";")
          : [""];
      for (const folder of (environment.PATH ?? "")
        .split(separator)
        .filter(Boolean)) {
        for (const extension of extensions) {
          if (
            await access(
              path.join(folder, command + extension.toLowerCase()),
              accessMode,
            ).then(
              () => true,
              () => false,
            )
          )
            return true;
          if (
            await access(
              path.join(folder, command + extension.toUpperCase()),
              accessMode,
            ).then(
              () => true,
              () => false,
            )
          )
            return true;
        }
      }
      return false;
    },
    async run(command, args, options) {
      try {
        const resolvedCommand =
          platform === "win32" && command.toLowerCase() === "powershell.exe"
            ? resolveWindowsPowerShellPath(environment)
            : command;
        const result = await execFileAsync(resolvedCommand, [...args], {
          windowsHide: platform === "win32",
          ...options,
          encoding: "utf8",
        });
        return { stdout: result.stdout, stderr: result.stderr, exitCode: 0 };
      } catch (error) {
        const failure = error as Error & {
          stdout?: string;
          stderr?: string;
          code?: number;
        };
        return {
          stdout: failure.stdout ?? "",
          stderr: failure.stderr ?? failure.message,
          exitCode: failure.code ?? 1,
        };
      }
    },
    spawn(command, args, options: SpawnOptions = {}) {
      return spawn(command, [...args], {
        stdio: ["ignore", "pipe", "pipe"],
        windowsHide: platform === "win32",
        ...options,
      });
    },
  };
}

function normalizedNames(record: ProcessRecord): string[] {
  return [
    record.name,
    record.executable ? path.basename(record.executable) : undefined,
  ]
    .filter((value): value is string => Boolean(value))
    .map((value) => value.toLowerCase());
}

export function findDaocProcess(
  records: readonly ProcessRecord[],
  excludedPids: ReadonlySet<number> = new Set(),
): ProcessRecord | undefined {
  const exact = records.find(
    (record) =>
      !excludedPids.has(record.pid) &&
      normalizedNames(record).includes(DAOC_PROCESS_NAME),
  );
  if (exact) return exact;
  return records.find(
    (record) =>
      !excludedPids.has(record.pid) &&
      record.commandLine?.toLowerCase().includes(DAOC_PROCESS_NAME),
  );
}

export function findCamelotProcess(
  records: readonly ProcessRecord[],
  excludedPids: ReadonlySet<number> = new Set(),
): ProcessRecord | undefined {
  return records.find(
    (record) =>
      !excludedPids.has(record.pid) &&
      normalizedNames(record).some((name) => CAMELOT_PROCESS_NAMES.has(name)),
  );
}

/**
 * Return the actual DAoC/Camelot process identities that can own the game
 * window. Wrapper processes such as Wine or a launcher are deliberately not
 * included unless their process name itself is the game executable.
 */
export function findGameProcesses(
  records: readonly ProcessRecord[],
  excludedPids: ReadonlySet<number> = new Set(),
): ProcessRecord[] {
  const matches = records.filter((record) => {
    if (excludedPids.has(record.pid)) return false;
    const names = normalizedNames(record);
    return (
      names.includes(DAOC_PROCESS_NAME) ||
      names.some((name) => CAMELOT_PROCESS_NAMES.has(name))
    );
  });
  const commandLineDaoc = records.filter((record) => {
    if (
      excludedPids.has(record.pid) ||
      matches.some((match) => match.pid === record.pid) ||
      normalizedNames(record).some((name) =>
        GAME_PROCESS_WRAPPER_NAMES.has(name),
      )
    )
      return false;
    return (
      record.commandLine?.toLowerCase().includes(DAOC_PROCESS_NAME) ?? false
    );
  });
  return [...matches, ...commandLineDaoc];
}

export function isCamelotRunning(records: readonly ProcessRecord[]): boolean {
  return findCamelotProcess(records) !== undefined;
}

export async function waitForDaocProcess(
  adapter: Pick<ProcessAdapter, "list">,
  options: {
    timeoutMs?: number;
    pollMs?: number;
    signal?: AbortSignal;
    delay?: (ms: number) => Promise<void>;
    excludePids?: readonly number[];
  } = {},
): Promise<ProcessRecord> {
  const timeoutMs = options.timeoutMs ?? 60_000;
  const pollMs = options.pollMs ?? 500;
  const delay =
    options.delay ??
    ((ms) => new Promise<void>((resolve) => setTimeout(resolve, ms)));
  const deadline = Date.now() + timeoutMs;
  do {
    options.signal?.throwIfAborted();
    const match = findDaocProcess(
      await adapter.list(),
      new Set(options.excludePids ?? []),
    );
    if (match) return match;
    await delay(pollMs);
  } while (Date.now() < deadline);
  throw new Error(
    `Timed out after ${Math.ceil(timeoutMs / 1000)}s waiting for ${DAOC_PROCESS_NAME} to start.`,
  );
}

export const processParsers = { parseTasklistCsv, parsePs };
