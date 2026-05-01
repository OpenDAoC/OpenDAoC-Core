import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import zoneData from "../../data/zone_data.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useQuery } from "@tanstack/react-query";
import BTUIWindow from "../components/BTUIWindow";
import { Suspense, lazy, useEffect, useMemo, useState } from "react";
import { useGetQuests } from "../../hooks/useGetQuests";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { WindowType } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import { MapZone } from "../../models/MapZone";
import { MapMarkerType } from "../components/MapMarker";
import { MapMarker, Quest } from "../../models/Quest";
import { useInterval } from "../../hooks/useInterval";
import {
  getEchoesOfZone,
  getLootRecommendations,
  LootRecommendation,
  requestDynamicMapUpdate,
  ZoneEchoMob,
  getQuestMapMarkers,
} from "../api/player";
import SelectedMapMarker from "../components/SelectedMapMarker";
import { useLocalStorage } from "@uidotdev/usehooks";
import {
  FULL_SIZE,
  ONLY_MAP_SIZE,
  ADJACENT_ZONE_IDS_BY_ZONE_ID,
} from "./MapConstants";
import { useMapWebsocket } from "./useMapWebsocket";
import { useMapPanZoom } from "./useMapPanZoom";
import { useMapMarkers } from "./useMapMarkers";
import { useQuestLogic } from "./useQuestLogic";
import { useZoneData } from "./useZoneData";
import { httpGet } from "../../http/http";
import type { ActivePosting, ActivePostingsResponse } from "../lfg";

const MapRenderer = lazy(() => import("./MapRenderer"));
const QuestPanel = lazy(() => import("./QuestPanel"));
const MapControls = lazy(() => import("./MapControls"));
const QuestDetailView = lazy(() => import("./QuestDetailView"));
const RightSidePanel = lazy(() => import("./RightSidePanel"));

interface SharedLocationPayload {
  id?: string;
  zoneId: number;
  zoneName?: string;
  x: number;
  y: number;
  z?: number;
}

const readSharedLocationPayload = (): SharedLocationPayload | null => {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    if (!raw) return null;
    const parsed = JSON.parse(raw);
    return normalizeSharedLocationPayload(parsed);
  } catch {
    return null;
  }
};

const normalizeSharedLocationPayload = (
  payload: unknown,
): SharedLocationPayload | null => {
  const source =
    (payload as any)?.sharedLocation ??
    (payload as any)?.payload?.sharedLocation ??
    payload;

  if (!source || typeof source !== "object") {
    return null;
  }

  const zoneId = Number((source as any).zoneId);
  const x = Number((source as any).x);
  const y = Number((source as any).y);
  const zValue = (source as any).z;
  const z = zValue == null || zValue === "" ? undefined : Number(zValue);

  if (!Number.isFinite(zoneId) || !Number.isFinite(x) || !Number.isFinite(y)) {
    return null;
  }

  return {
    id:
      typeof (source as any).id === "string" && (source as any).id
        ? (source as any).id
        : undefined,
    zoneId,
    zoneName:
      typeof (source as any).zoneName === "string"
        ? (source as any).zoneName
        : undefined,
    x,
    y,
    z: Number.isFinite(z) ? z : undefined,
  };
};

const getAcceptedGroupSize = (posting: ActivePosting) =>
  Math.max(posting.currentSize || 0, posting.creatorCharacterId ? 1 : 0);

const getOpenSlotCount = (posting: ActivePosting) =>
  Math.max(
    0,
    (posting.neededRoles || []).reduce(
      (count, role) =>
        count +
        Math.max(
          0,
          (role.dbRole?.countNeeded || 0) -
            role.joinRequests.filter((request) => request.isAccepted).length,
        ),
      0,
    ),
  );

const isPostingExpired = (posting: ActivePosting) => {
  if (typeof posting.minutesUntilExpiration === "number") {
    return posting.minutesUntilExpiration <= 0;
  }

  const expiresAt = new Date(posting.expiresAt);
  if (Number.isNaN(expiresAt.getTime())) {
    return false;
  }

  return expiresAt.getTime() <= Date.now();
};

