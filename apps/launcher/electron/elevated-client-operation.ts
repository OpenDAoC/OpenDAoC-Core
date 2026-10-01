import { spawn } from "node:child_process";
import {
  appendFile,
  mkdtemp,
  mkdir,
  readFile,
  open,
  rm,
  writeFile,
} from "node:fs/promises";
import type { FileHandle } from "node:fs/promises";
import path from "node:path";
import { StringDecoder } from "node:string_decoder";
import type {
  ClientOperationProgress,
  ClientUpdateMode,
} from "../node-src/services/client-operations.ts";
import {
  ELEVATED_CLIENT_WORKER_SWITCH,
  resolveWindowsPowerShellPath,
} from "./windows-elevation.js";

export type ElevatedClientOperation =
  | { kind: "install_game" }
  | { kind: "patch_client" }
  | { kind: "client_update"; mode: ClientUpdateMode };

type WorkerRequest = { operation: ElevatedClientOperation };

type WorkerStatus =
  | {
      status: "running";
      progress?: ClientOperationProgress;
      pid?: number;
    }
  | {
      status: "complete";
      result: unknown;
      progress?: ClientOperationProgress;
      pid?: number;
    }
  | { status: "failed"; message: string; pid?: number };

const POLL_INTERVAL_MS = 100;
const STATUS_WRITE_RETRIES = 3;

type StatusReadCursor = {
  offset: number;
  pending: string;
  decoder: StringDecoder;
};

function statusPath(jobPath: string): string {
  return `${jobPath}.status.ndjson`;
}

function runPowerShell(
  script: string,
  environment: NodeJS.ProcessEnv,
  signal?: AbortSignal,
): Promise<{ exitCode: number; stdout: string; stderr: string }> {
  return new Promise((resolve, reject) => {
    const child = spawn(
      resolveWindowsPowerShellPath(),
      ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script],
      {
        env: environment,
        windowsHide: true,
        stdio: ["ignore", "pipe", "pipe"],
      },
    );
    const removeAbortListener = () =>
      signal?.removeEventListener("abort", abort);
    const abort = () => child.kill();
    let stdout = "";
    let stderr = "";
    child.stdout?.on("data", (chunk: Buffer) => {
      stdout += chunk.toString();
    });
    child.stderr?.on("data", (chunk: Buffer) => {
      stderr += chunk.toString();
    });
    child.once("error", (error) => {
      removeAbortListener();
      reject(error);
    });
    child.once("close", (exitCode) => {
      removeAbortListener();
      resolve({ exitCode: exitCode ?? 1, stdout, stderr });
    });
    if (signal?.aborted) abort();
    else signal?.addEventListener("abort", abort, { once: true });
  });
}

async function readStatuses(
  file: string,
  cursor: StatusReadCursor,
): Promise<WorkerStatus[]> {
  let handle: FileHandle | undefined;
  try {
    handle = await open(file, "r");
    const size = (await handle.stat()).size;
    if (size < cursor.offset) {
      cursor.offset = 0;
      cursor.pending = "";
      cursor.decoder = new StringDecoder("utf8");
    }
    const available = size - cursor.offset;
    if (available <= 0) return [];
    const buffer = Buffer.allocUnsafe(available);
    const { bytesRead } = await handle.read(
      buffer,
      0,
      available,
      cursor.offset,
    );
    cursor.offset += bytesRead;
    const lines =
      `${cursor.pending}${cursor.decoder.write(buffer.subarray(0, bytesRead))}`.split(
        "\n",
      );
    cursor.pending = lines.pop() ?? "";
    const statuses: WorkerStatus[] = [];
    for (const line of lines) {
      if (!line) continue;
      try {
        statuses.push(JSON.parse(line) as WorkerStatus);
      } catch {
        // A malformed record cannot affect later newline-delimited records.
      }
    }
    return statuses;
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === "ENOENT") return [];
    throw error;
  } finally {
    await handle?.close();
  }
}

