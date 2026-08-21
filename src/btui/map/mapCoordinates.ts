import bundledRegionsDat from "../../data/regions.dat?raw";
import type { MapZone } from "../../models/MapZone";
import type { MapMarker } from "../../models/Quest";
import { NO_ZONE_ID } from "../../util";

export const MAP_RENDER_SIZE = 588;

export interface ZoneBounds {
  zoneId: number;
  offsetX: number;
  offsetY: number;
  width: number;
  height: number;
}

const bundledZoneBounds = new Map<number, ZoneBounds>();

const commitZoneBounds = (
  current:
    | { zoneId: number; prefix: string; values: Partial<ZoneBounds> }
    | undefined,
) => {
  if (!current) return;

  const { zoneId, values } = current;
  if (
    values.offsetX == null ||
    values.offsetY == null ||
    values.width == null ||
    values.height == null
  ) {
    return;
  }

  bundledZoneBounds.set(zoneId, {
    zoneId,
    offsetX: values.offsetX,
    offsetY: values.offsetY,
    width: values.width,
    height: values.height,
  });
};

const loadBundledZoneBounds = () => {
  let current:
    | { zoneId: number; prefix: string; values: Partial<ZoneBounds> }
    | undefined;

  for (const rawLine of bundledRegionsDat.split(/\r?\n/)) {
    const line = rawLine.trim();

    if (line.startsWith("[")) {
      commitZoneBounds(current);
      current = undefined;
      continue;
    }

    const zoneEntry = line.match(/^(zone\d+)_number=(\d+);?$/);
    if (zoneEntry) {
      commitZoneBounds(current);
      current = {
        prefix: zoneEntry[1],
        zoneId: Number(zoneEntry[2]),
        values: {},
      };
      continue;
    }

    if (!current) continue;

    const value = line.match(
      new RegExp(`^${current.prefix}_(offsetx|offsety|width|height)=(-?\\d+)$`),
    );
    if (!value) continue;

    const key = {
      offsetx: "offsetX",
      offsety: "offsetY",
      width: "width",
      height: "height",
    }[value[1]] as keyof ZoneBounds;
    current.values[key] = Number(value[2]);
  }

  commitZoneBounds(current);
};

loadBundledZoneBounds();

export const getBundledZoneBounds = (zoneId: number) =>
  bundledZoneBounds.get(zoneId);

export const getAllBundledZoneBounds = () => [...bundledZoneBounds.values()];

const getMarkerBounds = (marker: MapMarker): ZoneBounds | undefined => {
  if (
    marker.mapAreaX == null ||
    marker.mapAreaY == null ||
    marker.mapAreaWidth == null ||
    marker.mapAreaWidth <= 0
  ) {
    return undefined;
  }

  return {
    zoneId: marker.zoneId ?? NO_ZONE_ID,
    offsetX: marker.mapAreaX,
    offsetY: marker.mapAreaY,
    width: marker.mapAreaWidth,
    height:
      marker.mapAreaHeight != null && marker.mapAreaHeight > 0
        ? marker.mapAreaHeight
        : marker.mapAreaWidth,
  };
};

/**
 * Convert game coordinates into the 588x588 coordinate system used by BTMap.
 * regions.dat describes the playable rectangle inside dungeon zone maps. A
 * marker can carry those bounds when it came from the websocket, but markers
 * from quests, loot recommendations, and other APIs do not. Resolve the
 * matching bundled region here so every rendering path uses the same mapping.
 */
export const getMapMarkerDrawCoords = (
  marker: MapMarker,
  currentMap?: MapZone,
): { x: number; y: number } => {
  if (!Number.isFinite(marker.x) || !Number.isFinite(marker.y)) {
    return { x: Number.NaN, y: Number.NaN };
  }

  const markerBounds = getMarkerBounds(marker);
  const markerIsInCurrentZone =
    currentMap != null &&
    (marker.zoneId == null || marker.zoneId === currentMap.ZoneID);
  const regionBounds = markerIsInCurrentZone
    ? getBundledZoneBounds(currentMap.ZoneID)
    : undefined;
  const bounds = markerBounds ?? regionBounds;

  if (bounds) {
    return {
      x: ((marker.x - bounds.offsetX) / bounds.width) * MAP_RENDER_SIZE,
      y: ((marker.y - bounds.offsetY) / bounds.height) * MAP_RENDER_SIZE,
    };
  }

  // Cities use a cropped square from the full zone coordinate space.
  if (
    currentMap &&
    currentMap.MapFixStartX != null &&
    currentMap.MapFixWidth != null &&
    currentMap.MapFixStartY != null
  ) {
    return {
      x:
        MAP_RENDER_SIZE *
        ((marker.x - currentMap.MapFixStartX) / currentMap.MapFixWidth),
      y:
        MAP_RENDER_SIZE *
        ((marker.y - currentMap.MapFixStartY) / currentMap.MapFixWidth),
    };
  }

  const zoneWidth =
    marker.zoneWidth != null && marker.zoneWidth > 0 ? marker.zoneWidth : 65536;
  const zoneHeight =
    marker.zoneHeight != null && marker.zoneHeight > 0
      ? marker.zoneHeight
      : 65536;
  const scale = Math.min(
    MAP_RENDER_SIZE / zoneWidth,
    MAP_RENDER_SIZE / zoneHeight,
  );

  return {
    x: (MAP_RENDER_SIZE - zoneWidth * scale) / 2 + marker.x * scale,
    y: (MAP_RENDER_SIZE - zoneHeight * scale) / 2 + marker.y * scale,
  };
};
