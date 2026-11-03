import { renderHook } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import type { MapZone } from "../../models/MapZone";
import { useZoneData } from "./useZoneData";

const camelotHills = {
  ZoneID: 0,
  ZoneName: "Camelot Hills",
  Realm: 1,
  RegionID: 1,
  OffsetX: 0,
  OffsetY: 0,
} as MapZone;

const playerInfo = {
  realm: 1,
  exploreZones: {
    0: { current: 3, max: 12 },
  },
};

describe("useZoneData", () => {
  it("reports explore progress for Camelot Hills, which is zone 0", () => {
    const { result } = renderHook(() =>
      useZoneData({
        allZones: [camelotHills],
        currentMap: camelotHills,
        playerInfo,
      }),
    );

    expect(result.current.zoneExploreProgress).toEqual({
      percent: "25%",
      current: 3,
      max: 12,
    });
  });

  it("reports no progress when there is no zone", () => {
    const { result } = renderHook(() =>
      useZoneData({
        allZones: [camelotHills],
        currentMap: undefined,
        playerInfo,
      }),
    );

    expect(result.current.zoneExploreProgress).toEqual({
      percent: "0%",
      current: 0,
      max: 0,
    });
  });
});
