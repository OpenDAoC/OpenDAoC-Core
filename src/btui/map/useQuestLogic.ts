import { useState, useEffect, useMemo } from "react";
import { Quest, MapMarker } from "../../models/Quest";
import { QuestCategory } from "../journal";
import { MapZone } from "../../models/MapZone";
import { getQuestMapMarkers } from "../api/player";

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

  const questCategories = useMemo(() => {
    if (quests) {
      const playerLevel = playerInfo?.level ?? 0;
      for (let quest of quests) {
        quest.name = quest.name.replace("Introduction to ", "");
        for (let step of quest.steps) {
          step.description = step.description.replace("Quest Goal: ", "");
        }
      }
      let newCategories: QuestCategory[] = [];
      for (let quest of quests) {
        if (onlyShowMyQuests && !quest.playerHas) continue;
        if (quest.category === "Mob Tasks") continue;
        if (playerLevel - (quest.recommendedLevel ?? 0) >= 10) continue;

        let category = newCategories.find((c) => c.name === quest.category);
        if (!category) {
          category = {
            name: quest.category,
            quests: [],
          };
          newCategories.push(category);
        }
        category.quests.push({ ...quest });
      }

      return newCategories;
    } else {
      return [];
    }
  }, [quests, onlyShowMyQuests, playerInfo?.level]);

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
    questCategories,
    selectedQuest,
    onSelectQuest,
    handleQuestBack,
  };
};
