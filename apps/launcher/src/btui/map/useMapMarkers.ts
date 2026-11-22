import { useEffect, useMemo, useState, useSyncExternalStore } from "react";
import { invoke } from "../../runtime";
import staticMapMarkers from "../../data/static_map_markers.json";
import dungeonData from "../../data/zone_dungeons.json";
import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType, npcMarkerTypes } from "../components/MapMarker";
import { MapZone } from "../../models/MapZone";
import { getAllBundledZoneBounds } from "./mapCoordinates";
import type { ZoneBounds } from "./mapCoordinates";
import {
  defaultMarkerVisibility,
  MarkerVisibilitySettings,
} from "./markerSettings";
import { isAreaTaskQuestStart, isQuestReadyToFinish } from "../questState";
import { getConLevel } from "../../util";
import {
  getNpcLocationKey,
  getQuestStartDiscoveryVersion,
  getRememberedQuestStarts,
  isMarkerHiddenUntilFound,
  subscribeQuestStartDiscoveries,
} from "./questMarkerDiscovery";

interface UseMapMarkersProps {
  tomeNamedMarkers?: MapMarker[];
  tomeZoneId?: number;
  quests: Quest[] | undefined;
  visibleQuests: Quest[];
  questMapMarkers: MapMarker[];
  currentMap: MapZone | undefined;
  selectedQuestId: number;
  stateMarkers: MapMarker[];
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  lootRecommendationsMapMarkers: MapMarker[];
  focusedMarkerId?: string | null;
  markerVisibility: MarkerVisibilitySettings;
  playerLevel?: number;
  hideGreyNamed?: boolean;
}

const isDrawableMarker = (marker: MapMarker) =>
  marker &&
  typeof marker.id === "string" &&
  marker.id.length > 0 &&
  Number.isFinite(marker.x) &&
  Number.isFinite(marker.y);

