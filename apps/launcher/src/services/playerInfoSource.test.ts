import { beforeEach, describe, expect, it, vi } from "vitest";

/**
 * Every in-game surface wants the same character. These cover the part that
 * keeps that from becoming a server call per window.
 */

const getPlayerInfo = vi.fn();
const emit = vi.fn();

vi.mock("../btui/api/player", () => ({ getPlayerInfo }));
vi.mock("../http/http", () => ({ isTauri: true }));
vi.mock("../runtime", () => ({ emit }));

const {
  fetchSharedPlayerInfo,
  getCachedPlayerInfo,
  refreshPlayerInfoForSurfaces,
  resetSharedPlayerInfo,
  setSharedPlayerInfo,
} = await import("./playerInfoSource");

describe("shared player info", () => {
  beforeEach(() => {
    resetSharedPlayerInfo();
    getPlayerInfo.mockReset();
    emit.mockReset();
  });

  it("answers concurrent requests from a single fetch", async () => {
    getPlayerInfo.mockResolvedValue({ name: "Telchar", isValid: true });

    const results = await Promise.all([
      fetchSharedPlayerInfo(),
      fetchSharedPlayerInfo(),
      fetchSharedPlayerInfo(),
    ]);

    expect(getPlayerInfo).toHaveBeenCalledTimes(1);
    expect(results.map((info) => info.name)).toEqual([
      "Telchar",
      "Telchar",
      "Telchar",
    ]);
  });

  it("serves a later request from the snapshot and still hands it to the surfaces", async () => {
    getPlayerInfo.mockResolvedValue({ name: "Telchar", isValid: true });

    await fetchSharedPlayerInfo();
    emit.mockClear();
    const cached = await fetchSharedPlayerInfo();

    expect(getPlayerInfo).toHaveBeenCalledTimes(1);
    expect(cached.name).toBe("Telchar");
    expect(emit).toHaveBeenCalledWith("cef-realtime-server-message", {
      Type: 13,
      Data: { name: "Telchar", isValid: true },
    });
  });

  it("reads through when the caller will not accept a snapshot", async () => {
    getPlayerInfo
      .mockResolvedValueOnce({ name: "Telchar", isValid: true })
      .mockResolvedValueOnce({ name: "Loriel", isValid: true });

    await fetchSharedPlayerInfo();
    const fresh = await fetchSharedPlayerInfo({ maxAgeMs: 0 });

    expect(getPlayerInfo).toHaveBeenCalledTimes(2);
    expect(fresh.name).toBe("Loriel");
    expect(getCachedPlayerInfo()?.name).toBe("Loriel");
  });

  // A surface asks the first time the player opens that window, which has
  // nothing to do with when the character last changed.
  it("answers a surface opened much later from the snapshot", async () => {
    vi.useFakeTimers();
    try {
      getPlayerInfo.mockResolvedValue({ name: "Telchar", isValid: true });
      await fetchSharedPlayerInfo();

      vi.advanceTimersByTime(30_000);
      await refreshPlayerInfoForSurfaces();
      expect(getPlayerInfo).toHaveBeenCalledTimes(1);

      // Nothing pushed for long enough that the snapshot is no longer trusted.
      vi.advanceTimersByTime(31_000);
      await refreshPlayerInfoForSurfaces();
      expect(getPlayerInfo).toHaveBeenCalledTimes(2);

      // A pushed payload is as good as a read, so it holds the request off
      // again without one.
      vi.advanceTimersByTime(90_000);
      setSharedPlayerInfo({ name: "Telchar", isValid: true } as never);
      await refreshPlayerInfoForSurfaces();
      expect(getPlayerInfo).toHaveBeenCalledTimes(2);
    } finally {
      vi.useRealTimers();
    }
  });

  it("does not strand later callers when a fetch fails", async () => {
    getPlayerInfo.mockRejectedValueOnce(new Error("offline"));
    await expect(fetchSharedPlayerInfo()).rejects.toThrow("offline");

    getPlayerInfo.mockResolvedValueOnce({ name: "Telchar", isValid: true });
    await expect(fetchSharedPlayerInfo()).resolves.toMatchObject({
      name: "Telchar",
    });
  });
});
