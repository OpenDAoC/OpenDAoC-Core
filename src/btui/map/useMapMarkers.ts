import { useEffect, useMemo, useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import staticMapMarkers from "../../data/static_map_markers.json";
import dungeonData from "../../data/zone_dungeons.json";
import bundledRegionsDat from "../../data/regions.dat?raw";
import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { MapZone } from "../../models/MapZone";
import {
  defaultMarkerVisibility,
  MarkerVisibilitySettings,
} from "./markerSettings";
import { isQuestReadyToFinish } from "../questState";

interface ZoneBounds {
  zoneId: number;
  offsetX: number;
  offsetY: number;
  width: number;
  height: number;
}

interface UseMapMarkersProps {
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

const isVisibleMarkerType = (
  marker: MapMarker,
  markerVisibility: MarkerVisibilitySettings,
) =>
  markerVisibility[marker.type] ?? defaultMarkerVisibility[marker.type] ?? true;

const isBTMapVisibleMarker = (marker: MapMarker) =>
  marker.type !== MapMarkerType.BindStone;

const isAreaQuestValue = (value: unknown) =>
  String(value ?? "").toLowerCase() === "areaquest";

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

const isAreaTaskQuestStart = (marker: MapMarker, quest: Quest) =>
  marker.type === MapMarkerType.QuestAccept &&
  (quest.isAreaQuest === true ||
    isAreaQuestValue(quest.type) ||
    isAreaQuestValue(quest.questType) ||
    isAreaQuestValue(quest.category) ||
    isAreaQuestValue(quest.customDesign) ||
    marker.metadata?.isAreaTask === true ||
    marker.metadata?.isAreaQuest === true ||
    isAreaQuestValue(marker.metadata?.type) ||
    isAreaQuestValue(marker.metadata?.questType));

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

const loadBundledZoneBounds = () => {
  let current:
    | { prefix: string; zoneId: number; values: Partial<ZoneBounds> }
    | undefined;

  const commit = () => {
    if (!current) return;
    const { zoneId, values } = current;
    if (
      values.offsetX != null &&
      values.offsetY != null &&
      values.width != null &&
      values.height != null
    ) {
      zoneBoundsModuleCache.set(zoneId, {
        zoneId,
        offsetX: values.offsetX,
        offsetY: values.offsetY,
        width: values.width,
        height: values.height,
      });
    }
  };

  for (const rawLine of bundledRegionsDat.split(/\r?\n/)) {
    const line = rawLine.trim();
    const zoneEntry = line.match(/^(zone\d+)_number=(\d+)$/);

    if (line.startsWith("[")) {
      commit();
      current = undefined;
      continue;
    }

    if (zoneEntry) {
      commit();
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

  commit();
};

loadBundledZoneBounds();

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
}: UseMapMarkersProps) => {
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
              imagePath: "dungeon_icon.png",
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
          isBTMapVisibleMarker,
        ),
      );
    }

    if (quests && selectedQuestId > 0) {
      const selectedQuest = quests.find((q) => q.id === selectedQuestId);
      if (selectedQuest) {
        for (let marker of selectedQuest.markers) {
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
        for (let marker of quest.markers) {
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
        isBTMapVisibleMarker,
      ),
    );
  }, [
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
      markerBrowserMarkers.filter(
        (marker) =>
          isVisibleMarkerType(marker, markerVisibility) ||
          marker.id === focusedMarkerId,
      ),
    [markerBrowserMarkers, focusedMarkerId, markerVisibility],
  );

  return { mapMarkersToDraw, markerBrowserMarkers, staticBTUIMarkers };
};
