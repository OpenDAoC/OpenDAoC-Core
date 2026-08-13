import { useEffect, useMemo, useState, useSyncExternalStore } from "react";

import zoneData from "../../data/zone_data.json";
import { useGetQuests } from "../../hooks/useGetQuests";
import { usePlayerPosition } from "../../hooks/usePlayerPosition";
import type { MapZone } from "../../models/MapZone";
import { MapMarker, Quest } from "../../models/Quest";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { MapMarkerType } from "../components/MapMarker";
import { useMapWebsocket } from "../map/useMapWebsocket";
import { applyLivePlayerCoordinates } from "../map/livePlayerMarker";
import {
  getQuestStartDiscoveryVersion,
  getRememberedQuestStarts,
  isMarkerHiddenUntilFound,
  subscribeQuestStartDiscoveries,
} from "../map/questMarkerDiscovery";
import { isQuestReadyToFinish } from "../questState";
import {
  onSharedMapSnapshot,
  readMapSnapshot,
  SNAPSHOT_STALE_MS,
  type SharedMapSnapshot,
} from "../map/sharedMapSnapshot";
import {
  bearingBetween,
  distanceBetween,
  headingToBearing,
  relativeBearing,
} from "./compassMath";

export interface CompassTarget {
  marker: MapMarker;
  /** Compass bearing from the player to the marker, 0 N through 359. */
  bearing: number;
  /** How far off the player's facing it sits; negative is left. */
  offset: number;
  distance: number;
  /** Higher wins when two icons land on the same spot of the ribbon. */
  priority: number;
}

/** Where the position being drawn came from, so the window can say what it is
 *  waiting for rather than only that it is waiting. */
export type CompassFeedSource = "live" | "shared" | "none";

export interface CompassFeed {
  /** Null until something has told us where the character is standing. */
  player: MapMarker | null;
  facingBearing: number;
  targets: CompassTarget[];
  source: CompassFeedSource;
}

/**
 * Quest business first, then anything that moves, then the landmarks. Used to
 * decide which icon survives when several want the same slice of the ribbon.
 */
const MARKER_PRIORITY: Partial<Record<MapMarkerType, number>> = {
  [MapMarkerType.QuestStepGoal]: 100,
  [MapMarkerType.QuestFinish]: 95,
  [MapMarkerType.QuestAccept]: 90,
  [MapMarkerType.MapPing]: 85,
  [MapMarkerType.SharedLocation]: 80,
  [MapMarkerType.GroupMember]: 75,
  [MapMarkerType.Boss]: 70,
  [MapMarkerType.Gravestone]: 65,
  [MapMarkerType.Keep]: 40,
  [MapMarkerType.RelicTemple]: 40,
  [MapMarkerType.Town]: 35,
  [MapMarkerType.Dungeon]: 35,
  [MapMarkerType.PortCamp]: 30,
  [MapMarkerType.EchoCamp]: 30,
};

const DEFAULT_PRIORITY = 10;
const ALL_ZONES = zoneData as MapZone[];

const isPlaceable = (marker: MapMarker) =>
  marker != null && Number.isFinite(marker.x) && Number.isFinite(marker.y);

/**
 * Only markers standing in the player's own zone are compared here. Zone
 * coordinates repeat from zone to zone, so a marker one zone over would point
 * somewhere arbitrary; a marker that carries no zone at all came from an API
 * that only ever answers about where the player is, so it counts as local.
 */
const isInPlayerZone = (marker: MapMarker, playerZoneId: number | undefined) =>
  marker.zoneId == null || marker.zoneId === playerZoneId;

/**
 * A quest step's goal arrives as a cloud of markers sharing one step - every
 * spot the mob is known to stand. The compass wants one arrow per step, so the
 * nearest of each cloud stands in for it.
 */
const collapseStepGoals = (
  markers: MapMarker[],
  player: { x: number; y: number },
) => {
  const nearestByStep = new Map<string, MapMarker>();
  const rest: MapMarker[] = [];

  for (const marker of markers) {
    if (marker.type !== MapMarkerType.QuestStepGoal) {
      rest.push(marker);
      continue;
    }

    const key = `${marker.questId ?? ""}:${marker.questStepId ?? marker.id}`;
    const current = nearestByStep.get(key);
    if (
      !current ||
      distanceBetween(player, marker) < distanceBetween(player, current)
    ) {
      nearestByStep.set(key, marker);
    }
  }

  return [...rest, ...nearestByStep.values()];
};

/** Every marker a quest contributes: where to pick it up, what to kill, and
 *  where to hand it in once it is done. */
