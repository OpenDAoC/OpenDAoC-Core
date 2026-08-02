import { useEffect, useMemo, useRef, useState } from "react";
import { Quest, MapMarker } from "../../models/Quest";
import { QuestCategory } from "../journal";
import { MapZone } from "../../models/MapZone";
import { getQuestMapMarkers } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { getConLevel } from "../../util";
import { isAreaTaskQuest } from "../questState";
import {
  discoverQuestStarts,
  loadQuestStartDiscoveries,
} from "./questMarkerDiscovery";

interface UseQuestLogicProps {
  quests: Quest[] | undefined;
  onlyShowMyQuests: boolean;
  playerInfo: any;
  playerMarker: MapMarker | undefined;
  realmXZones: MapZone[];
  setOverrideMapZone: (zone: MapZone | undefined) => void;
}

export const useQuestLogic = ({
  quests,
  onlyShowMyQuests,
  playerInfo,
  playerMarker,
  realmXZones,
  setOverrideMapZone,
}: UseQuestLogicProps) => {
  const [selectedQuestId, setSelectedQuestId] = useState<number>(-1);
  const [selectedQuestSnapshot, setSelectedQuestSnapshot] = useState<
    Quest | undefined
  >(undefined);
  const [questMarkersByQuestId, setQuestMarkersByQuestId] = useState<
    Record<number, MapMarker[]>
  >({});
  const [heatmapQuestIds, setHeatmapQuestIds] = useState<number[]>([]);
  const [selectedMarker, setSelectedMarker] = useState<MapMarker | undefined>(
    undefined,
  );
  const [showAllQuests, setShowAllQuests] = useState(false);

  // The catalog carries every quest start in the realm, so the map only draws
  // the ones this character has found. Re-running on each position update is
  // cheap: a start that is already known is skipped without any distance math.
  useEffect(() => {
    loadQuestStartDiscoveries(playerInfo?.name);

    const playerPosition =
      playerMarker &&
      Number.isFinite(playerMarker.x) &&
      Number.isFinite(playerMarker.y)
        ? {
            zoneId: playerMarker.zoneId,
            x: playerMarker.x,
            y: playerMarker.y,
          }
        : undefined;

    discoverQuestStarts(quests, playerPosition);
  }, [
    quests,
    playerInfo?.name,
    playerMarker?.zoneId,
    playerMarker?.x,
    playerMarker?.y,
  ]);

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

  const getQuestZoneId = (quest: Quest) =>
    quest.markers.find((marker) => marker.zoneId != null)?.zoneId ??
    quest.zoneId;

  const getQuestZoneName = (quest: Quest) => {
    const resolvedZoneId = getQuestZoneId(quest);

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
      // Current quests span the whole realm, so they are grouped by zone with
      // the zone the player is standing in first. The resolved name is written
      // back so the panel can label each group without re-resolving it.
      const playerZoneId = playerInfo?.zoneId;
      const zoneRankByQuestId = new Map<number, number>();
      const zonedActiveQuests = activeQuests.map((quest) => {
        const zone = getQuestZoneName(quest) ?? quest.zone;
        // An unresolved zone can't be grouped with anything, so it goes last.
        zoneRankByQuestId.set(
          quest.id,
          !zone ? 2 : getQuestZoneId(quest) === playerZoneId ? 0 : 1,
        );

        return { ...quest, zone };
      });
      zonedActiveQuests.sort(
        (a, b) =>
          (zoneRankByQuestId.get(a.id) ?? 1) -
            (zoneRankByQuestId.get(b.id) ?? 1) ||
          (a.zone ?? "").localeCompare(b.zone ?? ""),
      );

      newCategories.push({
        name: "Current Quests",
        quests: zonedActiveQuests,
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

  // Markers are needed for the quest being read in the detail view and for
  // every quest whose heatmap is toggled on, so they're cached per quest id.
  const questIdsNeedingMarkers = useMemo(() => {
    const ids = new Set<number>();
    if (selectedQuestId > 0) {
      ids.add(selectedQuestId);
    }
    for (const questId of heatmapQuestIds) {
      if (questId > 0) {
        ids.add(questId);
      }
    }
    return [...ids];
  }, [heatmapQuestIds, selectedQuestId]);

  // Markers describe the objectives of the step a quest is on, so a cached set
  // is only good until the player advances that quest.
  const fetchedStepIdByQuestIdRef = useRef<Record<number, number | undefined>>(
    {},
  );
  useEffect(() => {
    for (const questId of questIdsNeedingMarkers) {
      const currentStepId = quests?.find(
        (quest) => quest.id === questId,
      )?.currentStepId;
      if (
        questId in fetchedStepIdByQuestIdRef.current &&
        fetchedStepIdByQuestIdRef.current[questId] === currentStepId
      ) {
        continue;
      }

      fetchedStepIdByQuestIdRef.current[questId] = currentStepId;
      getQuestMapMarkers(questId)
        .then((data) => {
          setQuestMarkersByQuestId((prev) => ({
            ...prev,
            [questId]: data?.markers ?? [],
          }));
        })
        .catch((error) => {
          console.error("[Map] Error fetching quest markers", error);
          delete fetchedStepIdByQuestIdRef.current[questId];
          setQuestMarkersByQuestId((prev) => ({ ...prev, [questId]: [] }));
        });
    }
  }, [questIdsNeedingMarkers, quests]);

  const questMapMarkers = useMemo(
    () =>
      selectedQuestId > 0 ? (questMarkersByQuestId[selectedQuestId] ?? []) : [],
    [questMarkersByQuestId, selectedQuestId],
  );

  // Only follow a quest's markers to their zone once per selection, otherwise a
  // heatmap toggle finishing its fetch would yank the map back.
  const navigatedQuestIdRef = useRef<number | null>(null);
  useEffect(() => {
    if (selectedQuestId <= 0) {
      return;
    }
    if (navigatedQuestIdRef.current === selectedQuestId) {
      return;
    }

    const marker = questMapMarkers[0];
    if (!marker) {
      return;
    }

    navigatedQuestIdRef.current = selectedQuestId;
    setOverrideMapZone(realmXZones.find((a) => a.ZoneID === marker.zoneId));
  }, [questMapMarkers, realmXZones, selectedQuestId, setOverrideMapZone]);

  const heatmapMarkers = useMemo(() => {
    const markers: MapMarker[] = [];

    for (const questId of heatmapQuestIds) {
      const fetchedMarkers = questMarkersByQuestId[questId];
      if (fetchedMarkers && fetchedMarkers.length > 0) {
        markers.push(...fetchedMarkers);
        continue;
      }

      // No server-provided markers for this quest, so fall back to the goal
      // markers of the step the player is currently on.
      const quest = quests?.find((a) => a.id === questId);
      if (!quest) {
        continue;
      }
      markers.push(
        ...(quest.markers ?? []).filter(
          (marker) =>
            marker.type === MapMarkerType.QuestStepGoal &&
            marker.id === `quest_step_goal_${quest.currentStepId}`,
        ),
      );
    }

    return markers;
  }, [heatmapQuestIds, questMarkersByQuestId, quests]);

  const toggleQuestHeatmap = (quest: Quest) => {
    setHeatmapQuestIds((prev) =>
      prev.includes(quest.id)
        ? prev.filter((questId) => questId !== quest.id)
        : [...prev, quest.id],
    );
  };

  const clearQuestHeatmaps = () => {
    setHeatmapQuestIds([]);
  };

  const onSelectQuest = (quest: Quest) => {
    setSelectedMarker(undefined);
    navigatedQuestIdRef.current = null;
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
    navigatedQuestIdRef.current = null;
    setOverrideMapZone(undefined);
  };

  return {
    selectedQuestId,
    setSelectedQuestId,
    questMapMarkers,
    heatmapMarkers,
    heatmapQuestIds,
    toggleQuestHeatmap,
    clearQuestHeatmaps,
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
