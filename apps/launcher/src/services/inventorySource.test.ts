import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

/**
 * One inventory for every surface: what reaches the shared copy, what is
 * refused entry to it, and how many times the server is asked.
 */

const getInventoryItems = vi.fn();
const relayCefRealtimeCommand = vi.fn();
const getCachedPlayerInfo = vi.fn();

vi.mock("../btui/api/inventory", () => ({ getInventoryItems }));
vi.mock("./cefRealtimeBridge", () => ({
  relayCefRealtimeCommand,
  shouldProxyCefRealtime: false,
  subscribeCefBTStoreMessages: vi.fn(),
  getBTRealtimeEventName: (type: unknown) => `bt-realtime-message:${type}`,
}));
vi.mock("./playerInfoSource", () => ({ getCachedPlayerInfo }));

const {
  applySharedInventoryUpdates,
  readSharedInventory,
  refreshSharedInventory,
  resetSharedInventory,
  sharedInventoryItems,
} = await import("./inventorySource");

const item = (slot: number, name = `item-${slot}`) => ({
  slot,
  name,
  objectId: `id-${slot}`,
});

describe("shared inventory", () => {
  beforeEach(() => {
    resetSharedInventory();
    getInventoryItems.mockReset();
    relayCefRealtimeCommand.mockReset();
    getCachedPlayerInfo.mockReturnValue({ name: "Telchar" });
  });

  afterEach(() => {
    resetSharedInventory();
    vi.useRealTimers();
  });

  it("answers a burst of surfaces with a single fetch", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40), item(41)] });

    await Promise.all([
      refreshSharedInventory("surface-a"),
      refreshSharedInventory("surface-b"),
      refreshSharedInventory("surface-c"),
    ]);

    expect(getInventoryItems).toHaveBeenCalledTimes(1);
    expect(sharedInventoryItems(readSharedInventory())).toHaveLength(2);
  });

  it("answers a later ask from the copy while it is fresh", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40)] });
    await refreshSharedInventory("first");

    await refreshSharedInventory("second");

    expect(getInventoryItems).toHaveBeenCalledTimes(1);
  });

  it("applies an action's pushes without reading", async () => {
    // Condensing a full backpack: one POST, then a burst of pushes carrying
    // the whole rearrangement. Nothing about it reaches the server again.
    vi.useFakeTimers();
    getInventoryItems.mockResolvedValue({ items: [item(40), item(41)] });
    await refreshSharedInventory("login");
    getInventoryItems.mockClear();

    applySharedInventoryUpdates([{ slot: 42, item: item(42) as never }]);
    applySharedInventoryUpdates([{ slot: 41, item: null }]);
    await vi.advanceTimersByTimeAsync(30_000);

    expect(getInventoryItems).not.toHaveBeenCalled();
    expect(
      sharedInventoryItems(readSharedInventory()).map((entry) => entry.slot),
    ).toEqual([40, 42]);
  });

  it("reads through when the caller asks for it", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40)] });
    await refreshSharedInventory("first");

    await refreshSharedInventory("after-an-action", { maxAgeMs: 0 });

    expect(getInventoryItems).toHaveBeenCalledTimes(2);
  });

  it("keeps the copy when the read finds no player", async () => {
    vi.useFakeTimers();
    getInventoryItems.mockResolvedValue({ items: [item(40), item(41)] });
    await refreshSharedInventory("login");

    getInventoryItems.mockResolvedValue({
      success: false,
      error: "no player found",
    });
    await refreshSharedInventory("zone", { maxAgeMs: 0 });

    // The character still has these; a loading screen is not an empty backpack.
    expect(sharedInventoryItems(readSharedInventory())).toHaveLength(2);
  });

  it("retries a read that found no player", async () => {
    vi.useFakeTimers();
    getInventoryItems.mockResolvedValue({ success: false, error: "no player" });
    await refreshSharedInventory("zone");
    expect(getInventoryItems).toHaveBeenCalledTimes(1);

    getInventoryItems.mockResolvedValue({ items: [item(40)] });
    await vi.advanceTimersByTimeAsync(2000);

    expect(getInventoryItems).toHaveBeenCalledTimes(2);
    expect(sharedInventoryItems(readSharedInventory())).toHaveLength(1);
  });

  it("keeps the copy when the request itself fails", async () => {
    vi.useFakeTimers();
    getInventoryItems.mockResolvedValue({ items: [item(40)] });
    await refreshSharedInventory("login");

    getInventoryItems.mockRejectedValue(new Error("network"));
    await refreshSharedInventory("zone", { maxAgeMs: 0 });

    expect(sharedInventoryItems(readSharedInventory())).toHaveLength(1);
  });

  it("names the character the copy belongs to", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40)] });

    await refreshSharedInventory("login");

    expect(readSharedInventory()?.character).toBe("Telchar");
  });

  it("merges a push into the copy", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40), item(41)] });
    await refreshSharedInventory("login");

    applySharedInventoryUpdates([
      { slot: 41, item: null },
      { slot: 42, item: item(42) as never },
    ]);

    const slots = sharedInventoryItems(readSharedInventory()).map(
      (entry) => entry.slot,
    );
    expect(slots).toEqual([40, 42]);
  });

  it("ignores pushes for containers this copy does not answer for", async () => {
    getInventoryItems.mockResolvedValue({ items: [item(40)] });
    await refreshSharedInventory("login");

    // A house vault slot; useVaultInventory holds that container.
    applySharedInventoryUpdates([{ slot: 1204, item: item(1204) as never }]);

    expect(sharedInventoryItems(readSharedInventory())).toHaveLength(1);
  });

  it("keeps slots the fetch handed it current, backpack or not", async () => {
    // An equipped weapon: outside the backpack, but part of what the fetch
    // returned, so an equip or a repair has to reach it.
    getInventoryItems.mockResolvedValue({ items: [item(10, "sword")] });
    await refreshSharedInventory("login");

    applySharedInventoryUpdates([
      { slot: 10, item: item(10, "better sword") as never },
    ]);

    expect(sharedInventoryItems(readSharedInventory())[0].name).toBe(
      "better sword",
    );
  });

  it("keeps values the shared store would refuse out of the copy", async () => {
    getInventoryItems.mockResolvedValue({
      items: [{ ...item(40), utility: undefined, bonus1: 5 }],
    });

    await refreshSharedInventory("login");

    const stored = sharedInventoryItems(readSharedInventory())[0];
    expect("utility" in stored).toBe(false);
    expect(Object.getPrototypeOf(stored)).toBe(Object.prototype);
  });
});
