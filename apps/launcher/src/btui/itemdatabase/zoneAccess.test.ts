import { describe, expect, it } from "vitest";
import { getAvailableZones, type ItemDbZone } from "./zoneAccess";

describe("item database zone access", () => {
  const zones: ItemDbZone[] = [
    { id: 1, name: "Home zone", realm: 1, unlocked: false },
    { id: 249, name: "Darkness Falls", realm: 0, unlocked: true },
    { id: 277, name: "Hall of the Corrupt", realm: 1, unlocked: true },
    { id: 100, name: "Enemy frontier", realm: 2, unlocked: true },
    { id: 200, name: "Locked enemy zone", realm: 3, unlocked: false },
  ];

  it("keeps neutral and tome-unlocked enemy zones alongside home zones", () => {
    expect(getAvailableZones(zones, 1).map((zone) => zone.id)).toEqual([
      1, 249, 277, 100,
    ]);
  });

  it("allows Hall of the Corrupt for another realm once its tome is unlocked", () => {
    expect(getAvailableZones(zones, 2).map((zone) => zone.id)).toEqual([
      249, 277, 100,
    ]);
    expect(
      getAvailableZones(
        zones.map((zone) => ({ ...zone, unlocked: false })),
        2,
      ).map((zone) => zone.id),
    ).toEqual([249, 100]);
  });

  it("keeps the available catalogue when no player realm is known", () => {
    expect(getAvailableZones(zones, 0)).toEqual(zones);
  });
});
