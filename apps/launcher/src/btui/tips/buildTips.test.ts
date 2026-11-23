import { describe, expect, it } from "vitest";

import { buildTips, parseTipRequest } from "./buildTips";
import type { PlayerInfo } from "../api/player";

const player = {
  level: 50,
  classId: 2,
  realmLevel: 0,
  isVeteran: false,
} as PlayerInfo;

describe("parseTipRequest", () => {
  it("reads a triggered single tip", () => {
    expect(
      parseTipRequest({ TipID: 1, Mode: "single", SeenTipIDs: [] }),
    ).toEqual({
      tipId: 1,
      mode: "single",
      seenTipIds: [],
    });
  });

  it("treats -1 as browsing and keeps seen ids", () => {
    expect(
      parseTipRequest({ tipID: -1, mode: "browse", seenTipIds: [3, 4] }),
    ).toEqual({
      tipId: undefined,
      mode: "browse",
      seenTipIds: [3, 4],
    });
  });

  it("falls back to single for a specific tip from an older server", () => {
    expect(parseTipRequest({ TipID: 5 }).mode).toBe("single");
    expect(parseTipRequest(null).mode).toBe("browse");
  });
});

describe("buildTips", () => {
  it("shows only the triggered tip in single mode", () => {
    const tips = buildTips(player, {
      tipId: 119,
      mode: "single",
      seenTipIds: [],
    });
    expect(tips.map((tip) => tip.TipID)).toEqual([119]);
  });

  it("puts unseen tips before seen ones when browsing", () => {
    const seenTipIds = [1, 2, 3, 4, 5];
    const tips = buildTips(player, {
      tipId: undefined,
      mode: "browse",
      seenTipIds,
    });
    const firstSeen = tips.findIndex((tip) => seenTipIds.includes(tip.TipID));
    expect(firstSeen).toBeGreaterThan(0);
    expect(
      tips.slice(firstSeen).every((tip) => seenTipIds.includes(tip.TipID)),
    ).toBe(true);
  });

  it("shows the Armsman class tip to Armsmen", () => {
    const tips = buildTips(player, {
      tipId: undefined,
      mode: "browse",
      seenTipIds: [],
    });
    expect(tips.some((tip) => tip.TipID === 73)).toBe(true);
    expect(tips.some((tip) => tip.TipID === 74)).toBe(false);
  });
});
