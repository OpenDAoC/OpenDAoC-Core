import type { MapZone } from "../../models/MapZone";
import type { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";

const ZONE_TILE_SIZE = 8192;

export interface LivePlayerCoordinates {
  heading: number | null;
  x: number | null;
  y: number | null;
  z: number | null;
}

/** Convert the client's region coordinates back into BTMap's zone-local space. */
export function applyLivePlayerCoordinates(
  markers: MapMarker[],
  zones: MapZone[],
  position: LivePlayerCoordinates,
): MapMarker[] {
  const { heading, x: regionX, y: regionY, z } = position;
  if (heading == null || regionX == null || regionY == null || z == null)
    return markers;

  return markers.map((marker) => {
    if (marker.type !== MapMarkerType.MainPlayer || marker.zoneId == null)
      return marker;

    const zone = zones.find((candidate) => candidate.ZoneID === marker.zoneId);
    if (!zone?.IsFrontiers) return marker;

    const x = regionX - zone.OffsetX * ZONE_TILE_SIZE;
    const y = regionY - zone.OffsetY * ZONE_TILE_SIZE;
    const zoneWidth = marker.zoneWidth ?? 65536;
    const zoneHeight = marker.zoneHeight ?? 65536;
    // During zoning, the server marker can briefly identify the old zone while
    // the memory coordinates already belong to the new one. Keep the last
    // valid server marker instead of drawing the player far outside the map.
    if (x < 0 || x > zoneWidth || y < 0 || y > zoneHeight) return marker;

    return { ...marker, heading, x, y, z };
  });
}
