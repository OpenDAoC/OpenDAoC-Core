import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

/**
 * Gap detection over the inventory push stream: which pushes may be applied,
 * which ones mean the window has drifted, and how often a drifted window is
 * allowed to ask the server for a fresh copy.
 */

import {
  CHARACTER_INVENTORY_CONTAINER,
  INVENTORY_RESYNC_EVENT,
  clearInventoryRevisionState,
  consignmentContainerKey,
  houseVaultContainerKey,
  noteInventoryFetch,
  resetInventoryRevisions,
  shouldApplyInventoryPush,
  vaultContainerKey,
} from "./inventoryRevisions";

const CHARACTER = CHARACTER_INVENTORY_CONTAINER;

describe("inventory revisions", () => {
  let listeners: Array<() => void> = [];

  beforeEach(() => {
    vi.useFakeTimers();
    clearInventoryRevisionState();
  });

  afterEach(() => {
    for (const remove of listeners) {
      remove();
    }
    listeners = [];
    clearInventoryRevisionState();
    vi.useRealTimers();
  });

  // Refetch requests are broadcast, since the window that watches the stream is
  // not always the window showing the container.
  const resyncs = () => {
    const seen: Array<{ container: string; reason: string }> = [];
    const handler = (event: Event) => {
      seen.push((event as CustomEvent).detail);
    };
    window.addEventListener(INVENTORY_RESYNC_EVENT, handler);
    listeners.push(() =>
      window.removeEventListener(INVENTORY_RESYNC_EVENT, handler),
    );
    return { seen };
  };

  it("applies a push that follows on from the fetched revision", () => {
    noteInventoryFetch(CHARACTER, 41);

    expect(shouldApplyInventoryPush(CHARACTER, 42, 41)).toBe(true);
    expect(shouldApplyInventoryPush(CHARACTER, 43, 42)).toBe(true);
  });

  it("applies pushes from a server that does not send revisions", () => {
    expect(shouldApplyInventoryPush(CHARACTER, undefined, undefined)).toBe(
      true,
    );
  });

  it("drops a push that skips a revision and refetches the container", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 41);

    expect(shouldApplyInventoryPush(CHARACTER, 44, 43)).toBe(false);

    vi.advanceTimersByTime(1000);
    expect(seen).toEqual([{ container: CHARACTER, reason: "resync-gap" }]);
  });

  it("drops a push the snapshot already includes without refetching", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 42);

    expect(shouldApplyInventoryPush(CHARACTER, 42, 41)).toBe(false);

    vi.advanceTimersByTime(60_000);
    expect(seen).toEqual([]);
  });

  it("refetches when the revision counter restarts with the session", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 42);
    // Long enough after the fetch that a lower revision cannot be its tail.
    vi.advanceTimersByTime(20_000);

    expect(shouldApplyInventoryPush(CHARACTER, 1, 0)).toBe(false);

    vi.advanceTimersByTime(1000);
    expect(seen).toEqual([
      { container: CHARACTER, reason: "resync-session-reset" },
    ]);
  });

  it("refetches when a snapshot lands behind pushes already applied", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 41);
    shouldApplyInventoryPush(CHARACTER, 42, 41);

    // The fetch was in flight while 42 arrived and answers with the older state.
    noteInventoryFetch(CHARACTER, 41);

    vi.advanceTimersByTime(1000);
    expect(seen).toEqual([
      { container: CHARACTER, reason: "resync-stale-snapshot" },
    ]);
  });

  it("tracks each container separately", () => {
    const { seen } = resyncs();
    const account = vaultContainerKey("account1");
    const house = houseVaultContainerKey(1204, 0);

    noteInventoryFetch(account, 7);
    noteInventoryFetch(house, 3);

    expect(shouldApplyInventoryPush(house, 4, 3)).toBe(true);
    expect(shouldApplyInventoryPush(account, 9, 8)).toBe(false);

    vi.advanceTimersByTime(1000);
    expect(seen).toEqual([{ container: account, reason: "resync-gap" }]);
  });

  it("treats the personal vault as part of the character container", () => {
    expect(vaultContainerKey("personal")).toBe(CHARACTER);
    expect(vaultContainerKey("account2")).not.toBe(CHARACTER);
  });

  it("coalesces a burst of mismatches into one refetch, then backs off", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 41);

    shouldApplyInventoryPush(CHARACTER, 44, 43);
    shouldApplyInventoryPush(CHARACTER, 45, 44);
    shouldApplyInventoryPush(CHARACTER, 46, 45);

    vi.advanceTimersByTime(1000);
    expect(seen).toHaveLength(1);

    // The second refetch waits longer than the first, so a container that keeps
    // mismatching cannot spin on the server.
    shouldApplyInventoryPush(CHARACTER, 50, 49);
    vi.advanceTimersByTime(600);
    expect(seen).toHaveLength(1);
    vi.advanceTimersByTime(600);
    expect(seen).toHaveLength(2);
  });

  it("re-anchors and refetches every known container on request", () => {
    const { seen } = resyncs();
    const merchant = consignmentContainerKey(1204);
    noteInventoryFetch(CHARACTER, 42);
    noteInventoryFetch(merchant, 7);

    resetInventoryRevisions("resync-reconnect", { requestResync: true });
    vi.advanceTimersByTime(1000);

    expect(seen).toEqual([
      { container: CHARACTER, reason: "resync-reconnect" },
      { container: merchant, reason: "resync-reconnect" },
    ]);
    // Anchors from before the break are gone, so the next push is taken as-is.
    expect(shouldApplyInventoryPush(CHARACTER, 3, 2)).toBe(true);
  });

  it("leaves out the containers the caller refreshes centrally", () => {
    const { seen } = resyncs();
    const merchant = consignmentContainerKey(1204);
    noteInventoryFetch(CHARACTER, 42);
    noteInventoryFetch(merchant, 7);

    resetInventoryRevisions("resync-inventory-updated", {
      requestResync: true,
      skipResyncFor: [CHARACTER],
    });
    vi.advanceTimersByTime(1000);

    expect(seen).toEqual([
      { container: merchant, reason: "resync-inventory-updated" },
    ]);
  });

  it("drops anchors without refetching on a character change", () => {
    const { seen } = resyncs();
    noteInventoryFetch(CHARACTER, 42);

    resetInventoryRevisions("resync-character-change");
    vi.advanceTimersByTime(60_000);

    expect(seen).toEqual([]);
  });
});
