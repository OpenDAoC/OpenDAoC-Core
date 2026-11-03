import { beforeEach, describe, expect, it, vi } from "vitest";

import { getExplorationPolygons } from "../api/player";
import {
  getCachedExplorationPolygons,
  invalidateExplorationPolygonsCache,
  isPlayerNotReadyResponse,
  subscribeExplorationPolygons,
} from "./exploration";

vi.mock("../api/player", () => ({
  getExplorationPolygons: vi.fn(),
}));

const mockedGetExplorationPolygons = vi.mocked(getExplorationPolygons);

const notReadyResponse = {
  success: false,
  polygons: [],
  isValid: true,
  error: "no player found",
};

const realResponse = {
  success: true,
  polygons: [],
  tome: {
    status: "incomplete" as const,
    tomeName: "Tome",
    current: 1,
    max: 25,
  },
};

describe("exploration polygons cache", () => {
  beforeEach(() => {
    invalidateExplorationPolygonsCache();
    mockedGetExplorationPolygons.mockReset();
  });

  it("recognises the answer the server gives before the player exists", () => {
    expect(isPlayerNotReadyResponse(notReadyResponse)).toBe(true);
    // A zone that genuinely has no exploration data must not be mistaken for it.
    expect(isPlayerNotReadyResponse({ success: false, polygons: [] })).toBe(
      false,
    );
    expect(isPlayerNotReadyResponse(realResponse)).toBe(false);
  });

  it("does not cache a not-ready answer, so the next read reaches the server", async () => {
    mockedGetExplorationPolygons
      .mockResolvedValueOnce(notReadyResponse)
      .mockResolvedValueOnce(realResponse);

    await getCachedExplorationPolygons(1);
    const second = await getCachedExplorationPolygons(1);

    expect(mockedGetExplorationPolygons).toHaveBeenCalledTimes(2);
    expect(second.tome?.current).toBe(1);
  });

  it("still coalesces repeat reads of a real payload", async () => {
    mockedGetExplorationPolygons.mockResolvedValue(realResponse);

    await getCachedExplorationPolygons(2);
    await getCachedExplorationPolygons(2);

    expect(mockedGetExplorationPolygons).toHaveBeenCalledTimes(1);
  });

  it("announces a real payload to subscribers but never a not-ready one", async () => {
    const listener = vi.fn();
    const unsubscribe = subscribeExplorationPolygons(listener);

    mockedGetExplorationPolygons.mockResolvedValueOnce(notReadyResponse);
    await getCachedExplorationPolygons(3);
    expect(listener).not.toHaveBeenCalled();

    mockedGetExplorationPolygons.mockResolvedValueOnce(realResponse);
    await getCachedExplorationPolygons(3);
    expect(listener).toHaveBeenCalledWith(3, realResponse);

    unsubscribe();
  });
});