async function writeStatus(file: string, status: WorkerStatus): Promise<void> {
  let lastError: unknown;
  for (let attempt = 0; attempt < STATUS_WRITE_RETRIES; attempt++) {
    try {
      await appendFile(file, `${JSON.stringify(status)}\n`, {
        encoding: "utf8",
        mode: 0o600,
      });
      return;
    } catch (error) {
      lastError = error;
      if (attempt + 1 < STATUS_WRITE_RETRIES)
        await new Promise((resolve) => setTimeout(resolve, 25 * (attempt + 1)));
    }
  }
  throw lastError;
}

export class ElevatedClientWorkerStatus {
  private writeQueue: Promise<void> = Promise.resolve();
  private pendingProgress: ClientOperationProgress | undefined;
  private latestProgress: ClientOperationProgress | undefined;
  private progressTimer: NodeJS.Timeout | undefined;

  public constructor(private readonly jobPath: string) {}

  public update(progress: ClientOperationProgress): void {
    this.latestProgress = progress;
    if (
      progress.event === "progress" ||
      progress.event === "verification" ||
      progress.event === "scanning"
    ) {
      this.pendingProgress = progress;
      if (this.progressTimer) return;
      this.progressTimer = setTimeout(() => {
        this.progressTimer = undefined;
        this.queuePendingProgress();
      }, 100);
      return;
    }

    // Structural events are written individually so polling cannot skip the
    // download plan or file boundaries needed to calculate a percentage.
    this.queuePendingProgress();
    void this.enqueue({
      status: "running",
      progress,
      pid: process.pid,
    });
  }

  public async start(): Promise<void> {
    await this.enqueue({ status: "running", pid: process.pid });
  }

  public async complete(result: unknown): Promise<void> {
    await this.flushProgress();
    await this.enqueue({
      status: "complete",
      result: result ?? null,
      progress: this.latestProgress,
      pid: process.pid,
    });
  }

  public async fail(error: unknown): Promise<void> {
    await this.flushProgress();
    await this.enqueue({
      status: "failed",
      message: error instanceof Error ? error.message : String(error),
      pid: process.pid,
    });
  }

  private async flushProgress(): Promise<void> {
    if (this.progressTimer) {
      clearTimeout(this.progressTimer);
      this.progressTimer = undefined;
    }
    this.queuePendingProgress();
    await this.writeQueue;
  }

  private queuePendingProgress(): void {
    const latest = this.pendingProgress;
    this.pendingProgress = undefined;
    if (latest)
      void this.enqueue({
        status: "running",
        progress: latest,
        pid: process.pid,
      });
  }

  private enqueue(status: WorkerStatus): Promise<void> {
    this.writeQueue = this.writeQueue
      .catch(() => {})
      .then(() => writeStatus(statusPath(this.jobPath), status));
    return this.writeQueue;
  }
}

function validateOperation(value: unknown): ElevatedClientOperation {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("Invalid elevated client operation request.");
  const operation = (value as { operation?: unknown }).operation;
  if (!operation || typeof operation !== "object" || Array.isArray(operation))
    throw new Error("Invalid elevated client operation.");
  const kind = (operation as { kind?: unknown }).kind;
  if (kind === "install_game" || kind === "patch_client") return { kind };
  const mode = (operation as { mode?: unknown }).mode;
  if (
    kind === "client_update" &&
    (mode === "installing" || mode === "repairing" || mode === "entering-realm")
  )
    return { kind, mode };
  throw new Error("Unsupported elevated client operation.");
}

function terminateWindowsProcessTree(pid: number): Promise<void> {
  return new Promise((resolve) => {
    const child = spawn("taskkill.exe", ["/PID", String(pid), "/T", "/F"], {
      windowsHide: true,
      stdio: "ignore",
    });
    child.once("error", () => resolve());
    child.once("close", () => resolve());
  });
}

export async function readElevatedClientWorkerRequest(
  jobPath: string,
): Promise<WorkerRequest> {
  const request = JSON.parse(await readFile(jobPath, "utf8")) as unknown;
  return { operation: validateOperation(request) };
}

