export interface LiveSpecSwapMessage {
  CharacterName: string;
  PreviousSpecSwapId: number;
  NewSpecSwapId: number;
  SwapId: string;
}
type Reply = { Status: string; Error?: string };
export async function runLiveSpecSwap(
  local: (phase: "prepare" | "reload" | "abort") => Promise<unknown>,
  acknowledge: (
    phase: "status" | "commit" | "complete" | "abort",
  ) => Promise<Reply>,
): Promise<void> {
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
  await local("reload");
  const completion = await acknowledge("complete");
  if (completion.Status !== "complete")
    throw new Error(completion.Error || "Spec swap completion failed.");
}
