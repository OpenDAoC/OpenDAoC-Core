import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";

/**
 * The quest catalog reports every quest start in the realm, so the launcher is
 * what decides which ones the player is allowed to see. A start stays hidden
 * until the player has stood within this range of it; discoveries are kept per
 * character and never expire, so a start the player has already walked past -
 * or picked a quest up from - stays on the map from then on.
 */
export const QUEST_START_DISCOVERY_RANGE = 6000;

/**
 * Position ticks arrive every couple of seconds whether the player is running
 * or standing still, and a scan that finds nothing still walks the whole quest
 * catalog. So a tick is only scanned once the player has covered this much
 * ground since the last one, measured from where that scan ran rather than from
 * the previous tick - a slow walk still adds up to a scan. It is small next to
 * the discovery range, so the worst case is finding a start a few strides after
 * it came into range rather than missing it.
 */
const RESCAN_DISTANCE = 500;

const DISCOVERY_STORAGE_PREFIX = "btui_quest_start_disc_";

/** Identifies the NPC a marker sits on, so markers sharing one can be grouped. */
export const getNpcLocationKey = (marker: MapMarker) =>
  `${marker.zoneId ?? ""}:${Math.round(marker.x)}:${Math.round(marker.y)}`;

const listeners = new Set<() => void>();
let storageKey: string | null = null;
let version = 0;

// Whole markers are kept, not just their locations: the server stops sending a
// quest's start marker as soon as the player holds the quest, so abandoning it
// would leave nothing to put back on the map.
let discoveredStarts: MapMarker[] = [];
let discoveredLocationKeys = new Set<string>();
let discoveredStartsByQuestId = new Map<number, MapMarker[]>();

type PlayerPosition = { zoneId?: number; x: number; y: number };

// What the last scan actually looked at, so a tick that would repeat it can be
// dropped before any work is done.
let lastScannedQuests: Quest[] | undefined;
let lastScannedPosition: PlayerPosition | undefined;

const isScanWorthRunning = (
  quests: Quest[],
  playerPosition: PlayerPosition | undefined,
) => {
  // New quest data can carry starts the last scan never saw, wherever the
  // player is standing.
  if (quests !== lastScannedQuests) {
    return true;
  }

  if (!playerPosition || !lastScannedPosition) {
    return playerPosition !== lastScannedPosition;
  }

  if (playerPosition.zoneId !== lastScannedPosition.zoneId) {
    return true;
  }

  const dx = playerPosition.x - lastScannedPosition.x;
  const dy = playerPosition.y - lastScannedPosition.y;
  return dx * dx + dy * dy >= RESCAN_DISTANCE * RESCAN_DISTANCE;
};

const reindexDiscoveredStarts = () => {
  discoveredLocationKeys = new Set<string>();
  discoveredStartsByQuestId = new Map<number, MapMarker[]>();

  for (const marker of discoveredStarts) {
    discoveredLocationKeys.add(getNpcLocationKey(marker));

    const questId = marker.questId!;
    const questStarts = discoveredStartsByQuestId.get(questId);
    if (questStarts) {
      questStarts.push(marker);
    } else {
      discoveredStartsByQuestId.set(questId, [marker]);
    }
  }
};

const emitChange = () => {
  version += 1;
  for (const listener of listeners) {
    listener();
  }
};

const getStorageKey = (playerName?: string) => {
  const normalized = playerName?.trim().toLowerCase();
  return normalized
    ? `${DISCOVERY_STORAGE_PREFIX}${encodeURIComponent(normalized)}`
    : null;
};

const isUsableStart = (marker: MapMarker) =>
  !!marker &&
  marker.type === MapMarkerType.QuestAccept &&
  typeof marker.questId === "number" &&
  Number.isFinite(marker.x) &&
  Number.isFinite(marker.y);

const readStoredStarts = (key: string | null): MapMarker[] => {
  if (!key) {
    return [];
  }

  try {
    const raw = localStorage.getItem(key);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed.filter(isUsableStart) : [];
  } catch {
    return [];
  }
};

const persist = () => {
  if (!storageKey) {
    return;
  }

  try {
    localStorage.setItem(storageKey, JSON.stringify(discoveredStarts));
  } catch {
    // Storage quota errors are non-fatal - the map just forgets on restart.
  }
};

