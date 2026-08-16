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

function failureDetails(error: unknown): string {
  if (!(error instanceof Error)) return String(error);

  const failure = error as NativeFailure;
  const details = [error.message || error.name];
  if (failure.code && !error.message.includes(failure.code))
    details.push(`code=${failure.code}`);
  if (failure.syscall && !error.message.includes(failure.syscall))
    details.push(`syscall=${failure.syscall}`);
  if (failure.path && !error.message.includes(failure.path))
    details.push(`path=${failure.path}`);
  if (failure.dest && !error.message.includes(failure.dest))
    details.push(`destination=${failure.dest}`);
  return details.join("; ");
}

function failureGuidance(command: string, error: unknown): string {
  const message = error instanceof Error ? error.message : String(error);
  const code =
    error && typeof error === "object" && "code" in error
      ? String((error as { code?: unknown }).code ?? "")
      : (message.match(/\b(EACCES|EPERM)\b/i)?.[1]?.toUpperCase() ?? "");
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
    console.error(`[IPC] Native command failed: ${name}`, error);
    throw new Error(
      `Native command "${name}" failed: ${detail}.${guidance}`,
      error instanceof Error ? { cause: error } : undefined,
    );
  }
}
