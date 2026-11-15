import { MapZone } from "../../models/MapZone";

export const MAP_BASE_URL = "https://blackthorn-daoc.com/maps";

// Old Thidranki moved from zone 299 to zone 5 with the same terrain, so it reuses the 299 map.
const MAP_IMAGE_ZONE: Record<number, number> = { 5: 299 };

export const getZoneMapUrl = (zoneId: number) =>
  `${MAP_BASE_URL}/zone${(MAP_IMAGE_ZONE[zoneId] ?? zoneId).toString().padStart(3, "0")}_2048.webp`;

export interface ConnectedZoneMaps {
  north: MapZone[];
  south: MapZone[];
  west: MapZone[];
  east: MapZone[];
}

/** Maps the player can navigate to directly from the current zone. */
export const getAdjacentZoneMapUrls = (
  connectedZones: ConnectedZoneMaps,
): string[] => {
  const zoneIds = new Set<number>();

  for (const zones of Object.values(connectedZones)) {
    for (const zone of zones) zoneIds.add(zone.ZoneID);
  }

  return Array.from(zoneIds, getZoneMapUrl);
};

/**
 * Warm likely-next maps at low priority without competing with the visible map.
 * Existing hints are retained so revisiting a zone does not create a new request.
 */
export const addMapImagePrefetchLinks = (
  urls: string[],
  targetDocument: Document = document,
) => {
  const existingImageHints = Array.from(
    targetDocument.head.querySelectorAll<HTMLLinkElement>(
      'link[as="image"][href]',
    ),
    (link) => link.href,
  );
  const knownUrls = new Set(existingImageHints);

  for (const href of urls) {
    if (knownUrls.has(href)) continue;

    const link = targetDocument.createElement("link");
    link.setAttribute("rel", "prefetch");
    link.setAttribute("as", "image");
    link.setAttribute("type", "image/webp");
    link.setAttribute("fetchpriority", "low");
    link.href = href;
    targetDocument.head.appendChild(link);
    knownUrls.add(link.href);
  }
};
