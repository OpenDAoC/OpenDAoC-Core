import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import zoneData from "../../data/zone_data.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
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

const MapRenderer = lazy(() => import("./MapRenderer"));
const QuestPanel = lazy(() => import("./QuestPanel"));
const MapControls = lazy(() => import("./MapControls"));
const QuestDetailView = lazy(() => import("./QuestDetailView"));
const RightSidePanel = lazy(() => import("./RightSidePanel"));

function Map() {
  console.log("[Map] Render");
  const { quests, refetchQuests, isFetching, isFetched } = useGetQuests();
  const { setEntityInfluences, getInfluence, refetchEntityInfluences } =
    useEntityInfluences();
  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const { showPicker, setIconVersion } = useIconVersion();
  const { inventoryItems } = usePlayerInventory();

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

  const allZones: MapZone[] = zoneData;

  // When the player changes zone, clear any manual override so the map always
  // follows the player — including when they teleport into an enemy realm zone.
  useEffect(() => {
    setOverrideMapZone(undefined);
  }, [playerInfo?.zoneId]);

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

  const { mapMarkersToDraw } = useMapMarkers({
    quests,
    visibleQuests,
    currentMap,
    selectedQuestId,
    stateMarkers,
    showRealmOverview,
    showingFrontiers,
    allmapobjects,
    lootRecommendationsMapMarkers,
  });

  const onSelectMap = (map: MapZone) => {
    console.log("[Map] Selected map", map);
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

          <Suspense fallback={renderLoadingState()}>
            <div className="flex justify-start items-start gap-2 w-full ysabeau">
              <div className="border border-black border-opacity-50 rounded-md">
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
                {!playerInfo ? (
                  "Awaiting Player Info"
                ) : (
                  <MapRenderer
                    showRealmOverview={showRealmOverview}
                    showingFrontiers={showingFrontiers}
                    playerInfo={playerInfo}
                    currentMap={currentMap}
                    allZones={allZones}
                    mapMarkersToDraw={mapMarkersToDraw}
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
                    connectedZones={connectedZones}
                  />
                )}
              </div>
              {showQuestsPanel &&
                (!selectedQuestId || selectedQuestId <= 0) &&
                !customRightSide &&
                !selectedMarker && (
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
                    zoneExploreProgress={zoneExploreProgress}
                  />
                )}
              {showQuestsPanel &&
                selectedQuestId >= 0 &&
                selectedQuest &&
                !selectedMarker &&
                selectedQuest && (
                  <div className="w-[420px] border border border-black border-opacity-50 rounded-md mt-[35pfx] overflow-hidden flex flex-col justify-start items-start">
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
                  </div>
                )}
              {showQuestsPanel && (selectedMarker || customRightSide) && (
                <RightSidePanel
                  customRightSide={customRightSide}
                  selectedMarker={selectedMarker}
                  echoesOfZone={echoesOfZone}
                  lootRecommendations={lootRecommendations}
                  playerInfo={playerInfo}
                  getInfluence={getInfluence}
                  setCustomRightSide={setCustomRightSide}
                  setSelectedMarker={setSelectedMarker}
                />
              )}
            </div>
          </Suspense>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Map;
