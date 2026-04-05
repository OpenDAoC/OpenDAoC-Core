import { useState, useEffect, useMemo } from "react";
import { Quest, MapMarker } from "../../models/Quest";
import { QuestCategory } from "../journal";
import { MapZone } from "../../models/MapZone";
import {
  ExplorationPolygon,
  getExplorationPolygons,
  getQuestMapMarkers,
} from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { getDiscoveredPolygons, pointInPolygon } from "./exploration";

interface UseQuestLogicProps {
  quests: Quest[] | undefined;
  onlyShowMyQuests: boolean;
  playerInfo: any;
  realmXZones: MapZone[];
  setOverrideMapZone: (zone: MapZone | undefined) => void;
}

export const useQuestLogic = ({
  quests,
  onlyShowMyQuests,
  playerInfo,
  realmXZones,
  setOverrideMapZone,
}: UseQuestLogicProps) => {
  const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
  const [questMapMarkers, setQuestMapMarkers] = useState<MapMarker[]>([]);
  const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(
    undefined,
  );
  const [discoveredPolygons, setDiscoveredPolygons] = useState<
    ExplorationPolygon[]
  >([]);

  useEffect(() => {
    const zoneId = playerInfo?.zoneId;
    if (!zoneId) {
      setDiscoveredPolygons([]);
      return;
    }

    let disposed = false;

    getExplorationPolygons(zoneId)
      .then((data) => {
        if (disposed || !data?.success) {
          if (!disposed) {
            setDiscoveredPolygons([]);
          }
          return;
        }

        setDiscoveredPolygons(
          getDiscoveredPolygons(zoneId, data.polygons ?? []),
        );
      })
      .catch(() => {
        if (!disposed) {
          setDiscoveredPolygons([]);
        }
      });

    return () => {
      disposed = true;
    };
  }, [playerInfo?.zoneId]);

  const visibleQuests = useMemo(() => {
    if (!quests) {
      return [];
    }

    const playerLevel = playerInfo?.level ?? 0;
    const playerZoneId = playerInfo?.zoneId;
    const currentQuests: Quest[] = [];
    const unlockedAreaQuests: Quest[] = [];
    const addedQuestIds = new Set<number>();

    const addQuest = (target: Quest[], quest: Quest) => {
      if (addedQuestIds.has(quest.id)) {
        return;
      }

      addedQuestIds.add(quest.id);
      target.push({ ...quest });
    };

    for (const quest of quests) {
      const cleanedQuest = { ...quest };
      cleanedQuest.name = cleanedQuest.name.replace("Introduction to ", "");
      cleanedQuest.steps = cleanedQuest.steps.map((step) => ({
        ...step,
        description: step.description.replace("Quest Goal: ", ""),
      }));

      const isCurrentQuest =
        !!cleanedQuest.playerHas && !cleanedQuest.isFinished;
      if (isCurrentQuest) {
        addQuest(currentQuests, cleanedQuest);
        continue;
      }

      if (onlyShowMyQuests) {
        continue;
      }

      if (cleanedQuest.category === "Mob Tasks") {
        continue;
      }

      if (playerLevel - (cleanedQuest.recommendedLevel ?? 0) >= 10) {
        continue;
      }

      if (!playerZoneId || discoveredPolygons.length === 0) {
        continue;
      }

      const isInUnlockedArea = cleanedQuest.markers.some(
        (marker) =>
          marker.type === MapMarkerType.QuestAccept &&
          marker.zoneId === playerZoneId &&
          discoveredPolygons.some((polygon) =>
            pointInPolygon(marker.x, marker.y, polygon.points),
          ),
      );

      if (isInUnlockedArea) {
        addQuest(unlockedAreaQuests, cleanedQuest);
      }
    }

    return [...currentQuests, ...unlockedAreaQuests];
  }, [
    discoveredPolygons,
    onlyShowMyQuests,
    playerInfo?.level,
    playerInfo?.zoneId,
    quests,
  ]);

  const questCategories = useMemo(() => {
    const currentQuests = visibleQuests.filter(
      (quest) => !!quest.playerHas && !quest.isFinished,
    );
    const unlockedAreaQuests = visibleQuests.filter(
      (quest) => !quest.playerHas || quest.isFinished,
    );

    const newCategories: QuestCategory[] = [];

    if (currentQuests.length > 0) {
      newCategories.push({
        name: "Current Quests",
        quests: currentQuests,
      });
    }

    if (unlockedAreaQuests.length > 0) {
      newCategories.push({
        name: `Unlocked Areas${playerInfo?.zoneName ? ` - ${playerInfo.zoneName}` : ""}`,
        quests: unlockedAreaQuests,
      });
    }

    return newCategories;
  }, [playerInfo?.zoneName, visibleQuests]);

  const selectedQuest: Quest | undefined = useMemo(() => {
    return quests?.find((a) => a.id === selectedQuestId);
  }, [selectedQuestId, quests]);

  useEffect(() => {
    if (selectedQuestId > 0) {
      getQuestMapMarkers(selectedQuestId)
        .then((data) => {
          console.log("[Map] quest map markers", data);
          if (data && data.markers) {
            setQuestMapMarkers(data.markers);

            const marker = data.markers[0];
            const zone = realmXZones.find((a) => a.ZoneID === marker.zoneId);
            setOverrideMapZone(zone);
            console.log("Set marker!", { marker, zone, realmXZones });
          }
        })
        .catch((error) => {
          console.error("[Map] Error fetching quest markers", error);
          setQuestMapMarkers([]);
        });
    } else {
      setQuestMapMarkers([]);
    }
  }, [selectedQuestId]);

  const onSelectQuest = (quest: Quest) => {
    setSelectedMarker(undefined);
    setSelectedQuestId(quest.id);
    if (quest.markers?.length > 0) {
      const playerZoneData = realmXZones.find(
        (a) => a.ZoneID === playerInfo?.zoneId,
      );
      if (quest.markers.some((a) => a.zoneId === playerZoneData?.ZoneID)) {
        setOverrideMapZone(playerZoneData);
      } else {
        const map = realmXZones.find(
          (a) => a.ZoneID === quest.markers[0].zoneId,
        );
        if (map) {
          setOverrideMapZone(map);
        }
      }
    }
  };

  const handleQuestBack = () => {
    setSelectedQuestId(-1);
    setSelectedMarker(undefined);
    setOverrideMapZone(undefined);
  };

  return {
    selectedQuestId,
    setSelectedQuestId,
    questMapMarkers,
    selectedMarker,
    setSelectedMarker,
    visibleQuests,
    questCategories,
    selectedQuest,
    onSelectQuest,
    handleQuestBack,
  };
};
