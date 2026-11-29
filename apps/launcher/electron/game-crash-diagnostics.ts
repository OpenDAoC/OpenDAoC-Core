import { execFile } from "node:child_process";
import { readdir, readFile, stat } from "node:fs/promises";
import path from "node:path";
import { promisify } from "node:util";

const execFileAsync = promisify(execFile);

export type GameExitClassification =
  | "clean-exit"
  | "crash"
  | "terminated"
  | "abnormal-exit";

export interface GameExitSummary {
  processId: number;
  executable: string;
  startedAt: string;
  endedAt: string;
  durationMs: number;
  exitCode: number | null;
  exitCodeHex: string | null;
  exitStatus: string | undefined;
  signal: string | null;
  classification: GameExitClassification;
}

export interface WindowsApplicationEvent {
  eventId: number;
  provider: string;
  timeCreated: string;
  data: Record<string, string>;
}

export interface GameCrashDiagnosticsLogger {
  info(message: string, details?: unknown): void;
  warn(message: string, details?: unknown): void;
  error(message: string, details?: unknown): void;
}

export interface GameExitDiagnosticsOptions {
  processId: number;
  executable: string;
  startedAt: Date;
  exitCode: number | null;
  signal?: string | null;
  platform?: string;
  logger?: GameCrashDiagnosticsLogger;
  /** Folder of game1127.dll; btmod writes crash reports to its crashes/. */
  gameDirectory?: string;
}

/** A report btmod's crash handler (native/btui-ingame btmod/crash_report.h) wrote. */
export interface BtmodCrashReport {
  path: string;
  dumpPath?: string;
  summary: string[];
}

const WINDOWS_EXIT_STATUS_NAMES = new Map<number, string>([
  [0xc0000005, "STATUS_ACCESS_VIOLATION"],
  [0xc0000006, "STATUS_IN_PAGE_ERROR"],
  [0xc000001d, "STATUS_ILLEGAL_INSTRUCTION"],
  [0xc0000094, "STATUS_INTEGER_DIVIDE_BY_ZERO"],
  [0xc0000095, "STATUS_INTEGER_OVERFLOW"],
  [0xc0000135, "STATUS_DLL_NOT_FOUND"],
  [0xc0000139, "STATUS_ENTRYPOINT_NOT_FOUND"],
  [0xc000013a, "STATUS_CONTROL_C_EXIT"],
  [0xc0000142, "STATUS_DLL_INIT_FAILED"],
  [0xc0000374, "STATUS_HEAP_CORRUPTION"],
  [0xc0000409, "STATUS_STACK_BUFFER_OVERRUN"],
  [0x40000015, "STATUS_FATAL_APP_EXIT"],
  [0x80000003, "STATUS_BREAKPOINT"],
]);

function asUnsignedExitCode(exitCode: number): number {
  return exitCode >>> 0;
}

export function formatWindowsExitCode(
  exitCode: number | null | undefined,
): string | null {
  if (exitCode === null || exitCode === undefined) return null;
  return `0x${asUnsignedExitCode(exitCode).toString(16).padStart(8, "0").toUpperCase()}`;
}

export function windowsExitStatusName(
  exitCode: number | null | undefined,
): string | undefined {
  if (exitCode === null || exitCode === undefined) return undefined;
  return WINDOWS_EXIT_STATUS_NAMES.get(asUnsignedExitCode(exitCode));
}

export function classifyGameExit(
  exitCode: number | null,
  signal: string | null | undefined = null,
): GameExitClassification {
  if (exitCode === 0) return "clean-exit";
  if (signal) return "terminated";
  if (exitCode === null) return "abnormal-exit";

  const unsigned = asUnsignedExitCode(exitCode);
  if (unsigned === 0xc000013a) return "terminated";
  if (
    unsigned === 0x40000015 ||
    unsigned === 0x80000003 ||
    unsigned >= 0xc0000000
  )
    return "crash";
  return "abnormal-exit";
}

export function summarizeGameExit(
  options: GameExitDiagnosticsOptions,
  endedAt = new Date(),
): GameExitSummary {
  const classification = classifyGameExit(options.exitCode, options.signal);
  return {
    processId: options.processId,
    executable: options.executable,
    startedAt: options.startedAt.toISOString(),
    endedAt: endedAt.toISOString(),
    durationMs: Math.max(0, endedAt.getTime() - options.startedAt.getTime()),
    exitCode: options.exitCode,
    exitCodeHex: formatWindowsExitCode(options.exitCode),
    exitStatus: windowsExitStatusName(options.exitCode),
    signal: options.signal ?? null,
    classification,
  };
}

