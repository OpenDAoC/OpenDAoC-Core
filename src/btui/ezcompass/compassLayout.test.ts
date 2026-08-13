import { describe, expect, it } from "vitest";

import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import {
  COMPASS_ICON_SIZE,
  formatCompassDistance,
  layoutCompassMarkers,
} from "./compassLayout";
import {
  normalizeCompassSettings,
  type CompassSettings,
} from "./compassSettings";
import type { CompassTarget } from "./useCompassMarkers";

const WIDTH = 520;

const settings = (patch: Partial<CompassSettings> = {}): CompassSettings =>
  normalizeCompassSettings({
    ...patch,
    markerVisibility: {
      [MapMarkerType.QuestStepGoal]: true,
      [MapMarkerType.Boss]: true,
      [MapMarkerType.BindStone]: true,
      [MapMarkerType.Town]: true,
      ...patch.markerVisibility,
    },
  });

const target = (
  type: MapMarkerType,
  bearing: number,
  distance: number,
  priority: number,
  id = `${type}-${bearing}-${distance}`,
): CompassTarget => ({
  marker: { id, name: id, type, x: 0, y: 0 } as MapMarker,
  bearing,
  offset: 0,
  distance,
  priority,
});

describe("layoutCompassMarkers", () => {
  it("places what is ahead in the middle and what is to the right on the right", () => {
    const placed = layoutCompassMarkers(
      [
        target(MapMarkerType.Boss, 0, 1000, 70),
        target(MapMarkerType.Town, 90, 1000, 35),
      ],
      0,
      settings(),
      WIDTH,
    );

    const ahead = placed.find((entry) => entry.target.bearing === 0);
    const right = placed.find((entry) => entry.target.bearing === 90);
    expect(ahead?.x).toBeCloseTo(WIDTH / 2);
    expect(right?.x).toBeGreaterThan(WIDTH / 2);
  });

  it("drops markers past the configured range", () => {
    const placed = layoutCompassMarkers(
      [target(MapMarkerType.Boss, 0, 9999, 70)],
      0,
      settings({ range: 4000 }),
      WIDTH,
    );
    expect(placed).toHaveLength(0);
  });

  it("drops marker types the player has turned off", () => {
    const placed = layoutCompassMarkers(
      [target(MapMarkerType.Town, 0, 500, 35)],
      0,
      settings({ markerVisibility: { [MapMarkerType.Town]: false } }),
      WIDTH,
    );
    expect(placed).toHaveLength(0);
  });

  it("keeps the important icon when two land on the same slice", () => {
    const placed = layoutCompassMarkers(
      [
        // The bind stone is nearer, but the quest goal is what the player is
        // being pointed at, so it is the one that survives.
        target(MapMarkerType.BindStone, 0, 100, 10),
        target(MapMarkerType.QuestStepGoal, 1, 3000, 100),
      ],
      0,
      settings(),
      WIDTH,
    );

    expect(placed).toHaveLength(1);
    expect(placed[0].target.marker.type).toBe(MapMarkerType.QuestStepGoal);
  });

  it("pins what is behind the player to an edge, faded", () => {
    const placed = layoutCompassMarkers(
      [target(MapMarkerType.Boss, 180, 1000, 70)],
      0,
      settings({ pinOffScreen: true }),
      WIDTH,
    );

    expect(placed).toHaveLength(1);
    expect(placed[0].pinnedSide).toBeDefined();
    expect(placed[0].opacity).toBeLessThan(1);
  });

  it("steps a pinned marker inward rather than stacking it on the edge", () => {
    const placed = layoutCompassMarkers(
      [
        // Just inside the left edge of the arc, so it is held inwards...
        target(MapMarkerType.Boss, 271, 1000, 70, "on-arc"),
        // ...and this one is behind the player and wants the same edge.
        target(MapMarkerType.Town, 200, 1000, 35, "behind"),
      ],
      0,
      settings({ pinOffScreen: true }),
      WIDTH,
    );

    expect(placed).toHaveLength(2);
    expect(Math.abs(placed[0].x - placed[1].x)).toBeGreaterThan(
      COMPASS_ICON_SIZE * 0.8,
    );
  });

  it("drops what is behind the player when pinning is off", () => {
    const placed = layoutCompassMarkers(
      [target(MapMarkerType.Boss, 180, 1000, 70)],
      0,
      settings({ pinOffScreen: false }),
      WIDTH,
    );
    expect(placed).toHaveLength(0);
  });

  it("draws nearer markers larger and more solid than distant ones", () => {
    const [near, far] = layoutCompassMarkers(
      [
        target(MapMarkerType.Boss, 300, 200, 70, "near"),
        target(MapMarkerType.Boss, 60, 5900, 70, "far"),
      ],
      0,
      settings({ range: 6000 }),
      WIDTH,
    ).sort((a, b) => a.target.distance - b.target.distance);

    expect(near.size).toBeGreaterThan(far.size);
    expect(near.opacity).toBeGreaterThan(far.opacity);
  });

  it("returns the placements left to right", () => {
    const placed = layoutCompassMarkers(
      [
        target(MapMarkerType.Boss, 80, 1000, 70),
        target(MapMarkerType.Boss, 280, 1000, 70),
        target(MapMarkerType.Boss, 0, 1000, 70),
      ],
      0,
      settings(),
      WIDTH,
    );

    const xs = placed.map((entry) => entry.x);
    expect([...xs].sort((a, b) => a - b)).toEqual(xs);
  });
});

describe("formatCompassDistance", () => {
  it("reads as units up close and thousands beyond", () => {
    expect(formatCompassDistance(842.4)).toBe("842");
    expect(formatCompassDistance(4250)).toBe("4.3k");
  });
});
