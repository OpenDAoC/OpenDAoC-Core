import {
  getExplorationPolygons,
  ExplorationPolygon,
  NamedTomeStatus,
} from "../api/player";

// Previous entries included optimistic discoveries rejected by the server (e.g. riding).
// Rebuild this cache from confirmed discoveries rather than trusting those entries.
const DISC_STORAGE_PREFIX = "fog_confirmed_v2_zone_";
const EXPLORATION_POLYGONS_CACHE_MS = 5000;
export const EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT =
  "bt:exploration-polygons-cache-cleared";

export interface ExplorationPolygonsResult {
  success: boolean;
  polygons: ExplorationPolygon[];
  tome?: NamedTomeStatus;
  namedMarkers?: import("../../models/Quest").MapMarker[];
  missingNamedAreas?: {x: number; y: number}[];
  tomeUnlocked?: boolean;
  bestiary?: import("./zoneAtlas").BestiaryEntry[];
  isValid?: boolean;
  error?: string;
}

/**
 * The server answers this endpoint before the player it belongs to exists -
 * a window opened at character select asks, and the login that follows is what
 * produces the player. That answer carries no zone data and no tome, and is not
 * the same thing as a zone that genuinely has neither: it means ask again.
 *
 * The string is a contract with blackthorn-core, which is why it lives here
 * rather than at each of the three call sites.
 */
const NO_PLAYER_ERROR = "no player found";

export const isPlayerNotReadyResponse = (
  data?: ExplorationPolygonsResult,
): boolean => data?.success === false && data.error === NO_PLAYER_ERROR;

const explorationPolygonResponses = new Map<
  number,
  { expiresAt: number; data: ExplorationPolygonsResult }
>();
const explorationPolygonRequests = new Map<
  number,
  Promise<ExplorationPolygonsResult>
>();

type ExplorationPolygonsListener = (
  zoneId: number,
  data: ExplorationPolygonsResult,
) => void;

const explorationPolygonListeners = new Set<ExplorationPolygonsListener>();

/**
 * Every caller of this endpoint gets the same payload, and most of them read
 * only the part they came for - the fog overlay wants the polygons, the tome
 * counter wants `tome`. A response fetched for one of them is still the newest
 * answer there is for all of them, so it is announced rather than left to the
 * caller that happened to ask.
 */
export function subscribeExplorationPolygons(
  listener: ExplorationPolygonsListener,
): () => void {
  explorationPolygonListeners.add(listener);
  return () => {
    explorationPolygonListeners.delete(listener);
  };
}

function publishExplorationPolygons(
  zoneId: number,
  data: ExplorationPolygonsResult,
): void {
  for (const listener of explorationPolygonListeners) {
    try {
      listener(zoneId, data);
    } catch (error) {
      console.warn("[Map] Exploration polygons listener failed", error);
    }
  }
}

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
  const inFlight = explorationPolygonRequests.get(zoneId);
  if (inFlight) {
    return inFlight;
  }

  if (!options?.force) {
    if (cached && cached.expiresAt > Date.now()) {
      return Promise.resolve(cached.data);
    }
  }

  const request = getExplorationPolygons(zoneId)
    .then((data) => {
      // Not an answer, so nothing downstream should be told it is one. Caching
      // it would hand the same emptiness to every reader for the next five
      // seconds, and the cache exists to coalesce reads of a real payload - the
      // catch below refuses to store failures for the same reason.
      if (explorationPolygonRequests.get(zoneId) !== request || isPlayerNotReadyResponse(data)) {
        return data;
      }

      explorationPolygonResponses.set(zoneId, {
        expiresAt: Date.now() + EXPLORATION_POLYGONS_CACHE_MS,
        data,
      });
      publishExplorationPolygons(zoneId, data);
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
