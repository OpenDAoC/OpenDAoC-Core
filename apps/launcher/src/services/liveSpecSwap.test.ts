import { describe, expect, it, vi } from "vitest";
import { runLiveSpecSwap } from "./liveSpecSwap";
describe("live spec swap handshake", () => {
  it("ignores stale notifications before saving or reloading another character", async () => {
    const local = vi.fn(async () => {});
    await runLiveSpecSwap(local, async () => ({ Status: "obsolete" }));
    expect(local).not.toHaveBeenCalled();
  });
  it("saves before activating, reloads after commit, and acknowledges only after reload", async () => {
    const events: string[] = [];
    await runLiveSpecSwap(
      async (phase) => {
        events.push(phase);
      },
      async (phase) => {
        events.push(phase);
        return {
          Status:
            phase === "status"
              ? "prepared"
              : phase === "commit"
                ? "committed"
                : "complete",
        };
      },
    );
    expect(events).toEqual([
      "status",
      "prepare",
      "commit",
      "reload",
      "complete",
    ]);
  });
  it("never commits when native saving fails", async () => {
    const ack = vi.fn(async (_phase: string) => ({ Status: "prepared" }));
    await expect(
      runLiveSpecSwap(async () => {
        throw new Error("unsupported");
      }, ack),
    ).rejects.toThrow("unsupported");
    expect(ack.mock.calls.map(([phase]) => phase)).toEqual(["status", "abort"]);
  });
  it("does not acknowledge completion or abort a committed spec after reload failure", async () => {
    const ack = vi.fn(async (_phase: string) => ({ Status: "committed" }));
    const local = vi.fn(async (phase: "prepare" | "reload" | "abort") => {
      if (phase === "reload") throw new Error("reload failed");
    });
    await expect(
      runLiveSpecSwap(local, ack, { reloadAttempts: 3, retryDelayMs: 0 }),
    ).rejects.toThrow("reload failed");
    expect(ack.mock.calls.map(([phase]) => phase)).toEqual([
      "status",
      "commit",
    ]);
    expect(local.mock.calls.map(([phase]) => phase)).toEqual([
      "prepare",
      "reload",
      "reload",
      "reload",
    ]);
  });
  it("retries a reload whose ready marker arrives late, then completes", async () => {
    let reloads = 0;
    const events: string[] = [];
    await runLiveSpecSwap(
      async (phase) => {
        events.push(phase);
        if (phase === "reload" && ++reloads < 3)
          throw new Error("Timed out waiting for the BTUI bridge");
      },
      async (phase) => {
        events.push(phase);
        return {
          Status:
            phase === "status"
              ? "prepared"
              : phase === "commit"
                ? "committed"
                : "complete",
        };
      },
      { retryDelayMs: 0 },
    );
    expect(events).toEqual([
      "status",
      "prepare",
      "commit",
      "reload",
      "reload",
      "reload",
      "complete",
    ]);
  });
  it("keeps preparation after an ambiguous response, but restores outgoing bars on explicit rejection", async () => {
    const local = vi.fn(async (_phase: "prepare" | "reload" | "abort") => {});
    await expect(
      runLiveSpecSwap(local, async (phase) => {
        if (phase === "status") return { Status: "prepared" };
        throw new Error("network lost");
      }),
    ).rejects.toThrow();
    expect(local).toHaveBeenCalledExactlyOnceWith("prepare");
    local.mockClear();
    await runLiveSpecSwap(local, async (phase) => ({
      Status: phase === "status" ? "prepared" : "aborted",
      Error: "combat",
    }));
    expect(local.mock.calls.map(([phase]) => phase)).toEqual([
      "prepare",
      "abort",
    ]);
  });
});
