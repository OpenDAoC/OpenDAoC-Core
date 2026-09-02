import { open, stat } from "node:fs/promises";

export function extractItemBlock(content: string): string | undefined {
  const start = content.indexOf("<Begin Info:");
  if (start < 0) return undefined;
  const end = content.indexOf("<End Info>", start);
  return end < 0 ? undefined : content.slice(start, end + "<End Info>".length);
}

export class ChatLogWatcher {
  private controller?: AbortController;

  cancel(): void {
    this.controller?.abort();
  }

  async watch(
    file: string,
    options: {
      timeoutMs?: number;
      pollMs?: number;
      signal?: AbortSignal;
      delay?: (ms: number) => Promise<void>;
    } = {},
  ): Promise<string> {
    this.cancel();
    const controller = new AbortController();
    this.controller = controller;
    const onAbort = () => controller.abort();
    options.signal?.addEventListener("abort", onAbort, { once: true });
    const delay =
      options.delay ??
      ((ms) => new Promise<void>((resolve) => setTimeout(resolve, ms)));
    const initialOffset = await stat(file).then(
      (value) => value.size,
      () => 0,
    );
    const deadline = Date.now() + (options.timeoutMs ?? 60_000);
    try {
      while (Date.now() < deadline) {
        if (controller.signal.aborted) throw new Error("Cancelled");
        await delay(options.pollMs ?? 400);
        let handle;
        try {
          handle = await open(file, "r");
          const size = (await handle.stat()).size;
          if (size <= initialOffset) continue;
          const bytes = Buffer.alloc(size - initialOffset);
          await handle.read(bytes, 0, bytes.length, initialOffset);
          const block = extractItemBlock(
            new TextDecoder("windows-1252").decode(bytes),
          );
          if (block) return block;
        } catch (error) {
          if ((error as NodeJS.ErrnoException).code !== "ENOENT") throw error;
        } finally {
          await handle?.close();
        }
      }
      throw new Error(
        "Timeout: no item found within 60 seconds. Make sure /chatlog is active and inspect an item in-game.",
      );
    } finally {
      options.signal?.removeEventListener("abort", onAbort);
      if (this.controller === controller) this.controller = undefined;
    }
  }
}
