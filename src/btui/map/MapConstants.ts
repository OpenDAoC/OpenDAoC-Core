import regionData from "../../data/region_data.json";
import { MapZone } from "../../models/MapZone";

export const FULL_SIZE = {
  Width: 1000,
  Height: 657,
};

export const ONLY_MAP_SIZE = {
  Width: 624,
  Height: 657,
};

export const isAreaRegionsEnabled = false;

// --- Zone adjacency (static, derived from region_data.json) ---
// Each zone occupies an 8x8 grid "tile" in the region overview.
export const REGION_OVERVIEW_TILE = 8;

export const OVERVIEW_ZONES: MapZone[] = (() => {
  // Build a canonical list of "overworld layout" zones from region_data.json.
  // This avoids dungeon zones (which often share OffsetX/OffsetY) polluting adjacency.
  const zones: MapZone[] = [];
  for (const realmKey of Object.keys(regionData)) {
    const realmNum = parseInt(realmKey, 10);
    const region = (regionData as any)[realmKey];
    if (!region?.Zones) continue;
    for (const z of region.Zones) {
      zones.push({
        ZoneID: z.ZoneID,
        ZoneName: z.ZoneName,
        OffsetX: z.OffsetX,
        OffsetY: z.OffsetY,
        Realm: realmNum,
        RegionID: region.RegionID,
        IsFrontiers: z.IsFrontiers || false,
        ZoneType: "normal",
      });
    }
  }
  return zones;
})();

export type ZoneAdjacencyDirection = "north" | "south" | "west" | "east";

export const ADJACENT_ZONE_IDS_BY_ZONE_ID: Record<
  ZoneAdjacencyDirection,
  Map<number, number[]>
> = (() => {
  // Adjacency exists when a neighbor sits exactly 1 tile away in a direction,
  // and the orthogonal ranges overlap (e.g. partial overlap like Vale of Mularn -> East Svealand).
  const north = new globalThis.Map<number, number[]>();
  const south = new globalThis.Map<number, number[]>();
  const west = new globalThis.Map<number, number[]>();
  const east = new globalThis.Map<number, number[]>();

  const overlaps1D = (a0: number, a1: number, b0: number, b1: number) =>
    Math.max(a0, b0) < Math.min(a1, b1);

  for (const a of OVERVIEW_ZONES) {
    const aX0 = a.OffsetX;
    const aX1 = a.OffsetX + REGION_OVERVIEW_TILE;
    const aY0 = a.OffsetY;
    const aY1 = a.OffsetY + REGION_OVERVIEW_TILE;

    // South (below)
    const southY = aY1;
    const southIds = OVERVIEW_ZONES.filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetY === southY)
      .filter((b) =>
        overlaps1D(aX0, aX1, b.OffsetX, b.OffsetX + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (southIds.length > 0) south.set(a.ZoneID, southIds);

    // North (above)
    const northY = aY0 - REGION_OVERVIEW_TILE;
    const northIds = OVERVIEW_ZONES.filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetY === northY)
      .filter((b) =>
        overlaps1D(aX0, aX1, b.OffsetX, b.OffsetX + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (northIds.length > 0) north.set(a.ZoneID, northIds);

    // East (right)
    const eastX = aX1;
    const eastIds = OVERVIEW_ZONES.filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetX === eastX)
      .filter((b) =>
        overlaps1D(aY0, aY1, b.OffsetY, b.OffsetY + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (eastIds.length > 0) east.set(a.ZoneID, eastIds);

    // West (left)
    const westX = aX0 - REGION_OVERVIEW_TILE;
    const westIds = OVERVIEW_ZONES.filter((b) => b.Realm === a.Realm)
      .filter((b) => b.OffsetX === westX)
      .filter((b) =>
        overlaps1D(aY0, aY1, b.OffsetY, b.OffsetY + REGION_OVERVIEW_TILE),
      )
      .map((b) => b.ZoneID);
    if (westIds.length > 0) west.set(a.ZoneID, westIds);
  }

  return { north, south, west, east };
})();
