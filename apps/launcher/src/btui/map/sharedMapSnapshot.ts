import type { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";

/**
 * The player's position, shared between BTUI windows.
 *
 * Every window is a webview of its own with no shared memory, and each one is
 * fed the map object stream separately - through a native event broadcast in
 * the launcher, or a per-surface relay in game. A window that is not on the
 * receiving end of that has no way to know where the player is standing, and
 * there is no HTTP route that would tell it: `PlayerInfo` carries the zone but
 * not the coordinates.
 *
 * So whichever window does get the stream publishes what it heard, and the
 * others read it. localStorage is shared across same-origin webviews and its
 * `storage` event fires in every context except the one that wrote, which makes
 * it the same publish/subscribe channel the effect windows use for their own
 * snapshot - see `statuseffects/sharedSnapshot.ts`.
 *
 * This is a fallback, not a transport: a window with its own feed always
 * prefers what it heard itself.
 */

const STORAGE_KEY = "btuiMapSnapshot";

/** Position updates arrive several times a second; this is often enough for a
 *  compass to feel live without writing to disk on every one of them. */
const PUBLISH_INTERVAL_MS = 250;

/** Past this the publisher has gone away and its last position is a guess. */
export const SNAPSHOT_STALE_MS = 10_000;

/** Enough for anything a compass or minimap would draw around the player, and
 *  small enough that the record stays cheap to write. */
const MAX_SHARED_MARKERS = 60;

export interface SharedMapSnapshot {
  at: number;
  player: MapMarker;
  markers: MapMarker[];
}

let lastPublishedAt = 0;

const distanceTo = (from: MapMarker, to: MapMarker) =>
  Math.hypot(to.x - from.x, to.y - from.y);

/**
 * Share what this window heard. Only the markers standing in the player's own
 * zone are worth sharing - coordinates repeat from zone to zone, so a marker
 * anywhere else means nothing to a reader - and only the nearest of those.
 */
export const publishMapSnapshot = (markers: MapMarker[]): void => {
  const player = markers.find(
    (marker) =>
      marker.type === MapMarkerType.MainPlayer &&
      Number.isFinite(marker.x) &&
      Number.isFinite(marker.y),
  );
  // Nothing worth saying, and nothing that should overwrite a better answer
  // another window has already given.
  if (!player) return;

  const now = Date.now();
  if (now - lastPublishedAt < PUBLISH_INTERVAL_MS) return;
  lastPublishedAt = now;

  const nearby = markers
    .filter(
      (marker) =>
        marker !== player &&
        Number.isFinite(marker.x) &&
        Number.isFinite(marker.y) &&
        (marker.zoneId == null || marker.zoneId === player.zoneId),
    )
    .sort((a, b) => distanceTo(player, a) - distanceTo(player, b))
    .slice(0, MAX_SHARED_MARKERS);

  try {
    const record: SharedMapSnapshot = { at: now, player, markers: nearby };
    localStorage.setItem(STORAGE_KEY, JSON.stringify(record));
  } catch (_error) {
    // A window without its own feed just keeps waiting; nothing else breaks.
  }
};

const parseSnapshot = (raw: string | null): SharedMapSnapshot | null => {
  if (!raw) return null;
  try {
    const record = JSON.parse(raw) as SharedMapSnapshot;
    if (typeof record?.at !== "number" || !record.player) return null;
    if (Date.now() - record.at > SNAPSHOT_STALE_MS) return null;
    return { ...record, markers: record.markers ?? [] };
  } catch (_error) {
    return null;
  }
};

/** The most recent snapshot another window published, if it is still fresh. */
export const readMapSnapshot = (): SharedMapSnapshot | null =>
  parseSnapshot(localStorage.getItem(STORAGE_KEY));

/** Fires only in the windows that did not do the writing - exactly the set that
 *  needs telling. */
export const onSharedMapSnapshot = (
  callback: (snapshot: SharedMapSnapshot | null) => void,
) => {
  const handler = (event: StorageEvent) => {
    if (event.key !== STORAGE_KEY) return;
    callback(parseSnapshot(event.newValue));
  };

  window.addEventListener("storage", handler);
  return () => window.removeEventListener("storage", handler);
};
