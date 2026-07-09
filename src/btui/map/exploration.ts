import {
  getExplorationPolygons,
  ExplorationPolygon,
  NamedTomeStatus,
} from "../api/player";

const DISC_STORAGE_PREFIX = "fog_disc_zone_";
const EXPLORATION_POLYGONS_CACHE_MS = 5000;
export const EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT =
  "bt:exploration-polygons-cache-cleared";

export interface ExplorationPolygonsResult {
  success: boolean;
  polygons: ExplorationPolygon[];
  tome?: NamedTomeStatus;
}

const explorationPolygonResponses = new Map<
  number,
  { expiresAt: number; data: ExplorationPolygonsResult }
>();
const explorationPolygonRequests = new Map<
  number,
  Promise<ExplorationPolygonsResult>
>();

function normalizePlayerName(playerName?: string): string | undefined {
  const normalized = playerName?.trim().toLowerCase();
  return normalized ? encodeURIComponent(normalized) : undefined;
}

function getDiscoveredIdsStorageKey(
  zoneId: number,
  playerName?: string,
): string | null {
  const normalizedPlayerName = normalizePlayerName(playerName);
  if (!normalizedPlayerName) {
    return null;
  }

  return `${DISC_STORAGE_PREFIX}${normalizedPlayerName}_${zoneId}`;
}

export function clearExplorationPolygonsCache(playerName?: string): void {
  invalidateExplorationPolygonsCache();

  const normalizedPlayerName = normalizePlayerName(playerName);
  const keyPrefix = normalizedPlayerName
    ? `${DISC_STORAGE_PREFIX}${normalizedPlayerName}_`
    : DISC_STORAGE_PREFIX;

  try {
    for (let index = localStorage.length - 1; index >= 0; index -= 1) {
      const key = localStorage.key(index);
      if (key?.startsWith(keyPrefix)) {
        localStorage.removeItem(key);
      }
    }
  } catch {
    // Storage access failures are non-fatal.
  }

  window.dispatchEvent(
    new CustomEvent(EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT),
  );
}

export function invalidateExplorationPolygonsCache(zoneId?: number): void {
  if (zoneId == null) {
    explorationPolygonResponses.clear();
    explorationPolygonRequests.clear();
    return;
  }

  explorationPolygonResponses.delete(zoneId);
  explorationPolygonRequests.delete(zoneId);
}

export function getCachedExplorationPolygons(
  zoneId: number,
  options?: { force?: boolean },
): Promise<ExplorationPolygonsResult> {
  const cached = explorationPolygonResponses.get(zoneId);

  if (!options?.force) {
    if (cached && cached.expiresAt > Date.now()) {
      return Promise.resolve(cached.data);
    }

    const inFlight = explorationPolygonRequests.get(zoneId);
    if (inFlight) {
      return inFlight;
    }
  } else {
    explorationPolygonRequests.delete(zoneId);
  }

  const request = getExplorationPolygons(zoneId)
    .then((data) => {
      explorationPolygonResponses.set(zoneId, {
        expiresAt: Date.now() + EXPLORATION_POLYGONS_CACHE_MS,
        data,
      });
      return data;
    })
    .catch((error) => {
      const lastSuccessful = explorationPolygonResponses.get(zoneId);
      if (lastSuccessful) {
        console.warn(
          `[Map] Failed to refresh exploration polygons for zone ${zoneId}; using last successful response.`,
          error,
        );
        return lastSuccessful.data;
      }

      throw error;
    })
    .finally(() => {
      if (explorationPolygonRequests.get(zoneId) === request) {
        explorationPolygonRequests.delete(zoneId);
      }
    });

  explorationPolygonRequests.set(zoneId, request);
  return request;
}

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

export function loadDiscoveredIds(
  zoneId: number,
  playerName?: string,
): Set<string> {
  const storageKey = getDiscoveredIdsStorageKey(zoneId, playerName);
  if (!storageKey) {
    return new Set();
  }

  try {
    const raw = localStorage.getItem(storageKey);
    if (!raw) return new Set();
    return new Set(JSON.parse(raw) as string[]);
  } catch {
    return new Set();
  }
}

export function saveDiscoveredIds(
  zoneId: number,
  ids: Set<string>,
  playerName?: string,
): void {
  const storageKey = getDiscoveredIdsStorageKey(zoneId, playerName);
  if (!storageKey) {
    return;
  }

  try {
    localStorage.setItem(storageKey, JSON.stringify(Array.from(ids)));
  } catch {
    // Storage quota errors are non-fatal.
  }
}

export function getDiscoveredPolygons(
  zoneId: number,
  polygons: ExplorationPolygon[],
  playerName?: string,
): ExplorationPolygon[] {
  const localIds = loadDiscoveredIds(zoneId, playerName);
  return polygons.filter(
    (polygon) => polygon.discovered || localIds.has(polygon.npcId),
  );
}
