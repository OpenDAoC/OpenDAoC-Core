import {
  getMapFog,
  MapFogRegion,
  MapFogResponse,
  MapFogTerritoryInfo,
} from "../api/player";

/**
 * BT Map fog of war: each overworld zone is cut into 25-30 static regions
 * (made once by tools/map-regions/generate_map_regions.py); the server reveals
 * a region when the character walks into it and asks an open map to refetch.
 */
export interface MapFogState {
  zoneId: number;
  /** False when the zone has no fog (dungeon, city) or the character is a bot. */
  enabled: boolean;
  regions: MapFogRegion[];
  revealed: Set<number>;
  /** Territories to chart for the experience and money. */
  halfwayAt: number;
  halfwayRewarded: boolean;
  completionRewarded: boolean;
  bonus?: MapFogResponse["bonus"];
  territories: Map<number, MapFogTerritoryInfo>;
}

// Region shapes never change, so each zone's are fetched once per session.
const regionsByZone = new Map<number, MapFogRegion[]>();
// Whether the server keeps fog for a zone (false: city, housing, bot), from its last reply.
const fogEnabledByZone = new Map<number, boolean>();

/** True or false once the server answered for this zone this session, undefined before. */
export function knownFogEnabled(zoneId: number): boolean | undefined {
  return fogEnabledByZone.get(zoneId);
}

export async function fetchMapFog(zoneId: number): Promise<MapFogState | null> {
  const known = regionsByZone.get(zoneId);
  let data = await getMapFog(zoneId, !known);
  if (!data?.success) return null;
  if (data.enabled !== false && !known && !data.regions) return null;
  if (data.regions) regionsByZone.set(zoneId, data.regions);
  let regions = data.regions ?? known ?? [];
  // A server restarted with regenerated regions: take the new shapes.
  if (
    data.enabled !== false &&
    data.regionCount != null &&
    data.regionCount !== regions.length
  ) {
    data = await getMapFog(zoneId, true);
    if (!data?.success) return null;
    regions = data.regions ?? [];
    regionsByZone.set(zoneId, regions);
  }
  const enabled = data.enabled !== false && regions.length > 0;
  fogEnabledByZone.set(zoneId, enabled);
  return {
    zoneId,
    enabled,
    regions,
    revealed: new Set(data.revealed ?? []),
    halfwayAt: data.halfwayAt ?? Math.ceil(regions.length / 2),
    halfwayRewarded: !!data.halfwayRewarded || !!data.completionRewarded,
    completionRewarded: !!data.completionRewarded,
    bonus: data.bonus,
    territories: new Map((data.territories ?? []).map((t) => [t.id, t])),
  };
}

// The fog the map is showing, for other BT Map panels (the Exploration tab).
let shown: MapFogState | null = null;
const listeners = new Set<() => void>();

export function publishShownFog(state: MapFogState | null): void {
  if (shown === state) return;
  shown = state;
  listeners.forEach((listener) => listener());
}

export function subscribeShownFog(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function getShownFog(): MapFogState | null {
  return shown;
}

/** SVG path data of a region's rings (draw with fill-rule evenodd so holes stay open). */
export function regionPath(
  region: MapFogRegion,
  project: (x: number, y: number) => { x: number; y: number },
): string {
  let d = "";
  for (const ring of region.rings) {
    ring.forEach(([x, y], i) => {
      const p = project(x, y);
      d += `${i ? "L" : "M"}${p.x.toFixed(1)} ${p.y.toFixed(1)}`;
    });
    d += "Z";
  }
  return d;
}

export function clearMapFogCache(): void {
  regionsByZone.clear();
  fogEnabledByZone.clear();
}
