import { useMemo } from "react";
import staticMapMarkers from "../../data/static_map_markers.json";
import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { MapZone } from "../../models/MapZone";

interface UseMapMarkersProps {
  quests: Quest[] | undefined;
  visibleQuests: Quest[];
  currentMap: MapZone | undefined;
  selectedQuestId: number;
  stateMarkers: MapMarker[];
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  allmapobjects: any;
  lootRecommendationsMapMarkers: MapMarker[];
}

export const useMapMarkers = ({
  quests,
  visibleQuests,
  currentMap,
  selectedQuestId,
  stateMarkers,
  showRealmOverview,
  showingFrontiers,
  allmapobjects,
  lootRecommendationsMapMarkers,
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

  const mapMarkersToDraw = useMemo(() => {
    if (!quests) return [];

    if (showRealmOverview || showingFrontiers) {
      return stateMarkers.filter((m) => m.type === MapMarkerType.MainPlayer);
    }

    console.log(
      "[Map] currentMap changed to " +
        currentMap?.ZoneName +
        " - " +
        selectedQuestId,
    );

    let markers: MapMarker[] = [];

    if (selectedQuestId > 0) {
      const selectedQuest = quests.find((q) => q.id === selectedQuestId);
      if (selectedQuest) {
        for (let marker of selectedQuest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!selectedQuest.isComplete || !selectedQuest.playerHas) continue;
          }
          markers.push(marker);
        }
      }
    } else {
      console.log(
        "Trying to show markers, currently in map " + currentMap?.ZoneName,
      );
      for (let quest of visibleQuests) {
        for (let marker of quest.markers) {
          if (marker.zoneId !== currentMap?.ZoneID && !showRealmOverview)
            continue;
          if (marker.type === MapMarkerType.QuestStepGoal) continue;
          if (marker.type === MapMarkerType.QuestFinish) {
            if (!quest.isComplete || !quest.playerHas) continue;
          }
          markers.push(marker);
        }
      }
    }

    console.log("debugwubug stateMarkers", stateMarkers);
    console.log("debugwubug allmapobjects", allmapobjects);
    for (const marker of stateMarkers) {
      if (
        marker.zoneId !== currentMap?.ZoneID &&
        !showRealmOverview &&
        !showingFrontiers
      )
        continue;
      markers.push(marker);
    }

    markers.push(...staticBTUIMarkers);
    if (allmapobjects) {
      let serverMapMarkers = allmapobjects as MapMarker[];
      if (showingFrontiers) {
        serverMapMarkers = serverMapMarkers;
      } else {
        serverMapMarkers = serverMapMarkers.filter(
          (a) => a.zoneId === currentMap?.ZoneID,
        );
      }
      markers.push(...serverMapMarkers);
    }
    if (lootRecommendationsMapMarkers) {
      markers.push(...lootRecommendationsMapMarkers);
    }

    console.log("[Map] mapMarkersToDraw - stateMarkers", stateMarkers);
    console.log(
      "[Map] mapMarkersToDraw for map " + currentMap?.ZoneName,
      markers,
    );
    console.log("allmapobjects dd", allmapobjects);
    return markers;
  }, [
    quests,
    visibleQuests,
    currentMap,
    selectedQuestId,
    stateMarkers,
    showRealmOverview,
    allmapobjects,
    lootRecommendationsMapMarkers,
  ]);

  return { mapMarkersToDraw, staticBTUIMarkers };
};