export const subscribeQuestStartDiscoveries = (listener: () => void) => {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
};

export const getQuestStartDiscoveryVersion = () => version;

/**
 * Swaps in the discoveries of whichever character is being played. Discoveries
 * made before a name is known are dropped rather than written to another
 * character's set.
 */
export const loadQuestStartDiscoveries = (playerName?: string) => {
  const nextStorageKey = getStorageKey(playerName);
  if (nextStorageKey === storageKey) {
    return;
  }

  storageKey = nextStorageKey;
  discoveredStarts = readStoredStarts(nextStorageKey);
  lastScannedQuests = undefined;
  lastScannedPosition = undefined;
  reindexDiscoveredStarts();
  emitChange();
};

/**
 * Whether a marker is a quest start the player has not found yet. Every other
 * marker type is unaffected, so callers can run the whole marker list through it.
 */
export const isMarkerHiddenUntilFound = (marker: MapMarker) =>
  marker.type === MapMarkerType.QuestAccept &&
  !discoveredLocationKeys.has(getNpcLocationKey(marker));

/**
 * The remembered start markers for a quest that is no longer held, used when
 * the quest's own data has stopped carrying one. This is what puts an
 * abandoned quest's start back on the map - the player has demonstrably been
 * there, so it belongs with the found markers rather than the hidden ones.
 */
export const getRememberedQuestStarts = (quest: Quest): MapMarker[] => {
  if (quest.playerHas || quest.isFinished) {
    return [];
  }

  // Server-supplied markers carry no questId of their own, so the quest's own
  // data counts as a start on marker type alone.
  if (
    (quest.markers ?? []).some(
      (marker) => marker.type === MapMarkerType.QuestAccept,
    )
  ) {
    return [];
  }

  return discoveredStartsByQuestId.get(quest.id) ?? [];
};

/**
 * Reveals the quest starts the player is standing near, plus the starts of
 * every quest they hold or have already finished - those can only have been
 * picked up in person, so abandoning a quest puts its start back on the map
 * instead of hiding it again.
 */
export const discoverQuestStarts = (
  quests: Quest[] | undefined,
  playerPosition: PlayerPosition | undefined,
) => {
  if (!quests?.length || !storageKey) {
    return;
  }

  if (!isScanWorthRunning(quests, playerPosition)) {
    return;
  }

  lastScannedQuests = quests;
  lastScannedPosition = playerPosition;

  const rangeSquared =
    QUEST_START_DISCOVERY_RANGE * QUEST_START_DISCOVERY_RANGE;
  const found: MapMarker[] = [];
  const foundKeys = new Set<string>();

  for (const quest of quests) {
    const isKnownFromQuestLog = !!quest.playerHas || !!quest.isFinished;

    for (const marker of quest.markers ?? []) {
      if (marker.type !== MapMarkerType.QuestAccept) continue;
      if (!Number.isFinite(marker.x) || !Number.isFinite(marker.y)) continue;

      // Out-of-range starts are the overwhelming majority, and rejecting one
      // costs two subtractions - cheaper than the keys the dedupe below builds,
      // so range comes first.
      if (!isKnownFromQuestLog) {
        if (!playerPosition || marker.zoneId !== playerPosition.zoneId)
          continue;

        const dx = marker.x - playerPosition.x;
        const dy = marker.y - playerPosition.y;
        if (dx * dx + dy * dy > rangeSquared) continue;
      }

      // Discovery is per NPC, but the marker is remembered per quest so each
      // quest can have its own start restored later.
      const questId = marker.questId ?? quest.id;
      const locationKey = getNpcLocationKey(marker);
      const startKey = `${questId}:${locationKey}`;
      if (foundKeys.has(startKey)) continue;
      if (
        discoveredStartsByQuestId
          .get(questId)
          ?.some((known) => getNpcLocationKey(known) === locationKey)
      ) {
        continue;
      }

      foundKeys.add(startKey);
      found.push({ ...marker, questId });
    }
  }

  if (found.length === 0) {
    return;
  }

  discoveredStarts = [...discoveredStarts, ...found];
  reindexDiscoveredStarts();
  persist();
  emitChange();
};