export function elevatedClientWorkerJobPath(): string | undefined {
  const index = process.argv.indexOf(ELEVATED_CLIENT_WORKER_SWITCH);
  const value = process.argv[index + 1];
  return index >= 0 && typeof value === "string" && value.length > 0
    ? path.resolve(value)
    : undefined;
}

export async function runElevatedClientOperation(options: {
  executable: string;
  userData: string;
  operation: ElevatedClientOperation;
  onProgress?: (progress: ClientOperationProgress) => void;
  signal?: AbortSignal;
  preparedPlanKey?: string;
}): Promise<unknown> {
  options.signal?.throwIfAborted();
  await mkdir(options.userData, { recursive: true });
  const jobDirectory = await mkdtemp(
    path.join(options.userData, "elevated-client-"),
  );
  const jobPath = path.join(jobDirectory, "request.json");
  const resultPath = statusPath(jobPath);
  let workerPid: number | undefined;
  let completed = false;
  let removeAbortListener: (() => void) | undefined;
  try {
    await writeFile(jobPath, JSON.stringify({ operation: options.operation }), {
      encoding: "utf8",
      mode: 0o600,
    });
    const powershell = await runPowerShell(
      "$process = Start-Process -FilePath $env:BLACKTHORN_LAUNCHER_EXE -ArgumentList @('--blackthorn-elevated-client-worker', $env:BLACKTHORN_CLIENT_JOB) -WorkingDirectory $env:BLACKTHORN_LAUNCHER_CWD -Verb RunAs -PassThru -ErrorAction Stop; [Console]::Out.Write($process.Id)",
      {
        ...process.env,
        BLACKTHORN_LAUNCHER_EXE: options.executable,
        BLACKTHORN_CLIENT_JOB: jobPath,
        BLACKTHORN_CLIENT_ROOT: options.userData,
        BLACKTHORN_LAUNCHER_CWD: path.dirname(options.executable),
        ...(options.preparedPlanKey
          ? { BLACKTHORN_PREPARED_PLAN_KEY: options.preparedPlanKey }
          : {}),
      },
      options.signal,
    );
    if (powershell.exitCode !== 0)
      throw new Error(
        `Windows elevation was cancelled or failed.${powershell.stderr.trim() ? ` ${powershell.stderr.trim()}` : ""}`,
      );
    const parsedWorkerPid = Number.parseInt(powershell.stdout.trim(), 10);
    if (Number.isSafeInteger(parsedWorkerPid) && parsedWorkerPid > 0)
      workerPid = parsedWorkerPid;

    const signal = options.signal;
    const abortPromise = signal
      ? new Promise<never>((_resolve, reject) => {
          const abort = () =>
            reject(
              signal.reason ??
                new Error("Elevated client operation was cancelled."),
            );
          removeAbortListener = () =>
            signal.removeEventListener("abort", abort);
          if (signal.aborted) abort();
          else signal.addEventListener("abort", abort, { once: true });
        })
      : undefined;

    const statusCursor: StatusReadCursor = {
      offset: 0,
      pending: "",
      decoder: new StringDecoder("utf8"),
    };
    for (;;) {
      const statuses = await readStatuses(resultPath, statusCursor);
      for (const status of statuses) {
        const statusPid = status.pid;
        if (
          typeof statusPid === "number" &&
          Number.isSafeInteger(statusPid) &&
          statusPid > 0
        )
          workerPid = statusPid;
        if (status.status !== "failed" && status.progress)
          options.onProgress?.(status.progress);
        if (status.status === "complete") {
          completed = true;
          return status.result;
        }
        if (status.status === "failed") throw new Error(status.message);
      }
      const delay = new Promise<void>((resolve) =>
        setTimeout(resolve, POLL_INTERVAL_MS),
      );
      if (abortPromise) await Promise.race([delay, abortPromise]);
      else await delay;
    }
  } finally {
    removeAbortListener?.();
    if (!completed && workerPid) await terminateWindowsProcessTree(workerPid);
    await rm(jobDirectory, { recursive: true, force: true }).catch(() => {});
  }
}