function parseWindowsApplicationEventJson(
  stdout: string,
): WindowsApplicationEvent[] {
  const trimmed = stdout.trim();
  if (!trimmed) return [];
  const parsed: unknown = JSON.parse(trimmed);
  const entries = Array.isArray(parsed) ? parsed : [parsed];
  return entries.flatMap((entry) => {
    if (!entry || typeof entry !== "object") return [];
    const value = entry as Record<string, unknown>;
    const data = value.data;
    return [
      {
        eventId: Number(value.id),
        provider: String(value.provider ?? ""),
        timeCreated: String(value.timeCreated ?? ""),
        data:
          data && typeof data === "object"
            ? Object.fromEntries(
                Object.entries(data as Record<string, unknown>).map(
                  ([key, item]) => [key, String(item ?? "")],
                ),
              )
            : {},
      },
    ];
  });
}

function dataValue(
  data: Record<string, string>,
  name: string,
): string | undefined {
  const key = Object.keys(data).find(
    (candidate) => candidate.toLowerCase() === name.toLowerCase(),
  );
  return key ? data[key] : undefined;
}

function eventProcessId(event: WindowsApplicationEvent): number | undefined {
  const raw = dataValue(event.data, "ProcessId");
  if (!raw) return undefined;
  const value = /^0x/u.test(raw)
    ? Number.parseInt(raw.slice(2), 16)
    : Number(raw);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

function eventMentionsExecutable(
  event: WindowsApplicationEvent,
  executable: string,
): boolean {
  const executableName = path.win32.basename(executable).toLowerCase();
  if (!executableName) return false;
  return Object.entries(event.data).some(([key, value]) => {
    const normalizedKey = key.toLowerCase();
    if (
      !normalizedKey.includes("name") &&
      !normalizedKey.includes("path") &&
      !/^p\d+$/u.test(normalizedKey)
    )
      return false;
    const normalizedValue = value.toLowerCase().replaceAll("\\", "/");
    return (
      normalizedValue === executableName ||
      normalizedValue.endsWith(`/${executableName}`)
    );
  });
}

export function selectWindowsApplicationEvents(
  events: readonly WindowsApplicationEvent[],
  processId: number,
  executable: string,
  startedAt: Date,
  endedAt: Date,
): WindowsApplicationEvent[] {
  const earliest = startedAt.getTime() - 5_000;
  const latest = endedAt.getTime() + 10_000;
  return events.filter((event) => {
    const eventTime = Date.parse(event.timeCreated);
    if (
      !Number.isFinite(eventTime) ||
      eventTime < earliest ||
      eventTime > latest
    )
      return false;

    const eventPid = eventProcessId(event);
    return eventPid !== undefined
      ? eventPid === processId
      : eventMentionsExecutable(event, executable);
  });
}

const WINDOWS_APPLICATION_EVENT_QUERY = `
$events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Id = 1000, 1001; StartTime = [DateTime]::Now.AddMinutes(-10) } -MaxEvents 80 -ErrorAction SilentlyContinue)
$result = foreach ($event in $events) {
  $xml = [xml]$event.ToXml()
  $data = [ordered]@{}
  foreach ($item in @($xml.Event.EventData.Data)) {
    if ($null -ne $item.Name) { $data[[string]$item.Name] = [string]$item.'#text' }
  }
  [pscustomobject]@{
    id = [int]$event.Id
    provider = [string]$event.ProviderName
    timeCreated = [string]$event.TimeCreated.ToUniversalTime().ToString('o')
    data = $data
  }
}
if ($null -ne $result) { $result | ConvertTo-Json -Compress -Depth 5 }
`;

export async function queryWindowsApplicationEvents(): Promise<
  WindowsApplicationEvent[]
> {
  const result = await execFileAsync(
    "powershell.exe",
    [
      "-NoProfile",
      "-NonInteractive",
      "-ExecutionPolicy",
      "Bypass",
      "-Command",
      WINDOWS_APPLICATION_EVENT_QUERY,
    ],
    { windowsHide: true, maxBuffer: 512 * 1024, encoding: "utf8" },
  );
  return parseWindowsApplicationEventJson(result.stdout);
}

const REPORT_SUMMARY_LINE =
  /^(exception:|at:|access:|process exit|called from:|in a zone:|features:|thread:|\s+address space:|\s+largest free block:|\s+\d+\s+[0-9A-F]{8}\s)/u;

/** The lines of a btmod crash report worth putting in launcher.log. */
export function summarizeBtmodCrashReport(text: string): string[] {
  const lines = text.split(/\r?\n/u);
  const summary: string[] = [];
  let frames = 0;
  for (const line of lines) {
    if (!REPORT_SUMMARY_LINE.test(line)) continue;
    if (/^\s+\d+\s+[0-9A-F]{8}\s/u.test(line) && ++frames > 12) continue;
    summary.push(line.trim());
  }
  return summary;
}

/**
 * The btmod crash report for this game process: crashes/crash-*-<pid>.txt,
 * or under Wine (whose pids differ from the launcher's) the newest report
 * written since the game started.
 */
export async function findBtmodCrashReport(
  gameDirectory: string,
  processId: number,
  startedAt: Date,
): Promise<BtmodCrashReport | undefined> {
  const directory = path.join(gameDirectory, "crashes");
  let names: string[];
  try {
    names = (await readdir(directory)).filter((name) =>
      /^crash-\d{8}-\d{6}-\d+\.txt$/u.test(name),
    );
  } catch {
    return undefined;
  }
  let chosen = names
    .filter((name) => name.endsWith(`-${processId}.txt`))
    .sort()
    .at(-1);
  if (!chosen) {
    const recent: string[] = [];
    for (const name of names) {
      const info = await stat(path.join(directory, name)).catch(
        () => undefined,
      );
      if (info && info.mtimeMs >= startedAt.getTime() - 1_000)
        recent.push(name);
    }
    chosen = recent.sort().at(-1);
  }
  if (!chosen) return undefined;
  const reportPath = path.join(directory, chosen);
  const text = await readFile(reportPath, "utf8").catch(() => "");
  const dumpPath = reportPath.replace(/\.txt$/u, ".dmp");
  const hasDump = await stat(dumpPath).then(
    () => true,
    () => false,
  );
  return {
    path: reportPath,
    ...(hasDump ? { dumpPath } : {}),
    summary: summarizeBtmodCrashReport(text),
  };
}

export async function recordGameExit(
  options: GameExitDiagnosticsOptions,
): Promise<
  GameExitSummary & {
    windowsApplicationEvents?: WindowsApplicationEvent[];
    btmodCrashReport?: BtmodCrashReport;
  }
> {
  const logger = options.logger ?? console;
  const summary = summarizeGameExit(options);
  if (summary.classification === "clean-exit") {
    logger.info("[Game] process exited normally", summary);
    return summary;
  }

  let windowsApplicationEvents: WindowsApplicationEvent[] | undefined;
  if (options.platform === "win32" && summary.classification === "crash") {
    try {
      const events = await queryWindowsApplicationEvents();
      windowsApplicationEvents = selectWindowsApplicationEvents(
        events,
        options.processId,
        options.executable,
        options.startedAt,
        new Date(summary.endedAt),
      );
    } catch (error) {
      logger.warn("[Game crash] could not query Windows Application log", {
        processId: options.processId,
        error,
      });
    }
  }

  let btmodCrashReport: BtmodCrashReport | undefined;
  if (options.gameDirectory) {
    try {
      btmodCrashReport = await findBtmodCrashReport(
        options.gameDirectory,
        options.processId,
        options.startedAt,
      );
    } catch (error) {
      logger.warn("[Game crash] could not read the btmod crash report", {
        processId: options.processId,
        error,
      });
    }
  }

  const details = {
    ...summary,
    ...(windowsApplicationEvents
      ? { windowsApplicationEvents }
      : { windowsApplicationEvents: [] }),
    ...(btmodCrashReport ? { btmodCrashReport } : {}),
  };
  if (summary.classification === "crash")
    logger.error("[Game crash] process terminated abnormally", details);
  else logger.warn("[Game] process terminated", details);
  return details;
}
