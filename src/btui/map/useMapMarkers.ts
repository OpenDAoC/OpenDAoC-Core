import { useMemo } from "react";
import staticMapMarkers from "../../data/static_map_markers.json";
import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { MapZone } from "../../models/MapZone";
import {
  defaultMarkerVisibility,
  MarkerVisibilitySettings,
} from "./markerSettings";

interface UseMapMarkersProps {
  quests: Quest[] | undefined;
  visibleQuests: Quest[];
  questMapMarkers: MapMarker[];
  currentMap: MapZone | undefined;
  selectedQuestId: number;
  stateMarkers: MapMarker[];
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  allmapobjects: any;
  lootRecommendationsMapMarkers: MapMarker[];
  focusedMarkerId?: string | null;
  markerVisibility: MarkerVisibilitySettings;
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

const isAreaQuestValue = (value: unknown) =>
  String(value ?? "").toLowerCase() === "areaquest";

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

const withQuestContext = (marker: MapMarker, quest: Quest): MapMarker => {
  if (!isAreaTaskQuestStart(marker, quest)) {
    return marker;
  }

  return {
    ...marker,
    metadata: {
      ...marker.metadata,
      isAreaTask: true,
    },
  };
};

export const useMapMarkers = ({
  quests,
  visibleQuests,
  questMapMarkers,
  currentMap,
  selectedQuestId,
  stateMarkers,
  showRealmOverview,
  showingFrontiers,
  allmapobjects,
  lootRecommendationsMapMarkers,
  focusedMarkerId,
  markerVisibility,
}: UseMapMarkersProps) => {
  const staticBTUIMarkers = useMemo(() => {
    const markers: MapMarker[] = [];
    for (const marker of staticMapMarkers) {
      if (marker.zoneID !== currentMap?.ZoneID && !showRealmOverview) continue;
      markers.push({
        id: marker.name,
        name: marker.name,
        type: MapMarkerType.Town,
        x: marker.mapZoneX,
        y: marker.mapZoneY,
        zoneId: marker.zoneID,
        imagePath: marker.image,
      });
    }
    return markers;
  }, [staticMapMarkers, currentMap, showRealmOverview]);

  const markerBrowserMarkers = useMemo(() => {
    let markers: MapMarker[] = [];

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

      if (allmapobjects) {
        let serverMapMarkers = allmapobjects as MapMarker[];
        if (!showingFrontiers && !showRealmOverview) {
          serverMapMarkers = serverMapMarkers.filter(
            (a) => a.zoneId === currentMap?.ZoneID,
          );
        }
        markers.push(...serverMapMarkers);
      }

      if (lootRecommendationsMapMarkers) {
        markers.push(...lootRecommendationsMapMarkers);
      }
    };

    if (showRealmOverview || showingFrontiers) {
      addWorldMarkers();
      return getUniqueDrawableMarkers(markers);
    }

    if (quests && selectedQuestId > 0) {
      const selectedQuest = quests.find((q) => q.id === selectedQuestId);
      if (selectedQuest) {
        for (let marker of selectedQuest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!selectedQuest.isComplete || !selectedQuest.playerHas) continue;
          }
          markers.push(withQuestContext(marker, selectedQuest));
        }
        for (let marker of questMapMarkers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          markers.push(withQuestContext(marker, selectedQuest));
        }
      }
    } else if (quests) {
      for (let quest of visibleQuests) {
        for (let marker of quest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!quest.isComplete || !quest.playerHas) continue;
          }
          markers.push(withQuestContext(marker, quest));
        }
      }
    }

    addWorldMarkers();

    return getUniqueDrawableMarkers(markers);
  }, [
    quests,
    visibleQuests,
    questMapMarkers,
    currentMap,
    selectedQuestId,
    stateMarkers,
    showRealmOverview,
    showingFrontiers,
    allmapobjects,
    lootRecommendationsMapMarkers,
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
