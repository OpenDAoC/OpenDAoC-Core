import { useEffect, useMemo, useState } from "react";
import DetailedQuest from "../components/DetailedQuest";
import DetailedQuestNew from "../components/DetailedQuestNew";
import DetailedQuestMobslaying from "../components/DetailedQuestMobslaying";
import DetailedQuestMobslayingContainer from "../components/DetailedQuestMobslayingContainer";
import { Quest, MapMarker } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import {
  getCachedExplorationPolygons,
  getDiscoveredPolygons,
  pointInPolygon,
} from "./exploration";

interface QuestDetailViewProps {
  selectedQuest: Quest;
  refetchQuests: () => Promise<any>;
  onClickBack: () => void;
  inventoryItems: any[];
  questMapMarkers: MapMarker[];
  onSelectQuest: (quest: Quest) => void;
  playerInfo: any;
  allZones: MapZone[];
  allQuests: Quest[];
  setOverrideMapZone: (zone: MapZone | undefined) => void;
  heatmapQuestIds: number[];
  onToggleQuestHeatmap: (quest: Quest) => void;
  isGrouped: boolean;
}

export const shouldAutoRevealQuest = (quest?: Quest) =>
  !quest ||
  !!quest.playerHas ||
  !!quest.isFinished ||
  quest.category === "Epic" ||
  !!quest.storyline;

