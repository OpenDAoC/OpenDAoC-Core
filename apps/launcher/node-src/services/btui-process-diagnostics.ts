import { readdir, readFile } from "node:fs/promises";
import path from "node:path";

export interface ProcessInventoryQuery {
  query(wql: string): Promise<Record<string, unknown>[]>;
}

export interface BtuiProcessDiagnostic {
  pid: number;
  parentPid: number;
  role: string;
  detail: string;
  memoryBytes: number;
  pages: BtuiMountedPage[];
}

export interface BtuiMountedPage {
  key: string;
  route: string;
}

function argument(commandLine: string, name: string): string | undefined {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const match = new RegExp(
    `(?:^|\\s)--${escaped}=(?:"([^"]*)"|(\\S+))`,
    "i",
  ).exec(commandLine);
  return match?.[1] ?? match?.[2];
}

function hostWindowCount(commandLine: string): number {
  return commandLine.match(/(?:^|\s)--window=/gi)?.length ?? 0;
}

export function describeBtuiProcess(commandLine: string): {
  role: string;
  detail: string;
} {
  const type = argument(commandLine, "type")?.toLowerCase();
  if (!type) {
    const windows = hostWindowCount(commandLine);
    return {
      role: "BTUI host",
      detail:
        windows > 0
          ? `Coordinates ${windows} in-game UI ${windows === 1 ? "window" : "windows"}.`
          : "Coordinates the in-game UI and its Chromium subprocesses.",
    };
  }

  switch (type) {
    case "renderer":
      return {
        role: "UI renderer",
        detail: "Draws and runs one or more BTUI pages.",
      };
    case "gpu-process":
      return {
        role: "Graphics process",
        detail: "Composites and accelerates the rendered UI.",
      };
    case "crashpad-handler":
      return {
        role: "Crash reporter",
        detail: "Captures diagnostic information if CEF crashes.",
      };
    case "utility": {
      const subtype = argument(commandLine, "utility-sub-type") ?? "";
      if (/network/i.test(subtype))
        return {
          role: "Network service",
          detail: "Handles HTTP and WebSocket traffic for BTUI pages.",
        };
      if (/audio/i.test(subtype))
        return {
          role: "Audio service",
          detail: "Handles audio requested by BTUI pages.",
        };
      if (/storage/i.test(subtype))
        return {
          role: "Storage service",
          detail: "Handles browser storage used by BTUI pages.",
        };
      return {
        role: "CEF utility",
        detail: "Runs a sandboxed Chromium background service.",
      };
    }
    case "zygote":
      return {
        role: "Process launcher",
        detail: "Creates isolated Chromium subprocesses.",
      };
    default:
      return {
        role: `CEF ${type}`,
        detail: "A Chromium subprocess used by the in-game UI.",
      };
  }
}

function numeric(value: unknown): number {
  const parsed = Number(value);
  return Number.isFinite(parsed) && parsed >= 0 ? parsed : 0;
}

async function readRendererPages(
  rows: readonly Record<string, unknown>[],
): Promise<Map<number, BtuiMountedPage[]>> {
  const pages = new Map<number, BtuiMountedPage[]>();
  const registryPaths = rows
    .map((row) =>
      typeof row.CommandLine === "string" && !argument(row.CommandLine, "type")
        ? argument(row.CommandLine, "registry")
        : undefined,
    )
    .filter((value): value is string => Boolean(value));

  await Promise.all(
    registryPaths.map(async (registryPath) => {
      const directory = `${registryPath}.renderers`;
      const entries = await readdir(directory, { withFileTypes: true }).catch(
        () => [],
      );
      await Promise.all(
        entries
          .filter((entry) => entry.isFile() && /^\d+\.txt$/.test(entry.name))
          .map(async (entry) => {
            const contents = await readFile(
              path.join(directory, entry.name),
              "utf8",
            ).catch(() => "");
            const [pidText, key = "", route = ""] = contents.split(/\r?\n/);
            const pid = numeric(pidText);
            if (!pid || !/^[\w-]{1,63}$/.test(key)) return;
            const current = pages.get(pid) ?? [];
            if (
              !current.some((page) => page.key === key && page.route === route)
            )
              current.push({ key, route });
            pages.set(pid, current);
          }),
      );
    }),
  );
  return pages;
}

/** Returns display-safe metadata only; CEF command lines can contain relay tokens. */
export async function getWindowsBtuiProcessDiagnostics(
  inventory: ProcessInventoryQuery,
): Promise<BtuiProcessDiagnostic[]> {
  const rows = await inventory.query(
    "SELECT ProcessId, ParentProcessId, CommandLine, WorkingSetSize FROM Win32_Process WHERE Name = 'btui_cef_host.exe'",
  );
  const rendererPages = await readRendererPages(rows);
  return rows
    .map((row) => {
      const commandLine =
        typeof row.CommandLine === "string" ? row.CommandLine : "";
      return {
        pid: numeric(row.ProcessId),
        parentPid: numeric(row.ParentProcessId),
        memoryBytes: numeric(row.WorkingSetSize),
        pages: rendererPages.get(numeric(row.ProcessId)) ?? [],
        ...describeBtuiProcess(commandLine),
      };
    })
    .filter((process) => process.pid > 0)
    .sort((left, right) => left.pid - right.pid);
}