const fetchActivePostings = async (): Promise<ActivePostingsResponse> => {
  try {
    return await httpGet("lfg/active-postings");
  } catch (_err) {
    return {
      success: false,
      count: 0,
      realm: 0,
      postings: [],
    };
  }
};

function Map() {
  const { quests, refetchQuests, isFetching, isFetched } = useGetQuests();
  const { setEntityInfluences, getInfluence, refetchEntityInfluences } =
    useEntityInfluences();
  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const { showPicker, setIconVersion } = useIconVersion();
  const { inventoryItems } = usePlayerInventory();
  const { data: activePostings } = useQuery({
    queryKey: ["lfg-active-postings"],
    queryFn: fetchActivePostings,
    enabled: !!playerInfo,
    refetchInterval: 30000,
    staleTime: 15000,
  });

  // Fetch entity influences data when component loads
  useEffect(() => {
    refetchEntityInfluences();
  }, []);

  const [showRealmOverview, setShowRealmOverview] = useState(false);
  const [customRightSide, setCustomRightSide] = useState<string>("");
  const [showAreaRegions, setShowAreaRegions] = useLocalStorage(
    "showAreaRegions",
    true,
  );
  const [showAreaLabels, setShowAreaLabels] = useLocalStorage(
    "showAreaLabels",
    false,
  );
  const [onlyShowMyQuests, setOnlyShowMyQuests] = useState(false);
  const [showQuestsPanel, setShowQuestsPanel] = useState(true);
  const [parentSizes, setParentSizes] = useState(0);
  const [overrideMapZone, setOverrideMapZone] = useState<MapZone | undefined>(
    undefined,
  );
  const [echoesOfZone, setEchoesOfZone] = useState<ZoneEchoMob[]>([]);
  const [lootRecommendations, setLootRecommendations] = useState<
    LootRecommendation[]
  >([]);
  const [lootRecommendationsMapMarkers, setLootRecommendationsMapMarkers] =
    useState<MapMarker[]>([]);
  const [sharedLocationMarker, setSharedLocationMarker] =
    useState<MapMarker | null>(null);
  const [focusedMarkerId, setFocusedMarkerId] = useState<string | null>(null);

  const allZones: MapZone[] = zoneData;

  // When the player changes zone, clear manual overrides unless this map was
  // opened from a shared chat location.
  useEffect(() => {
    if (sharedLocationMarker) return;
    setOverrideMapZone(undefined);
  }, [playerInfo?.zoneId, sharedLocationMarker]);

  const currentMap = useMemo(() => {
    if (overrideMapZone) {
      return overrideMapZone;
    }
    return allZones.find((a) => a.ZoneID === playerInfo?.zoneId);
  }, [overrideMapZone, playerInfo?.zoneId]);

  const showingFrontiers =
    currentMap?.ZoneName === "Overview" && currentMap?.ZoneType === "frontiers";

  // Use websocket hook
  const { stateMarkers } = useMapWebsocket(
    setEntityInfluences,
    refetchQuests,
    setPlayerInfo,
  );

  // Use zone data hook
  const { realmXZones, playerZones, connectedZones, zoneExploreProgress } =
    useZoneData({
      allZones,
      currentMap,
      playerInfo,
    });

  // Use quest logic hoo k
  const {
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
  } = useQuestLogic({
    quests,
    onlyShowMyQuests,
    playerInfo,
    realmXZones,
    setOverrideMapZone,
  });

  // Use pan/zoom hook
  const {
    mapTransform,
    setMapTransform,
    isDragging,
    dragDistance,
    handleMouseDown,
    handleMouseMove,
    handleMouseUp,
    handleMouseLeave,
    handleWheel,
    centerOverviewOnPlayer,
    defaultTransform,
  } = useMapPanZoom({
    showRealmOverview,
    showingFrontiers,
    playerInfo,
    stateMarkers,
    allZones,
  });

  useEffect(() => {
    const applySharedLocation = (payload?: SharedLocationPayload | null) => {
      const location =
        normalizeSharedLocationPayload(payload) ?? readSharedLocationPayload();
      if (!location) return;
      const zone = allZones.find((item) => item.ZoneID === location.zoneId);
      if (!zone) {
        console.warn(
          "[Map] Shared location ignored for unknown zone",
          location,
        );
        return;
      }

      const marker: MapMarker = {
        id:
          location.id ||
          `shared-location-${location.zoneId}-${location.x}-${location.y}`,
        name: location.zoneName || "Shared Location",
        type: MapMarkerType.SharedLocation,
        x: location.x,
        y: location.y,
        z: location.z,
        zoneId: location.zoneId,
      };

      setSharedLocationMarker(marker);
      setSelectedMarker(marker);
      setFocusedMarkerId(marker.id);
      setOverrideMapZone(zone);
      setShowRealmOverview(false);
      setMapTransform(defaultTransform);
    };

    applySharedLocation();

    const onExtraData = (event: Event) => {
      const customEvent = event as CustomEvent;
      applySharedLocation(customEvent.detail?.sharedLocation);
    };

    window.addEventListener("btui-window-extra-data", onExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", onExtraData);
  }, [allZones, defaultTransform, setMapTransform]);

  useEffect(() => {
    setParentSizes((a) => a + 1);
  }, [showQuestsPanel]);

  const windowSize = useMemo(() => {
    if (showQuestsPanel) {
      return FULL_SIZE;
    } else {
      return ONLY_MAP_SIZE;
    }
  }, [showQuestsPanel]);

  const onWebsocketMessage = (_message: any) => {};

  const renderLoadingState = () => (
    <div className="flex h-[560px] w-full items-center justify-center ysabeau text-xl text-[#f4e5b1]">
      Loading map...
    </div>
  );

  useEffect(() => {
    if (customRightSide === "echoes") {
      getEchoesOfZone(playerInfo?.zoneId || 0).then((data) => {
        setEchoesOfZone(data.items);
      });
    }
    if (customRightSide === "loot") {
      getLootRecommendations(playerInfo?.zoneId || 0).then((data) => {
        setLootRecommendations(data.items);

        let markers = [];
        for (let item of data.items) {
          let marker: MapMarker = {
            id: `loot_recommendation_${item.mobName}`,
            name: item.mobName,
            type: MapMarkerType.LootRecommendation,
            x: item.x,
            y: item.y,
            metadata: {
              item: item.item,
            },
          };
          markers.push(marker);
        }
        setLootRecommendationsMapMarkers(markers);
      });
    }
  }, [customRightSide]);

  const [allmapobjects] = useLocalStorage("allmapobjects", null);

  const { mapMarkersToDraw, markerBrowserMarkers } = useMapMarkers({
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
  });

  const visibleMapMarkers = useMemo(
    () =>
      sharedLocationMarker
        ? [...mapMarkersToDraw, sharedLocationMarker]
        : mapMarkersToDraw,
    [mapMarkersToDraw, sharedLocationMarker],
  );

  const activeGroupsNeedingPlayers = useMemo(() => {
    const playerLevel = playerInfo?.level ?? 0;

    if (playerLevel <= 0) {
      return [];
    }

    return (activePostings?.postings || [])
      .filter((posting) => {
        if (posting.isFull || isPostingExpired(posting)) {
          return false;
        }

        if (getOpenSlotCount(posting) <= 0) {
          return false;
        }

        return (
          playerLevel >= posting.minLevel && playerLevel <= posting.maxLevel
        );
      })
      .sort((a, b) => getAcceptedGroupSize(b) - getAcceptedGroupSize(a))
      .slice(0, 5);
  }, [activePostings, playerInfo?.level]);

  const onSelectMap = (map: MapZone) => {
    setSharedLocationMarker(null);
    setFocusedMarkerId(null);
    setSelectedMarker(undefined);
    setOverrideMapZone(map);
    setShowRealmOverview(false);
    setMapTransform(defaultTransform);
  };

  const onSelectMarker = (marker: MapMarker) => {
    if (marker.questId) {
      setSelectedQuestId(marker.questId);
    } else {
      setSelectedMarker(marker);
    }
  };

  const onFocusMarker = (marker: MapMarker) => {
    setFocusedMarkerId(marker.id);
    if (marker.zoneId != null) {
      const markerZone = allZones.find((zone) => zone.ZoneID === marker.zoneId);
      if (markerZone) {
        setOverrideMapZone(markerZone);
        setShowRealmOverview(false);
        setMapTransform(defaultTransform);
      }
    }

    setSelectedMarker(marker);
  };

  const setSelectedMarkerAndFocus = (marker: MapMarker | undefined) => {
    setSelectedMarker(marker);
    if (!marker) {
      setFocusedMarkerId(null);
    }
  };

  useEffect(() => {
    requestDynamicMapUpdate(true);
  }, []);

  // Use effect to track component mount state
  const [isMapMounted, setIsMapMounted] = useState(true);

  // Effect to set mounted state to false when component unmounts
  useEffect(() => {
    return () => {
      setIsMapMounted(false);
    };
  }, []);

  // Only run the interval when the map is mounted
  useInterval(
    () => {
      if (isMapMounted) {
        requestDynamicMapUpdate();
      }
    },
    isMapMounted ? 5000 : null,
  );

  return (
    <BTUIWindow
      parentSizes={parentSizes}
      width={windowSize.Width}
      height={windowSize.Height}
      type={WindowType.Journal}
      onWebsocketMessage={onWebsocketMessage}
      containerClassName={`bg_152p`}
      style={{
        width: `${windowSize.Width}px`,
        height: `${windowSize.Height}px`,
      }}
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <div id="mainBTUI">
        {/* Right border overlay — bg_152pn.jpg is 1000×657 (full window size),
            but when quests are hidden the window is only 610px wide so the CSS
            cover background clips the right border off.  This overlay pins the
            rightmost 20px of the image to the container's right edge. */}
        <div
          style={{
            position: "absolute",
            top: 0,
            right: 0,
            bottom: 0,
            width: "20px",
            backgroundImage: "url(/client/bg_152pn.jpg)",
            backgroundPosition: "right top",
            backgroundSize: `${FULL_SIZE.Width}px ${FULL_SIZE.Height}px`,
            backgroundRepeat: "no-repeat",
            pointerEvents: "none",
            zIndex: 50,
          }}
        />
        <div
          className={`pl-[15px] pr-[15px]  select-none pt-[15px] select-none  overflow-hidden  text-white text-base flex flex-col justify-start items-start gap-4`}
        >
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>

          <div className="flex justify-start items-start gap-2 w-full ysabeau">
            <div className="relative border border-black border-opacity-50 rounded-md">
              <Suspense fallback={null}>
                <MapControls
                  showingFrontiers={showingFrontiers}
                  showRealmOverview={showRealmOverview}
                  playerInfo={playerInfo}
                  currentMap={currentMap}
                  showQuestsPanel={showQuestsPanel}
                  setShowQuestsPanel={setShowQuestsPanel}
                  showAreaRegions={showAreaRegions}
                  setShowAreaRegions={setShowAreaRegions}
                  showAreaLabels={showAreaLabels}
                  setShowAreaLabels={setShowAreaLabels}
                  setShowRealmOverview={setShowRealmOverview}
                  setOverrideMapZone={setOverrideMapZone}
                  onSelectMap={onSelectMap}
                  playerZones={playerZones}
                  centerOverviewOnPlayer={centerOverviewOnPlayer}
                />
              </Suspense>
              <div className="relative">
                {showQuestsPanel &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !selectedMarker && (
                    <button
                      onClick={() =>
                        setCustomRightSide(
                          customRightSide === "markers" ? "" : "markers",
                        )
                      }
                      className={`absolute right-[8px] top-[8px] z-[3000] flex h-[38px] w-[38px] items-center justify-center border bg-black/80 shadow-[0_0_0_1px_rgba(0,0,0,0.85),0_2px_8px_rgba(0,0,0,0.8)] transition-colors hover:bg-neutral-900 ${
                        customRightSide === "markers"
                          ? "border-neutral-400 bg-neutral-800"
                          : "border-neutral-700"
                      }`}
                      title={
                        customRightSide === "markers"
                          ? "Hide markers"
                          : "Show markers"
                      }
                    >
                      <img
                        src="/client/ui/map-markers-icon.png"
                        alt=""
                        className="h-[30px] w-[30px]"
                        draggable={false}
                      />
                    </button>
                  )}
                {!playerInfo ? (
                  "Awaiting Player Info"
                ) : (
                  <Suspense fallback={renderLoadingState()}>
                    <MapRenderer
                      showRealmOverview={showRealmOverview}
                      showingFrontiers={showingFrontiers}
                      playerInfo={playerInfo}
                      currentMap={currentMap}
                      allZones={allZones}
                      mapMarkersToDraw={visibleMapMarkers}
                      mapTransform={mapTransform}
                      isDragging={isDragging}
                      onSelectMap={onSelectMap}
                      onSelectMarker={onSelectMarker}
                      dragDistance={dragDistance}
                      handleMouseDown={handleMouseDown}
                      handleMouseMove={handleMouseMove}
                      handleMouseUp={handleMouseUp}
                      handleMouseLeave={handleMouseLeave}
                      handleWheel={handleWheel}
                      setMapTransform={setMapTransform}
                      showAreaRegions={showAreaRegions}
                      showAreaLabels={showAreaLabels}
                      quests={quests}
                      selectedQuest={selectedQuest}
                      questMapMarkers={questMapMarkers}
                      focusedMarkerId={focusedMarkerId}
                      connectedZones={connectedZones}
                    />
                  </Suspense>
                )}
              </div>
            </div>
            {showQuestsPanel &&
              (!selectedQuestId || selectedQuestId <= 0) &&
              !customRightSide &&
              !selectedMarker && (
                <div className="flex w-[420px] flex-col">
                  <Suspense fallback={null}>
                    <QuestPanel
                      questCategories={questCategories}
                      selectedQuestId={selectedQuestId}
                      onlyShowMyQuests={onlyShowMyQuests}
                      setOnlyShowMyQuests={setOnlyShowMyQuests}
                      onSelectQuest={onSelectQuest}
                      isFetching={isFetching}
                      isFetched={isFetched}
                      refetchQuests={refetchQuests}
                      playerInfo={playerInfo}
                      activeGroupsNeedingPlayers={activeGroupsNeedingPlayers}
                      zoneExploreProgress={zoneExploreProgress}
                    />
                  </Suspense>
                </div>
              )}
            {showQuestsPanel &&
              selectedQuestId >= 0 &&
              selectedQuest &&
              !selectedMarker &&
              selectedQuest && (
                <div className="w-[420px] border border border-black border-opacity-50 rounded-md mt-[35pfx] overflow-hidden flex flex-col justify-start items-start">
                  <Suspense fallback={null}>
                    <QuestDetailView
                      selectedQuest={selectedQuest}
                      refetchQuests={refetchQuests}
                      onClickBack={handleQuestBack}
                      inventoryItems={inventoryItems}
                      questMapMarkers={questMapMarkers}
                      onSelectQuest={onSelectQuest}
                      playerInfo={playerInfo}
                      allZones={allZones}
                      allQuests={quests || []}
                      setOverrideMapZone={setOverrideMapZone}
                    />
                  </Suspense>
                </div>
              )}
            {showQuestsPanel && (selectedMarker || customRightSide) && (
              <Suspense fallback={null}>
                <RightSidePanel
                  customRightSide={customRightSide}
                  selectedMarker={selectedMarker}
                  echoesOfZone={echoesOfZone}
                  lootRecommendations={lootRecommendations}
                  playerInfo={playerInfo}
                  mapMarkers={
                    sharedLocationMarker
                      ? [...markerBrowserMarkers, sharedLocationMarker]
                      : markerBrowserMarkers
                  }
                  allZones={allZones}
                  getInfluence={getInfluence}
                  onFocusMarker={onFocusMarker}
                  setCustomRightSide={setCustomRightSide}
                  setSelectedMarker={setSelectedMarkerAndFocus}
                />
              </Suspense>
            )}
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Map;
