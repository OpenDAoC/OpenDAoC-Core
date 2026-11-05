import { app, dialog } from "electron";
import {
  createWriteStream,
  mkdirSync,
  renameSync,
  statSync,
  unlinkSync,
} from "node:fs";
import path from "node:path";
import { inspect } from "node:util";

let logFile = "";
let logStream: ReturnType<typeof createWriteStream> | undefined;

function format(value: unknown): string {
  if (value instanceof Error) return value.stack ?? value.message;
  return typeof value === "string" ? value : inspect(value, { depth: 5 });
}

function write(level: string, values: unknown[]): void {
  if (!logStream) return;
  try {
    // Buffered append: a sync write per console call blocked the main thread.
    logStream.write(
      `${new Date().toISOString()} [${level}] ${values.map(format).join(" ")}\n`,
    );
  } catch {
    // Logging must never take down the launcher.
  }
}

export function initializeLogging(): string {
  app.setAppLogsPath();
  const directory = app.getPath("logs");
  mkdirSync(directory, { recursive: true });
  logFile = path.join(directory, "launcher.log");
  const previousLog = path.join(directory, "launcher.previous.log");
  try {
    if (statSync(logFile).size > 5 * 1024 * 1024) {
      try {
        unlinkSync(previousLog);
      } catch {}
      renameSync(logFile, previousLog);
    }
  } catch {}
  logStream = createWriteStream(logFile, { flags: "a", encoding: "utf8" });
  logStream.on("error", () => {
    logStream = undefined;
  });

  for (const level of ["log", "info", "warn", "error"] as const) {
    const original = console[level].bind(console);
    console[level] = (...values: unknown[]) => {
      original(...values);
      write(level.toUpperCase(), values);
    };
  }

  process.on("uncaughtException", (error) => {
    console.error("Uncaught main-process exception", error);
    if (app.isReady())
      void dialog.showErrorBox(
        "Blackthorn Launcher error",
        `${error.stack ?? error}`,
      );
  });
  process.on("unhandledRejection", (reason) =>
    console.error("Unhandled main-process rejection", reason),
  );
  console.info(`Logging to ${logFile}`);
  console.info("Launcher process started", {
    version: app.getVersion(),
    packaged: app.isPackaged,
    platform: process.platform,
    arch: process.arch,
    electron: process.versions.electron,
    chrome: process.versions.chrome,
    node: process.versions.node,
    pid: process.pid,
  });
  return logFile;
}

export function getLogFilePath(): string {
  return logFile;
}
