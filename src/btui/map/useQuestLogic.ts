import { useEffect, useMemo, useState } from "react";
import { Quest, MapMarker } from "../../models/Quest";
import { QuestCategory } from "../journal";
import { MapZone } from "../../models/MapZone";
import { getQuestMapMarkers } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { getConLevel } from "../../util";
import { isAreaTaskQuest } from "../questState";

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
  const [selectedQuestSnapshot, setSelectedQuestSnapshot] = useState<
    Quest | undefined
  >(undefined);
  const [questMapMarkers, setQuestMapMarkers] = useState<MapMarker[]>([]);
  const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(
    undefined,
  );
  const [showAllQuests, setShowAllQuests] = useState(false);

  const isQuestInZone = (quest: Quest, zoneId?: number) => {
    if (!zoneId) {
      return false;
    }

    if (quest.zoneId === zoneId) {
      return true;
    }

    return quest.markers.some(
      (marker) =>
        marker.type === MapMarkerType.QuestAccept && marker.zoneId === zoneId,
    );
  };

  const getQuestZoneName = (quest: Quest) => {
    const resolvedZoneId =
      quest.markers.find((marker) => marker.zoneId != null)?.zoneId ??
      quest.zoneId;

    if (resolvedZoneId != null) {
      return (
        realmXZones.find((zone) => zone.ZoneID === resolvedZoneId)?.ZoneName ??
        quest.zone
      );
    }

    return quest.zone;
  };

  const visibleQuests = useMemo(() => {
    if (!quests) {
      return [];
    }

    const playerLevel = playerInfo?.level ?? 0;
    const playerZoneId = playerInfo?.zoneId;
    const currentQuests: Quest[] = [];
    const currentZoneQuests: Quest[] = [];
    const otherQuests: Quest[] = [];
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

      if (!showAllQuests) {
        // Hide grey quests based on proper con color calculation
        if (
          getConLevel(cleanedQuest.recommendedLevel, playerLevel) ===
          "daoc-gray"
        ) {
          continue;
        }
      }

      if (isQuestInZone(cleanedQuest, playerZoneId)) {
        addQuest(currentZoneQuests, cleanedQuest);
      } else {
        addQuest(otherQuests, cleanedQuest);
      }
    }

    return [...currentQuests, ...currentZoneQuests, ...otherQuests];
  }, [
    onlyShowMyQuests,
    showAllQuests,
    playerInfo?.level,
    playerInfo?.zoneId,
    quests,
  ]);

  const questCategories = useMemo(() => {
    // Unacquired area tasks ("skull" quests) are found via their map marker, so
    // keep those out of the list. Once acquired, list them with current quests
    // so BTMap can display their live step progress.
    const listedQuests = visibleQuests.filter(
      (quest) => !isAreaTaskQuest(quest) || !!quest.playerHas,
    );

    const activeQuests = listedQuests.filter(
      (quest) => !!quest.playerHas && !quest.isFinished,
    );
    const currentZoneQuests = listedQuests.filter(
      (quest) =>
        !(quest.playerHas && !quest.isFinished) &&
        isQuestInZone(quest, playerInfo?.zoneId),
    );
    const otherQuests = listedQuests.filter(
      (quest) =>
        !(quest.playerHas && !quest.isFinished) &&
        !isQuestInZone(quest, playerInfo?.zoneId),
    );

    const newCategories: QuestCategory[] = [];

    if (activeQuests.length > 0) {
      newCategories.push({
        name: "Current Quests",
        quests: activeQuests,
      });
    }

    if (currentZoneQuests.length > 0) {
      newCategories.push({
        name: playerInfo?.zoneName
          ? `${playerInfo.zoneName} | Current Zone`
          : "Current Zone",
        quests: currentZoneQuests,
      });
    }

    if (otherQuests.length > 0) {
      const otherQuestCategories = new Map<string, Quest[]>();

      for (const quest of otherQuests) {
        const zoneName = getQuestZoneName(quest) || "Other Quests";
        const existing = otherQuestCategories.get(zoneName);

        if (existing) {
          existing.push(quest);
          continue;
        }

        otherQuestCategories.set(zoneName, [quest]);
      }

      for (const [name, categoryQuests] of otherQuestCategories) {
        newCategories.push({
          name,
          quests: categoryQuests,
        });
      }
    }

    return newCategories;
  }, [playerInfo?.zoneId, playerInfo?.zoneName, realmXZones, visibleQuests]);

  const selectedQuest: Quest | undefined = useMemo(() => {
    if (selectedQuestId < 0) {
      return undefined;
    }

    return (
      quests?.find((a) => a.id === selectedQuestId) ?? selectedQuestSnapshot
    );
  }, [quests, selectedQuestId, selectedQuestSnapshot]);

  useEffect(() => {
    if (selectedQuestId < 0 || !quests) {
      return;
    }

    const freshSelectedQuest = quests.find(
      (quest) => quest.id === selectedQuestId,
    );
    if (freshSelectedQuest) {
      setSelectedQuestSnapshot(freshSelectedQuest);
    }
  }, [quests, selectedQuestId]);

  useEffect(() => {
    if (selectedQuestId > 0) {
      getQuestMapMarkers(selectedQuestId)
        .then((data) => {
          console.log("[Map] quest map markers", data);
          if (data && data.markers) {
            setQuestMapMarkers(data.markers);

            const marker = data.markers[0];
            if (!marker) {
              return;
            }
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
  }, [realmXZones, selectedQuestId, setOverrideMapZone]);

  const onSelectQuest = (quest: Quest) => {
    setSelectedMarker(undefined);
    setSelectedQuestId(quest.id);
    setSelectedQuestSnapshot(quest);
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
    setSelectedQuestSnapshot(undefined);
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
    showAllQuests,
    setShowAllQuests,
  };
};
