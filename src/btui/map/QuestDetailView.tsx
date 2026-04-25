import { useEffect, useMemo, useState } from "react";
import DetailedQuest from "../components/DetailedQuest";
import DetailedQuestNew from "../components/DetailedQuestNew";
import DetailedQuestMobslaying from "../components/DetailedQuestMobslaying";
import DetailedQuestMobslayingContainer from "../components/DetailedQuestMobslayingContainer";
import { getExplorationPolygons } from "../api/player";
import { Quest, MapMarker } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import { getDiscoveredPolygons, pointInPolygon } from "./exploration";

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
}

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

    if (!selectedQuest || selectedQuest.playerHas || selectedQuest.isFinished) {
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
          const response = await getExplorationPolygons(zoneId);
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
      <div className="bg-neutral-900 rounded-md w-full h-[620px] overflow-y-auto text-left">
        <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
          <button onClick={onClickBack}>
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-6"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="ysabeauBold text-base">Gathering rumors...</div>
        </div>
      </div>
    );
  }

  if (!canRevealDetails) {
    return (
      <div className="bg-neutral-900 rounded-md w-full h-[620px] overflow-y-auto text-left">
        <div className="flex justify-start items-center gap-2 bg-black rounded-t-md py-2 pr-2">
          <button onClick={onClickBack}>
            <svg
              xmlns="http://www.w3.org/2000/svg"
              fill="none"
              viewBox="0 0 24 24"
              strokeWidth={1.5}
              stroke="currentColor"
              className="size-6"
            >
              <path
                strokeLinecap="round"
                strokeLinejoin="round"
                d="M15.75 19.5 8.25 12l7.5-7.5"
              />
            </svg>
          </button>
          <div className="leading-none">
            <div className="mb-px ysabeauBold text-base leading-none">
              {selectedQuest.name}
            </div>
          </div>
        </div>
        <div className="px-5 py-6 text-center flex flex-col justify-center h-[560px]">
          <div className="ysabeauBold text-yellow-200 text-xl mb-4">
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
    />
  );
};

export default QuestDetailView;
