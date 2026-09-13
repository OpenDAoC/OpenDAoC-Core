import { describe, expect, it } from "vitest";
import {
  CENTER_LANE,
  LanePlanner,
  LANE_OFFSET_PX,
  MAX_LANE_JITTER_PX,
  estimateTextWidthPx,
  randomLaneOffsetPx,
  WEAPON_LANE_RESERVE_MS,
  type PlacedMessage,
} from "./lanes";

const spell = {
  direction: "up" as const,
  weaponFamily: false,
  centerOnly: false,
};
const weapon = {
  direction: "up" as const,
  weaponFamily: true,
  centerOnly: false,
};
const quest = {
  direction: "down" as const,
  weaponFamily: false,
  centerOnly: true,
};

function plan(
  now: number,
  staggerMs: number,
  visible: PlacedMessage[] = [],
  weaponStarts = new Map<string, number>(),
) {
  return new LanePlanner(now, staggerMs, visible, weaponStarts);
}

describe("LanePlanner", () => {
  it("puts a lone spell hit in the center", () => {
    expect(plan(1000, 200).place(spell)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 0,
    });
  });

  it("fans a burst across all three lanes even at stagger 0", () => {
    const planner = plan(1000, 0);
    const lanes = [spell, spell, spell].map((m) => planner.place(m).lane);
    expect(new Set(lanes).size).toBe(3);
    expect(lanes[0]).toBe(CENTER_LANE);
  });

  it("keeps weapon hits in the center with the stagger applied", () => {
    const planner = plan(1000, 200);
    expect(planner.place(weapon)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 0,
    });
    expect(planner.place(weapon)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 200,
    });
  });

  it("keeps spells out of the center while it is reserved for weapon hits", () => {
    const weaponStarts = new Map<string, number>();
    plan(1000, 100, [], weaponStarts).place(weapon);
    const later = 1000 + WEAPON_LANE_RESERVE_MS - 1;
    expect(plan(later, 100, [], weaponStarts).place(spell).lane).not.toBe(
      CENTER_LANE,
    );
    expect(plan(later + 1, 100, [], weaponStarts).place(spell).lane).toBe(
      CENTER_LANE,
    );
  });

  it("keeps everything in the center when multi-lane is off", () => {
    const planner = new LanePlanner(1000, 200, [], new Map(), false);
    expect(planner.place(spell)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 0,
    });
    expect(planner.place(spell)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 200,
    });
    expect(planner.place(weapon)).toMatchObject({
      lane: CENTER_LANE,
      delayMs: 400,
    });
  });

  it("never moves quest progress out of the center", () => {
    const planner = plan(1000, 100);
    for (let i = 0; i < 6; i++) {
      expect(planner.place(quest).lane).toBe(CENTER_LANE);
    }
  });

  it("sees messages placed in an earlier batch", () => {
    const visible: PlacedMessage[] = [];
    const first = plan(1000, 100, visible);
    for (let i = 0; i < 2; i++) {
      const p = first.place(spell);
      visible.push({
        direction: "up",
        lane: p.lane,
        createdAt: 1000,
        delayMs: p.delayMs,
      });
    }
    const third = plan(1005, 100, visible).place(spell);
    expect(visible.some((m) => m.lane === third.lane)).toBe(false);
  });
});

describe("randomLaneOffsetPx", () => {
  const width = (text: string, fontSize: number, scale = 1.1) =>
    estimateTextWidthPx(text, fontSize, scale);

  it("caps short text at the maximum jitter", () => {
    expect(randomLaneOffsetPx(width("7", 24), () => 1)).toBe(
      MAX_LANE_JITTER_PX,
    );
    expect(randomLaneOffsetPx(width("7", 24), () => 0)).toBe(
      -MAX_LANE_JITTER_PX,
    );
  });

  it("never lets neighbours overlap however far apart they drift", () => {
    for (const text of ["7", "42", "999", "1234"]) {
      for (const fontSize of [16, 24, 32, 48]) {
        const w = width(text, fontSize, 1.16);
        const right = randomLaneOffsetPx(w, () => 1);
        const left = randomLaneOffsetPx(w, () => 0);
        expect(right - left).toBeLessThanOrEqual(
          Math.max(0, LANE_OFFSET_PX - w),
        );
      }
    }
  });

  it("gives text wider than its lane no jitter at all", () => {
    expect(randomLaneOffsetPx(LANE_OFFSET_PX + 10, () => 1)).toBe(0);
  });
});