const QuestDetailView: React.FC<QuestDetailViewProps> = ({
  selectedQuest,
  refetchQuests,
  onClickBack,
  inventoryItems,
  questMapMarkers,
  onSelectQuest,
  playerInfo,
  allZones,
  allQuests,
  setOverrideMapZone,
  heatmapQuestIds,
  onToggleQuestHeatmap,
  isGrouped,
}) => {
  const [canRevealDetails, setCanRevealDetails] = useState<boolean | null>(
    null,
  );

  const detailMarkers = useMemo(() => {
    if (questMapMarkers.length > 0) {
      return questMapMarkers;
    }

    return selectedQuest?.markers ?? [];
  }, [questMapMarkers, selectedQuest]);

  const concealedZoneName = useMemo(() => {
    const fallbackZoneId =
      detailMarkers.find((marker) => marker.zoneId != null)?.zoneId ??
      selectedQuest.zoneId;

    if (!fallbackZoneId) {
      return selectedQuest.zone || "that land";
    }

    return (
      allZones.find((zone) => zone.ZoneID === fallbackZoneId)?.ZoneName ??
      selectedQuest.zone ??
      "that land"
    );
  }, [allZones, detailMarkers, selectedQuest]);

  useEffect(() => {
    let disposed = false;

    if (shouldAutoRevealQuest(selectedQuest)) {
      setCanRevealDetails(true);
      return () => {
        disposed = true;
      };
    }

    const markersWithZones = detailMarkers.filter(
      (marker) => marker.zoneId != null,
    );

    if (markersWithZones.length === 0) {
      setCanRevealDetails(true);
      return () => {
        disposed = true;
      };
    }

    setCanRevealDetails(null);

    const zoneIds = Array.from(
      new Set(markersWithZones.map((marker) => marker.zoneId as number)),
    );

    Promise.all(
      zoneIds.map(async (zoneId) => {
        try {
          const response = await getCachedExplorationPolygons(zoneId);
          if (!response?.success) {
            return [zoneId, null] as const;
          }

          return [
            zoneId,
            getDiscoveredPolygons(
              zoneId,
              response.polygons ?? [],
              playerInfo?.name,
            ),
          ] as const;
        } catch (error) {
          console.error(
            "[QuestDetailView] Failed to load exploration polygons",
            {
              zoneId,
              error,
            },
          );
          return [zoneId, null] as const;
        }
      }),
    ).then((zoneEntries) => {
      if (disposed) {
        return;
      }

      const zonePolygons = new Map(zoneEntries);
      const requestFailed = zoneEntries.some(
        ([, polygons]) => polygons === null,
      );
      if (requestFailed) {
        setCanRevealDetails(true);
        return;
      }

      const hasExploredMarker = markersWithZones.some((marker) => {
        const polygons = zonePolygons.get(marker.zoneId as number);
        return !!polygons?.some((polygon) =>
          pointInPolygon(marker.x, marker.y, polygon.points),
        );
      });

      setCanRevealDetails(hasExploredMarker);
    });

    return () => {
      disposed = true;
    };
  }, [detailMarkers, selectedQuest]);

  if (canRevealDetails === null) {
    return (
      <div className="w-full border border-[#5c3a18]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
        <div className="flex h-[34px] items-center gap-2 border-b border-neutral-800 bg-black px-2">
          <button
            onClick={onClickBack}
            className="flex h-[24px] w-[24px] shrink-0 items-center justify-center border border-neutral-700 bg-neutral-950 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-4"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="ysabeauBold text-sm text-btgold">
            Gathering rumors...
          </div>
        </div>
        <div className="flex h-[591px] items-center justify-center text-sm text-neutral-500">
          Loading quest details...
        </div>
      </div>
    );
  }

  if (!canRevealDetails) {
    return (
      <div className="w-full border border-[#5c3a18]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
        <div className="flex h-[34px] items-center gap-2 border-b border-neutral-800 bg-black px-2">
          <button
            onClick={onClickBack}
            className="flex h-[24px] w-[24px] shrink-0 items-center justify-center border border-neutral-700 bg-neutral-950 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900"
          >
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-4"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="min-w-0 flex-1 leading-none">
            <div className="truncate ysabeauBold text-sm leading-none text-btgold">
              {selectedQuest.name}
            </div>
          </div>
        </div>
        <div className="flex h-[591px] flex-col items-center justify-center px-5 text-center">
          <div className="ysabeauBold text-btgold text-xl mb-4">
            The tale is still half-hidden.
          </div>
          <div className="text-base leading-7 text-neutral-200">
            The folk of {concealedZoneName} still speak of this matter in hushed
            fragments. Roam {concealedZoneName} a while longer, learn its paths,
            and earn the trust of the land before the full details of this quest
            are revealed to you.
          </div>
        </div>
      </div>
    );
  }

  if (selectedQuest?.customDesign === "new") {
    return (
      <DetailedQuestNew
        refetchQuests={refetchQuests}
        onClickBack={onClickBack}
        quest={selectedQuest}
        inventoryItems={inventoryItems}
        isGrouped={isGrouped}
      />
    );
  }

  if (selectedQuest?.category === "Mob Tasks") {
    return (
      <DetailedQuestMobslaying
        questMapMarkers={questMapMarkers}
        onSelectQuest={onSelectQuest}
        refetchQuests={refetchQuests}
        playerInfo={playerInfo}
        onClickBack={onClickBack}
        allZones={allZones}
        quest={selectedQuest}
        allQuests={allQuests}
        inventoryItems={inventoryItems}
        setOverrideMapZone={setOverrideMapZone}
      />
    );
  }

  if (selectedQuest?.customDesign === "mobslaying") {
    return (
      <DetailedQuestMobslayingContainer
        onSelectQuest={onSelectQuest}
        refetchQuests={refetchQuests}
        playerInfo={playerInfo}
        onClickBack={onClickBack}
        quest={selectedQuest}
        allQuests={allQuests}
        inventoryItems={inventoryItems}
      />
    );
  }

  return (
    <DetailedQuest
      refetchQuests={refetchQuests}
      onClickBack={onClickBack}
      quest={selectedQuest}
      inventoryItems={inventoryItems}
      isHeatmapEnabled={heatmapQuestIds.includes(selectedQuest.id)}
      onToggleHeatmap={onToggleQuestHeatmap}
      isGrouped={isGrouped}
    />
  );
};

export default QuestDetailView;
