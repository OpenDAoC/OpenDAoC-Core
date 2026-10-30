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

function failureGuidance(command: string, error: unknown): string {
  const message = error instanceof Error ? error.message : String(error);
  const code = failureCode(error);

  // CEF's native host is started from run_command immediately before DAoC.
  // On Windows, CreateProcess can surface a missing/blocked dependency as the
  // unhelpful `spawn UNKNOWN` error.  The old guidance sent players looking at
  // the game executable even though DAoC had not been launched yet.
  if (
    command === "run_command" &&
    (code === "UNKNOWN" || /spawn(?:sync)? unknown/i.test(message))
  ) {
    return " Check %LOCALAPPDATA%\\Blackthorn\\btui-cef, antivirus/Controlled Folder Access, and the 32-bit (x86) Microsoft Visual C++ Redistributable.";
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
