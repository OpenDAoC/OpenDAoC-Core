export interface LiveSpecSwapMessage {
  CharacterName: string;
  PreviousSpecSwapId: number;
  NewSpecSwapId: number;
  SwapId: string;
  // Trained hybrid spell -> bolstered spell, for a first copy into a bolster slot.
  SpellRenames?: Record<string, string> | null;
}
type Reply = { Status: string; Error?: string };
export interface LiveSpecSwapRetry {
  reloadAttempts?: number;
  retryDelayMs?: number;
}
// The native reload waits 5 s for the server's ready marker. Right after zoning
// into a busy zone the client can be further behind than that on its packet
// queue, so a late marker is retried instead of leaving the swap half done.
const RELOAD_ATTEMPTS = 6;
const RELOAD_RETRY_DELAY_MS = 1000;
export async function runLiveSpecSwap(
  local: (phase: "prepare" | "reload" | "abort") => Promise<unknown>,
  acknowledge: (
    phase: "status" | "commit" | "complete" | "abort",
  ) => Promise<Reply>,
  retry: LiveSpecSwapRetry = {},
): Promise<void> {
  const reloadAttempts = Math.max(1, retry.reloadAttempts ?? RELOAD_ATTEMPTS);
  const retryDelayMs = retry.retryDelayMs ?? RELOAD_RETRY_DELAY_MS;
  // Reconnects can happen after changing characters. Confirm ownership before
  // touching native memory or a profile from a stale renderer notification.
  const status = await acknowledge("status");
  if (status.Status === "obsolete" || status.Status === "complete") return;
  if (status.Status === "aborted") {
    await acknowledge("commit"); // ordered marker for restoring a rolled-back build
    await local("abort");
    return;
  }
  try {
    await local("prepare");
  } catch (error) {
    await acknowledge("abort").catch(() => {});
    throw error;
  }
  // A lost response is ambiguous: leave the journal intact. Retrying this ID
  // asks the server for the same committed outcome without applying it again.
  const reply = await acknowledge("commit");
  if (reply.Status === "aborted") {
    await local("abort");
    return;
  }
  if (reply.Status === "obsolete") return;
  if (reply.Status === "complete") return;
  if (reply.Status !== "committed")
    throw new Error("Unexpected spec swap acknowledgement.");
  // The reload is idempotent: it rewrites the incoming bars and reloads them.
  for (let attempt = 1; ; attempt++) {
    try {
      await local("reload");
      break;
    } catch (error) {
      if (attempt >= reloadAttempts) throw error;
      console.warn(
        `[SignalR] Live spec swap reload attempt ${attempt} failed; retrying`,
        error,
      );
      if (retryDelayMs > 0)
        await new Promise((resolve) => setTimeout(resolve, retryDelayMs));
    }
  }
  const completion = await acknowledge("complete");
  if (completion.Status !== "complete")
    throw new Error(completion.Error || "Spec swap completion failed.");
}