const getUniqueDrawableMarkers = (markers: MapMarker[]) => {
  const seen = new Set<string>();

  return markers.filter((marker) => {
    if (!isDrawableMarker(marker)) return false;
    const key = `${marker.type}:${marker.id}:${marker.zoneId ?? ""}`;
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
};

// Markers that share an NPC compete for a single icon; the highest rank wins.
// Rank 0 opts out entirely - players, towns, keeps, pings and the like always
// keep their own marker even when an NPC stands on the same spot.
const getNpcCollapseRank = (marker: MapMarker) => {
  if (marker.type === MapMarkerType.QuestFinish) return 3;
  if (marker.type === MapMarkerType.QuestAccept) return 2;
  if (npcMarkerTypes.has(marker.type)) return 1;
  return 0;
};

/**
 * Collapse every quest/NPC marker standing on the same spot down to one icon:
 * several quests on a single NPC show one quest marker, and a quest marker
 * hides that NPC's service icon. A focused marker always survives so selecting
 * one from the marker list can't make it disappear.
 */
const collapseMarkersPerNpc = (
  markers: MapMarker[],
  focusedMarkerId?: string | null,
) => {
  const winnerByLocation = new Map<string, MapMarker>();

  for (const marker of markers) {
    if (getNpcCollapseRank(marker) === 0) continue;
    const key = getNpcLocationKey(marker);
    const current = winnerByLocation.get(key);
    if (!current) {
      winnerByLocation.set(key, marker);
      continue;
    }
    if (current.id === focusedMarkerId) continue;
    if (
      marker.id === focusedMarkerId ||
      getNpcCollapseRank(marker) > getNpcCollapseRank(current)
    ) {
      winnerByLocation.set(key, marker);
    }
  }

  return markers.filter(
    (marker) =>
      getNpcCollapseRank(marker) === 0 ||
      winnerByLocation.get(getNpcLocationKey(marker)) === marker,
  );
};

const isVisibleMarkerType = (
  marker: MapMarker,
  markerVisibility: MarkerVisibilitySettings,
) =>
  markerVisibility[marker.type] ?? defaultMarkerVisibility[marker.type] ?? true;

const isBTMapVisibleMarker = (_marker: MapMarker) => true; //_marker.type !== MapMarkerType.BindStone; //left commented out in case we want to restore this.

// Quest starts the player has never been near are dropped here rather than at
// each push site, so the marker list and the map agree on what has been found.
const isBrowsableMarker = (marker: MapMarker) =>
  isBTMapVisibleMarker(marker) && !isMarkerHiddenUntilFound(marker);

/**
 * Stamp dungeon bounds onto markers that lack their own mapArea fields,
 * using the bounds for the zone currently being viewed.
 * No connection to player position.
 */
const applyDungeonBounds = (
  markers: MapMarker[],
  viewedZoneBounds: ZoneBounds | null,
): MapMarker[] => {
  if (!viewedZoneBounds || viewedZoneBounds.width <= 0) return markers;

  return markers.map((m) => {
    if (m.zoneId !== viewedZoneBounds.zoneId) return m;
    if (m.type === MapMarkerType.Dungeon) return m;
    if (m.mapAreaWidth != null && m.mapAreaWidth > 0) return m;
    return {
      ...m,
      mapAreaX: viewedZoneBounds.offsetX,
      mapAreaY: viewedZoneBounds.offsetY,
      mapAreaWidth: viewedZoneBounds.width,
      mapAreaHeight: viewedZoneBounds.height,
    };
  });
};

/** Named NPCs carry their level in `metadata.level`, so the map can drop the
 *  ones that would con grey - nothing left to gain from killing them. A marker
 *  with no level is kept: it is unknown, not grey. */
const isGreyNamedForPlayer = (marker: MapMarker, playerLevel?: number) => {
  if (marker.type !== MapMarkerType.Boss) return false;

  const level = Number(marker.metadata?.level);
  if (!Number.isFinite(level) || level <= 0 || !playerLevel) return false;

  return getConLevel(level, playerLevel) === "daoc-gray";
};

const isGreyQuestForPlayer = (quest: Quest, playerLevel?: number) => {
  if (quest.nameColor === "daoc-gray") {
    return true;
  }

  if (!playerLevel || !quest.recommendedLevel) {
    return false;
  }

  return playerLevel - quest.recommendedLevel >= 9;
};

const withQuestContext = (marker: MapMarker, quest: Quest): MapMarker => {
  if (marker.type !== MapMarkerType.QuestAccept) {
    return marker;
  }

  return {
    ...marker,
    questId: marker.questId ?? quest.id,
    metadata: isAreaTaskQuestStart(marker, quest)
      ? {
          ...marker.metadata,
          isAreaTask: true,
        }
      : marker.metadata,
  };
};

const buildFinishAtPlayerMarker = (
  quest: Quest,
  playerMarker: MapMarker | undefined,
): MapMarker | null => {
  if (!playerMarker || !isQuestReadyToFinish(quest)) {
    return null;
  }

  return {
    ...playerMarker,
    id: `quest_${quest.id}_finish_command`,
    name: `${quest.name} - use /finish`,
    type: MapMarkerType.QuestFinish,
    questId: quest.id,
    metadata: {
      ...playerMarker.metadata,
      isFinishCommand: true,
    },
  };
};

// Module-level cache populated once at startup from `get_all_zone_bounds`.
// All subsequent lookups are synchronous O(1) — no async gap, no player-position dependency.
const zoneBoundsModuleCache = new Map<number, ZoneBounds | null>();

for (const bounds of getAllBundledZoneBounds()) {
  zoneBoundsModuleCache.set(bounds.zoneId, bounds);
}

// Eagerly load ALL zone bounds as soon as this module is first imported so that
// by the time any map component renders, the cache is already warm.
invoke<
  Array<{
    zone_id: number;
    offset_x: number;
    offset_y: number;
    width: number;
    height: number;
  }>
>("get_all_zone_bounds")
  .then((all) => {
    for (const raw of all) {
      if (raw.width > 0) {
        zoneBoundsModuleCache.set(raw.zone_id, {
          zoneId: raw.zone_id,
          offsetX: raw.offset_x,
          offsetY: raw.offset_y,
          width: raw.width,
          height: raw.height,
        });
      } else {
        zoneBoundsModuleCache.set(raw.zone_id, null);
      }
    }
  })
  .catch(() => {
    // regions.dat not loaded yet (no game path configured) — individual
    // per-zone fetches in useEffect will still populate entries on demand.
  });

export const useMapMarkers = ({
  tomeNamedMarkers,
  tomeZoneId,
  quests,
  visibleQuests,
  questMapMarkers,
  currentMap,
  selectedQuestId,
  stateMarkers,
  showRealmOverview,
  showingFrontiers,
  lootRecommendationsMapMarkers,
  focusedMarkerId,
  markerVisibility,
  playerLevel,
  hideGreyNamed,
}: UseMapMarkersProps) => {
  // Finding a new quest start has to redraw the map even though no quest,
  // marker or player prop changed.
  const questStartDiscoveryVersion = useSyncExternalStore(
    subscribeQuestStartDiscoveries,
    getQuestStartDiscoveryVersion,
  );

  // Fetch dungeon bounds for the currently viewed zone so icons render correctly
  // even when the player is in a different (non-dungeon) zone.
  const [viewedZoneBounds, setViewedZoneBounds] = useState<ZoneBounds | null>(
    () =>
      currentMap
        ? (zoneBoundsModuleCache.get(currentMap.ZoneID) ?? null)
        : null,
  );
  useEffect(() => {
    if (!currentMap) {
      setViewedZoneBounds(null);
      return;
    }
    // Check module-level cache first — synchronous, no extra render flash.
    if (zoneBoundsModuleCache.has(currentMap.ZoneID)) {
      setViewedZoneBounds(zoneBoundsModuleCache.get(currentMap.ZoneID) ?? null);
      return;
    }
    let cancelled = false;
    invoke<{
      zone_id: number;
      offset_x: number;
      offset_y: number;
      width: number;
      height: number;
    } | null>("get_zone_bounds", { zoneId: currentMap.ZoneID })
      .then((raw) => {
        if (cancelled) return;
        const bounds =
          raw && raw.width > 0
            ? {
                zoneId: currentMap.ZoneID,
                offsetX: raw.offset_x,
                offsetY: raw.offset_y,
                width: raw.width,
                height: raw.height,
              }
            : null;
        zoneBoundsModuleCache.set(currentMap.ZoneID, bounds);
        setViewedZoneBounds(bounds);
      })
      .catch(() => {
        if (!cancelled) {
          zoneBoundsModuleCache.set(currentMap.ZoneID, null);
          setViewedZoneBounds(null);
        }
      });
    return () => {
      cancelled = true;
    };
  }, [currentMap?.ZoneID]);

  const staticBTUIMarkers = useMemo(() => {
    const markers: MapMarker[] = [];
    for (const marker of staticMapMarkers) {
      if (
        marker.zoneID !== currentMap?.ZoneID &&
        !showRealmOverview &&
        !showingFrontiers
      )
        continue;
      const type = Object.values(MapMarkerType).includes(
        marker.type as MapMarkerType,
      )
        ? (marker.type as MapMarkerType)
        : MapMarkerType.Town;
      markers.push({
        id: marker.name,
        name: marker.name,
        type,
        x: marker.mapZoneX,
        y: marker.mapZoneY,
        z: marker.z,
        zoneId: marker.zoneID,
        imagePath: marker.image,
        metadata: marker.metadata,
      });
    }
    return markers;
  }, [staticMapMarkers, currentMap, showRealmOverview, showingFrontiers]);

  const dungeonMarkers = useMemo<MapMarker[]>(
    () =>
      currentMap && !showRealmOverview && !showingFrontiers
        ? dungeonData
            .filter((dungeon) => dungeon.ZoneID === currentMap.ZoneID)
            .map((dungeon) => ({
              id: `dungeon-${dungeon.ZoneID}-${dungeon.Name}`,
              name: dungeon.Name,
              type: MapMarkerType.Dungeon,
              x: dungeon.X,
              y: dungeon.Y,
              z: dungeon.Z,
              zoneId: dungeon.ZoneID,
              metadata: { regionId: dungeon.Region, info: dungeon.Info },
              imagePath: "dungeon_icon.webp",
            }))
        : [],
    [currentMap?.ZoneID, showRealmOverview, showingFrontiers],
  );

  const markerBrowserMarkers = useMemo(() => {
    let markers: MapMarker[] = [];
    const playerMarker = stateMarkers.find(
      (marker) => marker.type === MapMarkerType.MainPlayer,
    );

    const addWorldMarkers = () => {
      if (tomeNamedMarkers) markers.push(...tomeNamedMarkers);
      for (const marker of stateMarkers) {
        if (showingFrontiers) {
          markers.push(marker);
          continue;
        }

        if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
          continue;
        markers.push(marker);
      }

      markers.push(...staticBTUIMarkers);
      markers.push(...dungeonMarkers);

      if (lootRecommendationsMapMarkers) {
        markers.push(...lootRecommendationsMapMarkers);
      }
    };

    if (showRealmOverview || showingFrontiers) {
      addWorldMarkers();
      return getUniqueDrawableMarkers(
        applyDungeonBounds(markers, viewedZoneBounds).filter(
          (m) =>
            (tomeZoneId != null && m.zoneId === tomeZoneId) ||
            isBrowsableMarker(m),
        ),
      );
    }

    if (quests && selectedQuestId > 0) {
      const selectedQuest = quests.find((q) => q.id === selectedQuestId);
      if (selectedQuest) {
        for (let marker of [
          ...selectedQuest.markers,
          ...getRememberedQuestStarts(selectedQuest),
        ]) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (
            isAreaTaskQuestStart(marker, selectedQuest) &&
            isGreyQuestForPlayer(selectedQuest, playerLevel)
          )
            continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!isQuestReadyToFinish(selectedQuest)) continue;
          }
          markers.push(withQuestContext(marker, selectedQuest));
        }
        for (let marker of questMapMarkers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (
            isAreaTaskQuestStart(marker, selectedQuest) &&
            isGreyQuestForPlayer(selectedQuest, playerLevel)
          )
            continue;
          markers.push(withQuestContext(marker, selectedQuest));
        }
        const hasVisibleFinishMarker = markers.some(
          (marker) =>
            marker.type === MapMarkerType.QuestFinish &&
            marker.questId === selectedQuest.id,
        );
        if (!hasVisibleFinishMarker) {
          const finishAtPlayerMarker = buildFinishAtPlayerMarker(
            selectedQuest,
            playerMarker,
          );
          if (
            finishAtPlayerMarker &&
            (finishAtPlayerMarker.zoneId === currentMap?.ZoneID ||
              showRealmOverview)
          ) {
            markers.push(finishAtPlayerMarker);
          }
        }
      }
    } else if (quests) {
      for (let quest of visibleQuests) {
        let hasVisibleFinishMarker = false;
        for (let marker of [
          ...quest.markers,
          ...getRememberedQuestStarts(quest),
        ]) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (
            isAreaTaskQuestStart(marker, quest) &&
            isGreyQuestForPlayer(quest, playerLevel)
          )
            continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!isQuestReadyToFinish(quest)) continue;
            hasVisibleFinishMarker = true;
          }
          markers.push(withQuestContext(marker, quest));
        }
        if (!hasVisibleFinishMarker) {
          const finishAtPlayerMarker = buildFinishAtPlayerMarker(
            quest,
            playerMarker,
          );
          if (
            finishAtPlayerMarker &&
            (finishAtPlayerMarker.zoneId === currentMap?.ZoneID ||
              showRealmOverview)
          ) {
            markers.push(finishAtPlayerMarker);
          }
        }
      }
    }

    addWorldMarkers();

    return getUniqueDrawableMarkers(
      applyDungeonBounds(markers, viewedZoneBounds).filter(
        (m) =>
          (tomeZoneId != null && m.zoneId === tomeZoneId) ||
          isBrowsableMarker(m),
      ),
    );
  }, [
    tomeNamedMarkers,
    questStartDiscoveryVersion,
    tomeZoneId,
    quests,
    visibleQuests,
    questMapMarkers,
    currentMap,
    selectedQuestId,
    stateMarkers,
    showRealmOverview,
    showingFrontiers,
    lootRecommendationsMapMarkers,
    dungeonMarkers,
    viewedZoneBounds,
    playerLevel,
  ]);

  const mapMarkersToDraw = useMemo(
    () =>
      collapseMarkersPerNpc(
        markerBrowserMarkers.filter(
          (marker) =>
            // A quest handed in with /finish has no location of its own, so its
            // marker is stamped at the player and would just sit under the
            // player arrow. The marker list still carries it.
            !marker.metadata?.isFinishCommand &&
            (!hideGreyNamed || !isGreyNamedForPlayer(marker, playerLevel)) &&
            (isVisibleMarkerType(marker, markerVisibility) ||
              marker.id === focusedMarkerId),
        ),
        focusedMarkerId,
      ),
    [
      markerBrowserMarkers,
      focusedMarkerId,
      hideGreyNamed,
      markerVisibility,
      playerLevel,
    ],
  );

  // Time trial dots are drawn but kept out of the marker list (hundreds per trial).
  const listedMarkers = useMemo(
    () =>
      markerBrowserMarkers.filter(
        (marker) => marker.type !== MapMarkerType.TrialMob,
      ),
    [markerBrowserMarkers],
  );

  return {
    mapMarkersToDraw,
    markerBrowserMarkers: listedMarkers,
    staticBTUIMarkers,
  };
};
