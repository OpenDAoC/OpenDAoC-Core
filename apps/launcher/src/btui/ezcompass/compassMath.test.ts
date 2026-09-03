import { describe, expect, it } from "vitest";

import {
  bearingBetween,
  bearingToRibbonFraction,
  buildCompassTicks,
  distanceBetween,
  headingToBearing,
  normalizeBearing,
  relativeBearing,
} from "./compassMath";

/** Zone coordinates are x-east / y-south, matching how BTMap draws them. */
const ORIGIN = { x: 1000, y: 1000 };

describe("headingToBearing", () => {
  // The convention BTMap's player arrow is drawn with: heading 0 faces south.
  it.each([
    [0, 180],
    [1024, 270],
    [2048, 0],
    [3072, 90],
  ])("maps heading %i to bearing %i", (heading, bearing) => {
    expect(headingToBearing(heading)).toBeCloseTo(bearing);
  });

  it("falls back to north when the heading is missing", () => {
    expect(headingToBearing(undefined)).toBe(0);
  });
});

describe("bearingBetween", () => {
  it.each([
    ["north", { x: 1000, y: 500 }, 0],
    ["east", { x: 1500, y: 1000 }, 90],
    ["south", { x: 1000, y: 1500 }, 180],
    ["west", { x: 500, y: 1000 }, 270],
    ["north-east", { x: 1500, y: 500 }, 45],
  ])("reads a target to the %s", (_label, target, expected) => {
    expect(bearingBetween(ORIGIN, target)).toBeCloseTo(expected);
  });
});

describe("distanceBetween", () => {
  it("measures in zone units", () => {
    expect(distanceBetween(ORIGIN, { x: 1300, y: 1400 })).toBeCloseTo(500);
  });
});

describe("normalizeBearing / relativeBearing", () => {
  it("wraps into a single turn", () => {
    expect(normalizeBearing(-90)).toBe(270);
    expect(normalizeBearing(450)).toBe(90);
  });

  it("signs the shorter way round, right being positive", () => {
    expect(relativeBearing(350)).toBe(-10);
    expect(relativeBearing(10)).toBe(10);
    expect(relativeBearing(180)).toBe(180);
  });
});

describe("bearingToRibbonFraction", () => {
  it("puts what is dead ahead in the middle", () => {
    expect(bearingToRibbonFraction(90, 90, 180)).toBeCloseTo(0.5);
  });

  it("puts what is to the right on the right", () => {
    // Facing north, a target due east is a quarter turn to the right, which is
    // the right-hand edge of a 180-degree ribbon.
    expect(bearingToRibbonFraction(90, 0, 180)).toBeCloseTo(1);
    expect(bearingToRibbonFraction(45, 0, 180)).toBeCloseTo(0.75);
  });

  it("puts what is to the left on the left", () => {
    expect(bearingToRibbonFraction(270, 0, 180)).toBeCloseTo(0);
    expect(bearingToRibbonFraction(315, 0, 180)).toBeCloseTo(0.25);
  });

  it("reports what is behind as outside the ribbon", () => {
    const behind = bearingToRibbonFraction(180, 0, 180);
    expect(behind < 0 || behind > 1).toBe(true);
  });

  it("agrees with the heading convention end to end", () => {
    // Facing south (heading 0) with a target due west: west is on your right.
    const facing = headingToBearing(0);
    const target = bearingBetween(ORIGIN, { x: 500, y: 1000 });
    expect(bearingToRibbonFraction(target, facing, 180)).toBeGreaterThan(0.5);
  });
});

describe("buildCompassTicks", () => {
  it("marks the cardinal in front of the player at the centre", () => {
    const ticks = buildCompassTicks(0, 180);
    const north = ticks.find((tick) => tick.label === "N");
    expect(north?.fraction).toBeCloseTo(0.5);
    expect(north?.major).toBe(true);
  });

  it("keeps the marks either side of a ribbon that straddles north", () => {
    const labels = buildCompassTicks(10, 180)
      .map((tick) => tick.label)
      .filter(Boolean);
    expect(labels).toContain("N");
    expect(labels).toContain("NW");
    expect(labels).toContain("NE");
  });

  it("drops everything outside the arc", () => {
    const ticks = buildCompassTicks(0, 60);
    expect(
      ticks.every((tick) => tick.fraction >= 0 && tick.fraction <= 1),
    ).toBe(true);
    expect(ticks.some((tick) => tick.label === "S")).toBe(false);
  });
});
