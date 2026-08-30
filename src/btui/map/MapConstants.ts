import regionData from "../../data/region_data.json";
import { MapZone } from "../../models/MapZone";

export const FULL_SIZE = {
  Width: 976,
  Height: 641,
};

export const ONLY_MAP_SIZE = {
  Width: 600,
  Height: 641,
};

export const isAreaRegionsEnabled = false;

// The map grid. The spacing DAoC's own map grid uses sits in the middle of the
// range so it can be pulled either way.
export const MAP_GRID_INTERVAL = 10000;
export const MIN_MAP_GRID_INTERVAL = 2000;
export const MAX_MAP_GRID_INTERVAL = 20000;
export const MAP_GRID_INTERVAL_STEP = 1000;

// Single-zone maps always label towns and keeps. The overview maps stack whole
// realms into one view, so names there only appear past this zoom. Overview
// defaults land around 0.15-0.38, so this is roughly 2-4x in from the fit.
export const OVERVIEW_MARKER_LABEL_MIN_ZOOM = 0.6;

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

const ZONE_ADJACENCY_DIRECTIONS: ZoneAdjacencyDirection[] = [
  "north",
  "south",
  "west",
  "east",
];

const OPPOSITE_ZONE_ADJACENCY_DIRECTION: Record<
  ZoneAdjacencyDirection,
  ZoneAdjacencyDirection
> = {
  north: "south",
  south: "north",
  west: "east",
  east: "west",
};

// Zone extents are not in the data, so every zone is treated as one full tile.
// A zone whose real bounds are smaller than its tile then picks up neighbors it
// does not actually border - Sheeroe Hills sits half a tile off both Shannon
// Estuary and Lough Gur and touches neither in game. A zone listed here states
// its real neighbors outright and the derived adjacency is corrected to match
// from both sides.
const EXPLICIT_ZONE_NEIGHBOR_IDS: Record<
  number,
  Partial<Record<ZoneAdjacencyDirection, number[]>>
> = {
  // Sheeroe Hills - only borders Bog of Cullen, to the south.
  216: { north: [], south: [205], west: [], east: [] },
};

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

  const byDirection: Record<ZoneAdjacencyDirection, Map<number, number[]>> = {
    north,
    south,
    west,
    east,
  };

  for (const [zoneIdKey, declared] of Object.entries(
    EXPLICIT_ZONE_NEIGHBOR_IDS,
  )) {
    const zoneId = Number(zoneIdKey);

    for (const direction of ZONE_ADJACENCY_DIRECTIONS) {
      const allowedIds = declared[direction];
      if (!allowedIds) continue;

      const forward = byDirection[direction];
      if (allowedIds.length > 0) forward.set(zoneId, [...allowedIds]);
      else forward.delete(zoneId);

      // The neighbor's own list comes from the same geometry, so it has to lose
      // this zone as well or the connection simply returns from the other side.
      const reverse = byDirection[OPPOSITE_ZONE_ADJACENCY_DIRECTION[direction]];
      for (const [otherZoneId, ids] of Array.from(reverse)) {
        if (allowedIds.includes(otherZoneId) || !ids.includes(zoneId)) continue;
        const pruned = ids.filter((id) => id !== zoneId);
        if (pruned.length > 0) reverse.set(otherZoneId, pruned);
        else reverse.delete(otherZoneId);
      }

      for (const otherZoneId of allowedIds) {
        const ids = reverse.get(otherZoneId) ?? [];
        if (!ids.includes(zoneId)) reverse.set(otherZoneId, [...ids, zoneId]);
      }
    }
  }

  return { north, south, west, east };
})();
