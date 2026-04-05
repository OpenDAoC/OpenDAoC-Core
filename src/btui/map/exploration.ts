import { ExplorationPolygon } from "../api/player";

const DISC_STORAGE_PREFIX = "fog_disc_zone_";

export function pointInPolygon(
  px: number,
  py: number,
  poly: { x: number; y: number }[],
): boolean {
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const xi = poly[i].x;
    const yi = poly[i].y;
    const xj = poly[j].x;
    const yj = poly[j].y;

    if (yi > py !== yj > py && px < ((xj - xi) * (py - yi)) / (yj - yi) + xi) {
      inside = !inside;
    }
  }
  return inside;
}

export function loadDiscoveredIds(zoneId: number): Set<string> {
  try {
    const raw = localStorage.getItem(`${DISC_STORAGE_PREFIX}${zoneId}`);
    if (!raw) return new Set();
    return new Set(JSON.parse(raw) as string[]);
  } catch {
    return new Set();
  }
}

export function saveDiscoveredIds(zoneId: number, ids: Set<string>): void {
  try {
    localStorage.setItem(
      `${DISC_STORAGE_PREFIX}${zoneId}`,
      JSON.stringify(Array.from(ids)),
    );
  } catch {
    // Storage quota errors are non-fatal.
  }
}

export function getDiscoveredPolygons(
  zoneId: number,
  polygons: ExplorationPolygon[],
): ExplorationPolygon[] {
  const localIds = loadDiscoveredIds(zoneId);
  return polygons.filter(
    (polygon) => polygon.discovered || localIds.has(polygon.npcId),
  );
}
