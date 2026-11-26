import { MapZone } from "../../models/MapZone";
import { getBundledZoneBounds } from "./mapCoordinates";

/** Side of the square a zone map is drawn into, in pixels (BTMap's single-zone view). */
export const ZONE_MAP_PX = 588;
const MAP_PX = ZONE_MAP_PX;
const ZONE_UNITS = 65536;

/**
 * Zone-local game coordinates to pixels on a ZONE_MAP_PX-square zone map image,
 * the projection BTMap uses for its overlays (fog, bestiary heatmap). Scale the
 * result for a smaller image.
 */
export function gameToPixel(
  x: number,
  y: number,
  map: MapZone | undefined,
  zoneWidth?: number,
  zoneHeight?: number,
  mapAreaX?: number,
  mapAreaY?: number,
  mapAreaWidth?: number,
  mapAreaHeight?: number,
): { x: number; y: number } {
  // Priority 1: server-sent map area bounds (dungeons)
  if (
    mapAreaWidth != null &&
    mapAreaWidth > 0 &&
    mapAreaX != null &&
    mapAreaY != null
  ) {
    const mapAreaH = mapAreaHeight ?? mapAreaWidth; // fallback to width if height not provided
    return {
      x: ((x - mapAreaX) / mapAreaWidth) * MAP_PX,
      y: ((y - mapAreaY) / mapAreaH) * MAP_PX,
    };
  }
  const bounds = map && getBundledZoneBounds(map.ZoneID);
  if (bounds)
    return {
      x: ((x - bounds.offsetX) / bounds.width) * MAP_PX,
      y: ((y - bounds.offsetY) / bounds.height) * MAP_PX,
    };
  // Priority 2: zone_data.json MapFix (cities)
  if (
    map?.MapFixStartX != null &&
    map.MapFixWidth &&
    map.MapFixStartY != null
  ) {
    return {
      x: MAP_PX * ((x - map.MapFixStartX) / map.MapFixWidth),
      y: MAP_PX * ((y - map.MapFixStartY) / map.MapFixWidth),
    };
  }
  // Priority 3: full zone space (overworld)
  const zoneW = zoneWidth && zoneWidth > 0 ? zoneWidth : ZONE_UNITS;
  const zoneH = zoneHeight && zoneHeight > 0 ? zoneHeight : ZONE_UNITS;
  const scale = Math.min(MAP_PX / zoneW, MAP_PX / zoneH);
  const offsetX = (MAP_PX - zoneW * scale) / 2;
  const offsetY = (MAP_PX - zoneH * scale) / 2;
  return {
    x: offsetX + x * scale,
    y: offsetY + y * scale,
  };
}
