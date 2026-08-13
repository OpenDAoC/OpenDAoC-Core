export type CommandHandler = (
  args: Record<string, unknown>,
  context: { senderId: number },
) => unknown | Promise<unknown>;

const commands = new Map<string, CommandHandler>();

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
  const handler = commands.get(name);
  if (!handler) throw new Error(`Unknown native command: ${name}`);
  if (
    args !== undefined &&
    (args === null || typeof args !== "object" || Array.isArray(args))
  ) {
    throw new TypeError("Command arguments must be an object");
  }
  return handler((args ?? {}) as Record<string, unknown>, { senderId });
}