const getQuestMarkers = (quest: Quest): MapMarker[] => {
  const markers: MapMarker[] = [];

  for (const marker of [...quest.markers, ...getRememberedQuestStarts(quest)]) {
    if (!isPlaceable(marker)) continue;
    // A quest start the player has not been near yet is not theirs to know.
    if (isMarkerHiddenUntilFound(marker)) continue;
    if (
      marker.type === MapMarkerType.QuestFinish &&
      !isQuestReadyToFinish(quest)
    ) {
      continue;
    }
    markers.push({ ...marker, questId: marker.questId ?? quest.id });
  }

  return markers;
};

const noop = () => {};

/**
 * Everything the compass points at: the character's position and facing, and
 * the markers around them ordered nearest first.
 *
 * The feed is the map's own - the same websocket push of map objects, and the
 * same quest markers - so an icon on the compass is the same icon, from the
 * same source, as the one on BTMap.
 */
export const useCompassMarkers = (): CompassFeed => {
  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const playerPosition = usePlayerPosition();
  const { quests, refetchQuests, updateQuestProgress } = useGetQuests();
  const { stateMarkers } = useMapWebsocket(
    noop,
    refetchQuests,
    updateQuestProgress,
    setPlayerInfo,
  );

  // Walking into range of a quest giver adds a marker without changing any of
  // the props above, so the discovery store has to be watched directly.
  const questStartDiscoveryVersion = useSyncExternalStore(
    subscribeQuestStartDiscoveries,
    getQuestStartDiscoveryVersion,
  );

  const liveStateMarkers = useMemo(
    () =>
      applyLivePlayerCoordinates(stateMarkers, ALL_ZONES, playerPosition).map(
        (marker) =>
          marker.type === MapMarkerType.MainPlayer &&
          playerPosition.heading != null
            ? { ...marker, heading: playerPosition.heading }
            : marker,
      ),
    [playerPosition, stateMarkers],
  );

  const livePlayer = useMemo(
    () =>
      liveStateMarkers.find(
        (marker) =>
          marker.type === MapMarkerType.MainPlayer && isPlaceable(marker),
      ) ?? null,
    [liveStateMarkers],
  );

  // What another window heard, for the case where this one is not on the
  // receiving end of the stream. Re-read on a timer as well as on the storage
  // event so a publisher that goes away is noticed rather than leaving the
  // compass pointing at a position that stopped being true.
  const [shared, setShared] = useState<SharedMapSnapshot | null>(() =>
    readMapSnapshot(),
  );
  useEffect(() => {
    if (livePlayer) return;

    setShared(readMapSnapshot());
    const unsubscribe = onSharedMapSnapshot(setShared);
    const interval = window.setInterval(
      () => setShared(readMapSnapshot()),
      SNAPSHOT_STALE_MS / 2,
    );

    return () => {
      unsubscribe();
      window.clearInterval(interval);
    };
  }, [livePlayer]);

  const player = livePlayer ?? shared?.player ?? null;
  const source: CompassFeedSource = livePlayer
    ? "live"
    : shared?.player
      ? "shared"
      : "none";

  const facingBearing = headingToBearing(player?.heading);

  const targets = useMemo<CompassTarget[]>(() => {
    if (!player) return [];

    const playerZoneId = player.zoneId ?? playerInfo?.zoneId;
    const candidates: MapMarker[] = [];

    // A window drawing someone else's snapshot has no marker list of its own,
    // so it draws the markers that came with it.
    const worldMarkers = livePlayer
      ? liveStateMarkers
      : (shared?.markers ?? []);

    for (const marker of worldMarkers) {
      if (marker.type === MapMarkerType.MainPlayer) continue;
      if (!isPlaceable(marker)) continue;
      if (!isInPlayerZone(marker, playerZoneId)) continue;
      candidates.push(marker);
    }

    for (const quest of quests ?? []) {
      for (const marker of getQuestMarkers(quest)) {
        if (!isInPlayerZone(marker, playerZoneId)) continue;
        candidates.push(marker);
      }
    }

    const seen = new Set<string>();
    return collapseStepGoals(candidates, player)
      .filter((marker) => {
        const key = `${marker.type}:${marker.id}:${marker.objectId ?? ""}`;
        if (seen.has(key)) return false;
        seen.add(key);
        return true;
      })
      .map((marker) => {
        const bearing = bearingBetween(player, marker);
        return {
          marker,
          bearing,
          offset: relativeBearing(bearing - facingBearing),
          distance: distanceBetween(player, marker),
          priority: MARKER_PRIORITY[marker.type] ?? DEFAULT_PRIORITY,
        };
      })
      .sort((a, b) => a.distance - b.distance);
  }, [
    livePlayer,
    player,
    playerInfo?.zoneId,
    quests,
    questStartDiscoveryVersion,
    shared,
    liveStateMarkers,
    facingBearing,
  ]);

  return { player, facingBearing, targets, source };
};
