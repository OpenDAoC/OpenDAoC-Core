import type {
  CefSpawnBlock,
  CefSpawnBlockError,
} from "../node-src/services/cef-spawn-diagnosis.ts";

export type CommandHandler = (
  args: Record<string, unknown>,
  context: { senderId: number },
) => unknown | Promise<unknown>;

const commands = new Map<string, CommandHandler>();

type NativeFailure = NodeJS.ErrnoException & {
  dest?: string;
  path?: string;
  syscall?: string;
};

function failureChain(error: unknown): unknown[] {
  const chain: unknown[] = [];
  const seen = new Set<unknown>();
  let current = error;
  while (current && !seen.has(current)) {
    seen.add(current);
    chain.push(current);
    current =
      current instanceof Error
        ? (current as Error & { cause?: unknown }).cause
        : undefined;
  }
  return chain;
}

function failureDetails(error: unknown): string {
  const chain = failureChain(error);
  if (chain.length === 0) return String(error);

  const details: string[] = [];
  for (const current of chain) {
    if (!(current instanceof Error)) {
      const message = String(current);
      if (!details.some((detail) => detail.includes(message)))
        details.push(message);
      continue;
    }
    const failure = current as NativeFailure;
    const message = current.message || current.name;
    if (message && !details.some((detail) => detail.includes(message)))
      details.push(message);
    const fields: Array<[string, unknown]> = [
      ["code", failure.code],
      ["syscall", failure.syscall],
      ["path", failure.path],
      ["destination", failure.dest],
    ];
    for (const [label, value] of fields) {
      if (value !== undefined && value !== null) {
        const detail = `${label}=${String(value)}`;
        if (!details.some((item) => item.includes(detail)))
          details.push(detail);
      }
    }
  }
  return details.join("; ");
}

function failureCode(error: unknown): string {
  for (const current of failureChain(error)) {
    if (current && typeof current === "object" && "code" in current) {
      const code = String(
        (current as { code?: unknown }).code ?? "",
      ).toUpperCase();
      if (code) return code;
    }
    if (current instanceof Error) {
      const match = current.message.match(
        /\b(EACCES|EPERM|EBUSY|ENOSPC|ENOENT|EBADMSG|EINVAL)\b/i,
      );
      if (match) return match[1].toUpperCase();
    }
  }
  return "";
}

function failureSpawnBlock(error: unknown): CefSpawnBlock | undefined {
  for (const current of failureChain(error)) {
    const block = (current as CefSpawnBlockError | undefined)?.cefSpawnBlock;
    if (block) return block;
  }
  return undefined;
}

// `spawn UNKNOWN` means Windows refused to start btui_cef_host.exe at all.
// A missing VC++ DLL would let it start and then crash, so the guidance
// points at what blocks a program from starting instead.
function spawnBlockGuidance(block: CefSpawnBlock | undefined): string {
  const folder = "%LOCALAPPDATA%\\Blackthorn\\btui-cef";
  const companion =
    "or set BTUI location to Companion in the launcher settings";
  switch (block?.cause) {
    case "missing":
    case "damaged":
      return ` The in-game UI program was removed or damaged, usually by antivirus. Allow btui_cef_host.exe in your antivirus, delete ${folder}, and launch again so it is downloaded fresh.`;
    case "defender":
      return ` Open Windows Security > Virus & threat protection > Protection history and allow or restore btui_cef_host.exe (a false positive), then launch again. If it was removed, delete ${folder} first.`;
    case "smart-app-control":
      return ` Smart App Control blocks the in-game UI program. Turn it off in Windows Security > App & browser control > Smart App Control, ${companion}.`;
    default:
      return ` Windows blocked the in-game UI program. Check Windows Security > Protection history (or your antivirus) for btui_cef_host.exe and allow it, check Controlled Folder Access for ${folder}, ${companion}.`;
  }
}

function failureGuidance(command: string, error: unknown): string {
  const message = error instanceof Error ? error.message : String(error);
  const code = failureCode(error);

  // CEF's native host is started from run_command immediately before DAoC.
  // On Windows, CreateProcess surfaces a blocked program as the unhelpful
  // `spawn UNKNOWN` error; the CEF lifecycle attaches what it found.
  if (
    command === "run_command" &&
    (code === "UNKNOWN" || /spawn(?:sync)? unknown/i.test(message))
  ) {
    return spawnBlockGuidance(failureSpawnBlock(error));
  }

  if (command === "prepare_cef_runtime") {
    if (code === "EPERM" || code === "EACCES")
      return " Windows blocked a runtime file. Close DAoC and any leftover Blackthorn/CEF processes, then check antivirus, Controlled Folder Access, and permissions for %LOCALAPPDATA%\\Blackthorn\\btui-cef.";
    if (code === "EBUSY")
      return " A runtime file is locked. Close DAoC and any leftover Blackthorn/CEF processes, then retry.";
    if (code === "ENOSPC")
      return " The runtime could not be extracted because the drive is out of space. Free disk space and retry.";
    if (code === "EBADMSG" || code === "EINVAL" || /ZIP archive/i.test(message))
      return " The in-game UI runtime archive could not be installed. Retry the download; if it continues, clear %LOCALAPPDATA%\\Blackthorn\\btui-cef and try again.";
  }

  if (code !== "EPERM" && code !== "EACCES") return "";

  switch (command) {
    case "client_update":
      return " Game files could not be updated. Close DAoC and verify that the game folder is writable and not blocked by antivirus or Controlled Folder Access.";
    case "prepare_cef_runtime":
      return " The in-game UI runtime could not be prepared. Close DAoC and any leftover Blackthorn/CEF processes, then check antivirus and permissions for the launcher runtime cache.";
    case "run_command":
      return " The game launch step was denied. Verify that the configured game folder is accessible and that antivirus or Windows security has not blocked the launcher or game executable.";
    default:
      return " Windows denied this launcher operation. Check the affected file or folder permissions and antivirus settings.";
  }
}

export function registerCommand(
  name: string,
  handler: CommandHandler,
): () => void {
  if (!/^[a-z][a-z0-9_]{0,79}$/.test(name))
    throw new Error(`Invalid command name: ${name}`);
  if (commands.has(name))
    throw new Error(`Command already registered: ${name}`);
  commands.set(name, handler);
  return () => commands.delete(name);
}

export async function invokeCommand(
  name: unknown,
  args: unknown,
  senderId: number,
): Promise<unknown> {
  if (typeof name !== "string")
    throw new TypeError("Command name must be a string");
  try {
    const handler = commands.get(name);
    if (!handler) throw new Error(`Unknown native command: ${name}`);
    if (
      args !== undefined &&
      (args === null || typeof args !== "object" || Array.isArray(args))
    ) {
      throw new TypeError("Command arguments must be an object");
    }
    return await handler((args ?? {}) as Record<string, unknown>, { senderId });
  } catch (error) {
    const detail = failureDetails(error);
    const guidance = failureGuidance(name, error);
    console.error(`[IPC] Native command failed: ${name}: ${detail}`, error);
    throw new Error(
      `Native command "${name}" failed: ${detail}.${guidance}`,
      error instanceof Error ? { cause: error } : undefined,
    );
  }
}
