import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import type { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import {
  publishMapSnapshot,
  readMapSnapshot,
  SNAPSHOT_STALE_MS,
} from "./sharedMapSnapshot";

const marker = (
  id: string,
  type: MapMarkerType,
  x: number,
  y: number,
  zoneId = 1,
): MapMarker => ({ id, name: id, type, x, y, zoneId }) as MapMarker;

const player = (x = 1000, y = 1000, zoneId = 1) => ({
  ...marker("me", MapMarkerType.MainPlayer, x, y, zoneId),
  heading: 2048,
});

describe("sharedMapSnapshot", () => {
  let now = Date.now();

  beforeEach(() => {
    localStorage.clear();
    vi.useFakeTimers();
    // The publisher throttles on wall-clock time, so move past any previous
    // test's write before each case.
    now += 1_000;
    vi.setSystemTime(now);
  });

  afterEach(() => vi.useRealTimers());

  it("shares the player position a window heard", () => {
    publishMapSnapshot([player(), marker("t", MapMarkerType.Town, 1200, 1000)]);

    const snapshot = readMapSnapshot();
    expect(snapshot?.player.id).toBe("me");
    expect(snapshot?.player.heading).toBe(2048);
    expect(snapshot?.markers.map((entry) => entry.id)).toEqual(["t"]);
  });

  it("publishes nothing when the window has no player position", () => {
    publishMapSnapshot([marker("t", MapMarkerType.Town, 1200, 1000)]);

    expect(readMapSnapshot()).toBeNull();
  });

  it("leaves out markers standing in another zone", () => {
    publishMapSnapshot([
      player(),
      marker("here", MapMarkerType.Town, 1200, 1000, 1),
      marker("elsewhere", MapMarkerType.Town, 1200, 1000, 99),
    ]);

    expect(readMapSnapshot()?.markers.map((entry) => entry.id)).toEqual([
      "here",
    ]);
  });

  it("keeps the nearest markers when there are more than it will share", () => {
    const many = Array.from({ length: 200 }, (_, index) =>
      marker(`m${index}`, MapMarkerType.Town, 1000 + index * 10, 1000),
    );
    publishMapSnapshot([player(), ...many]);

    const shared = readMapSnapshot()?.markers ?? [];
    expect(shared.length).toBeLessThanOrEqual(60);
    expect(shared[0].id).toBe("m0");
  });

  it("ignores a snapshot whose publisher has gone quiet", () => {
    publishMapSnapshot([player()]);
    expect(readMapSnapshot()).not.toBeNull();

    vi.setSystemTime(Date.now() + SNAPSHOT_STALE_MS + 1);
    expect(readMapSnapshot()).toBeNull();
  });

  it("survives a corrupt record", () => {
    localStorage.setItem("btuiMapSnapshot", "not json");
    expect(readMapSnapshot()).toBeNull();
  });
});
