import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import zoneData from "../../data/zone_data.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { useQuery } from "@tanstack/react-query";
import BTUIWindow from "../components/BTUIWindow";
import { Suspense, lazy, useEffect, useMemo, useRef, useState } from "react";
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
import { signalRService } from "../../services/signalRService";
import type { ActivePosting, ActivePostingsResponse } from "../lfg";
import {
  MAP_MARKER_VISIBILITY_STORAGE_KEY,
  MarkerVisibilitySettings,
  readMarkerVisibilitySettings,
  configurableMarkerTypes,
} from "./markerSettings";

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

interface PersistedMapView {
  showRealmOverview?: boolean;
  showQuestsPanel?: boolean;
  overrideZoneId?: number;
  selectedMarkerId?: string;
  focusedMarkerId?: string;
  mapTransform?: { x: number; y: number; scale: number };
}

interface MapPingContextMenu {
  left: number;
  top: number;
  zoneId: number;
  x: number;
  y: number;
  z?: number;
}

const MAP_VIEW_STORAGE_KEY = "btui-map-last-view";

const readPersistedMapView = (): PersistedMapView => {
  try {
    const raw = localStorage.getItem(MAP_VIEW_STORAGE_KEY);
    if (!raw) return {};
    const parsed = JSON.parse(raw) as PersistedMapView;
    return parsed && typeof parsed === "object" ? parsed : {};
  } catch {
    return {};
  }
};

const writePersistedMapView = (view: PersistedMapView): void => {
  try {
    localStorage.setItem(MAP_VIEW_STORAGE_KEY, JSON.stringify(view));
  } catch {
    // Best-effort UI preference only.
  }
};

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
  const persistedMapView = useMemo(readPersistedMapView, []);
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

  const [showRealmOverview, setShowRealmOverview] = useState(
    persistedMapView.showRealmOverview ?? false,
  );
  const [customRightSide, setCustomRightSide] = useState<string>("");
  const [markerSearch, setMarkerSearch] = useState("");
  useEffect(() => {
    if (customRightSide !== "markers") setMarkerSearch("");
  }, [customRightSide]);
  const [hoveredFogArea, setHoveredFogArea] = useState<{
    name: string;
    composition: {
      total: number;
      dominantLabel: string;
      dominantColor: string;
      segments: { label: string; percent: number; color: string }[];
    } | null;
  } | null>(null);
  useEffect(() => {
    const handler = (e: Event) => {
      setHoveredFogArea((e as CustomEvent).detail ?? null);
    };
    window.addEventListener("fog-area-hover", handler);
    return () => window.removeEventListener("fog-area-hover", handler);
  }, []);
  const [showAreaRegions, setShowAreaRegions] = useLocalStorage(
    "showAreaRegions",
    true,
  );
  const [showAreaLabels, setShowAreaLabels] = useLocalStorage(
    "showAreaLabels",
    false,
  );
  const [markerVisibility, setMarkerVisibility] =
    useLocalStorage<MarkerVisibilitySettings>(
      MAP_MARKER_VISIBILITY_STORAGE_KEY,
      readMarkerVisibilitySettings(),
    );
  const [onlyShowMyQuests, setOnlyShowMyQuests] = useLocalStorage(
    "btui-map-only-show-my-quests",
    false,
  );
  const [showMonsterThreat, setShowMonsterThreat] = useLocalStorage(
    "btui-map-show-monster-threat",
    true,
  );
  const [showQuestsPanel, setShowQuestsPanel] = useState(
    persistedMapView.showQuestsPanel ?? true,
  );
  const [parentSizes, setParentSizes] = useState(0);
  const allZones: MapZone[] = zoneData;
  const [overrideMapZone, setOverrideMapZone] = useState<MapZone | undefined>(
    () =>
      persistedMapView.overrideZoneId == null
        ? undefined
        : allZones.find(
            (zone) => zone.ZoneID === persistedMapView.overrideZoneId,
          ),
  );
  const [echoesOfZone, setEchoesOfZone] = useState<ZoneEchoMob[]>([]);
  const [lootRecommendations, setLootRecommendations] = useState<
    LootRecommendation[]
  >([]);
  const [lootRecommendationsMapMarkers, setLootRecommendationsMapMarkers] =
    useState<MapMarker[]>([]);
  const [sharedLocationMarker, setSharedLocationMarker] =
    useState<MapMarker | null>(null);
  const [focusedMarkerId, setFocusedMarkerId] = useState<string | null>(
    persistedMapView.focusedMarkerId ??
      persistedMapView.selectedMarkerId ??
      null,
  );
  const [hasRestoredPersistedMarker, setHasRestoredPersistedMarker] = useState(
    !persistedMapView.selectedMarkerId,
  );
  const [mapPingContextMenu, setMapPingContextMenu] =
    useState<MapPingContextMenu | null>(null);

  // When the player changes zone, clear manual overrides unless this map was
  // opened from a shared chat location.
  useEffect(() => {
    if (sharedLocationMarker) return;
    if (persistedMapView.overrideZoneId != null) return;
    setOverrideMapZone(undefined);
  }, [
    persistedMapView.overrideZoneId,
    playerInfo?.zoneId,
    sharedLocationMarker,
  ]);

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
    showAllQuests,
    setShowAllQuests,
  } = useQuestLogic({
    quests,
    onlyShowMyQuests,
    playerInfo,
    realmXZones,
    setOverrideMapZone,
  });

  // Use pan/zoom hook
  const innerTransformRef = useRef<HTMLDivElement>(null);
  const {
    mapTransform,
    setMapTransform,
    animateMapTo,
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
    initialTransform: persistedMapView.mapTransform,
    dragElementRef: innerTransformRef,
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
    <div className="flex h-[560px] w-full items-center justify-center ysabeau text-xl text-btgold">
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

  // On the realm overview / frontiers map, only show Towns and Keeps to keep
  // rendering fast. The user's personal settings are preserved in `markerVisibility`
  // and restore automatically when they select a zone.
  const effectiveMarkerVisibility = useMemo<MarkerVisibilitySettings>(() => {
    if (!showRealmOverview && !showingFrontiers) return markerVisibility;
    const overviewOnly: MarkerVisibilitySettings = {};
    for (const type of configurableMarkerTypes) {
      overviewOnly[type] =
        type === MapMarkerType.Town || type === MapMarkerType.Keep;
    }
    return overviewOnly;
  }, [showRealmOverview, showingFrontiers, markerVisibility]);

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
    markerVisibility: effectiveMarkerVisibility,
    playerLevel: playerInfo?.level,
  });

  const visibleMapMarkers = useMemo(
    () =>
      sharedLocationMarker
        ? [...mapMarkersToDraw, sharedLocationMarker]
        : mapMarkersToDraw,
    [mapMarkersToDraw, sharedLocationMarker],
  );

  const searchFilteredMapMarkers = useMemo(() => {
    const query = markerSearch.trim().toLowerCase();
    if (!query || customRightSide !== "markers") return visibleMapMarkers;
    return visibleMapMarkers.filter(
      (m) =>
        m.type === MapMarkerType.MainPlayer ||
        m.type === MapMarkerType.GroupMember ||
        m.name.toLowerCase().includes(query) ||
        m.type.toLowerCase().includes(query),
    );
  }, [visibleMapMarkers, markerSearch, customRightSide]);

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

  useEffect(() => {
    if (hasRestoredPersistedMarker) {
      return;
    }

    if (selectedMarker || !persistedMapView.selectedMarkerId) {
      setHasRestoredPersistedMarker(true);
      return;
    }
    const marker = visibleMapMarkers.find(
      (marker) => marker.id === persistedMapView.selectedMarkerId,
    );
    if (marker) {
      setSelectedMarker(marker);
      setFocusedMarkerId(marker.id);
      setHasRestoredPersistedMarker(true);
      return;
    }

    if (visibleMapMarkers.length > 0) {
      setHasRestoredPersistedMarker(true);
    }
  }, [
    persistedMapView.selectedMarkerId,
    selectedMarker,
    setSelectedMarker,
    visibleMapMarkers,
    hasRestoredPersistedMarker,
  ]);

  useEffect(() => {
    if (!hasRestoredPersistedMarker) return;

    writePersistedMapView({
      showRealmOverview,
      showQuestsPanel,
      overrideZoneId: overrideMapZone?.ZoneID,
      selectedMarkerId: selectedMarker?.id,
      focusedMarkerId: focusedMarkerId ?? undefined,
      mapTransform,
    });
  }, [
    focusedMarkerId,
    hasRestoredPersistedMarker,
    mapTransform,
    overrideMapZone?.ZoneID,
    selectedMarker?.id,
    showRealmOverview,
    showQuestsPanel,
  ]);

  const onSelectMap = (map: MapZone) => {
    setSharedLocationMarker(null);
    setFocusedMarkerId(null);
    setSelectedMarker(undefined);
    setOverrideMapZone(map);
    setShowRealmOverview(false);
    setMapTransform(defaultTransform);
  };

  const onSelectMarker = (marker: MapMarker) => {
    setCustomRightSide("");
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

    setCustomRightSide("");
    setSelectedMarker(marker);
  };

  const setSelectedMarkerAndFocus = (marker: MapMarker | undefined) => {
    setSelectedMarker(marker);
    if (!marker) {
      setFocusedMarkerId(null);
    }
  };

  const showMapPingContextMenu = (ping: {
    zoneId: number;
    x: number;
    y: number;
    z?: number;
    clientX?: number;
    clientY?: number;
    menuX?: number;
    menuY?: number;
  }) => {
    const menuWidth = 176;
    const menuHeight = 42;
    const left = Math.max(8, Math.min(ping.menuX ?? 120, 588 - menuWidth - 8));
    const top = Math.max(8, Math.min(ping.menuY ?? 120, 588 - menuHeight - 8));

    setMapPingContextMenu({
      left,
      top,
      zoneId: ping.zoneId,
      x: ping.x,
      y: ping.y,
      z: ping.z,
    });
  };

  const sendMapPingToGroup = async () => {
    if (!mapPingContextMenu) return;
    const ping = mapPingContextMenu;
    setMapPingContextMenu(null);
    await signalRService.sendMapPing({
      zoneId: ping.zoneId,
      x: ping.x,
      y: ping.y,
      z: ping.z,
    });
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
            backgroundImage: "url(/client/bg_152pn.webp)",
            backgroundPosition: "right top",
            backgroundSize: `${FULL_SIZE.Width}px ${FULL_SIZE.Height}px`,
            backgroundRepeat: "no-repeat",
            pointerEvents: "none",
            zIndex: 50,
          }}
        />
        <div
          className={`pl-[20px] pr-[20px]  select-none pt-[16px] select-none  overflow-hidden  text-white text-base flex flex-col justify-start items-start gap-4`}
          onClick={() => setMapPingContextMenu(null)}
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
            <div className="relative border border-[#4a4540]/45">
              <Suspense fallback={null}>
                <MapControls
                  showingFrontiers={showingFrontiers}
                  showRealmOverview={showRealmOverview}
                  playerInfo={playerInfo}
                  currentMap={currentMap}
                  showQuestsPanel={showQuestsPanel}
                  setShowQuestsPanel={setShowQuestsPanel}
                  onlyShowMyQuests={onlyShowMyQuests}
                  setOnlyShowMyQuests={setOnlyShowMyQuests}
                  showMonsterThreat={showMonsterThreat as boolean}
                  setShowMonsterThreat={setShowMonsterThreat}
                  showAreaRegions={showAreaRegions}
                  setShowAreaRegions={setShowAreaRegions}
                  showAreaLabels={showAreaLabels}
                  setShowAreaLabels={setShowAreaLabels}
                  setShowRealmOverview={setShowRealmOverview}
                  setOverrideMapZone={setOverrideMapZone}
                  onSelectMap={onSelectMap}
                  playerZones={playerZones}
                  centerOverviewOnPlayer={centerOverviewOnPlayer}
                  markerVisibility={markerVisibility}
                  setMarkerVisibility={setMarkerVisibility}
                />
              </Suspense>
              <div
                className="relative"
                onContextMenu={(e) => e.stopPropagation()}
              >
                {showQuestsPanel &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !selectedMarker && (
                    <button
                      onClick={() =>
                        setCustomRightSide(
                          customRightSide === "markers" ? "" : "markers",
                        )
                      }
                      className={`absolute right-[8px] top-[8px] z-[9999] flex h-[38px] w-[38px] items-center justify-center border bg-black/80 shadow-[0_0_0_1px_rgba(0,0,0,0.85),0_2px_8px_rgba(0,0,0,0.8)] transition-colors hover:bg-neutral-900 ${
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
                        src="/client/ui/map-markers-icon.webp"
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
                      mapMarkersToDraw={searchFilteredMapMarkers}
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
                      animateMapTo={animateMapTo}
                      innerTransformRef={innerTransformRef}
                      showAreaRegions={showAreaRegions}
                      showAreaLabels={showAreaLabels}
                      quests={quests}
                      selectedQuest={selectedQuest}
                      questMapMarkers={questMapMarkers}
                      focusedMarkerId={focusedMarkerId}
                      connectedZones={connectedZones}
                      onPingToGroup={showMapPingContextMenu}
                    />
                  </Suspense>
                )}
                {mapPingContextMenu && (
                  <div
                    className="absolute z-[99999] w-fit overflow-hidden"
                    style={{
                      left: mapPingContextMenu.left,
                      top: mapPingContextMenu.top,
                      background: "rgba(10,10,10,0.96)",
                      border: "1px solid rgba(76,72,68,0.72)",
                      boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
                    }}
                    onClick={(event) => event.stopPropagation()}
                    onContextMenu={(event) => event.preventDefault()}
                  >
                    <button
                      className="flex h-[26px] w-full items-center gap-2 px-3 text-left text-[13px] text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white whitespace-nowrap"
                      onClick={() => void sendMapPingToGroup()}
                    >
                      <img
                        src="/client/maps/objects/map_ping_marker_96.webp"
                        alt=""
                        className="h-[16px] w-[16px] object-contain"
                        draggable={false}
                      />
                      Ping to Group
                    </button>
                  </div>
                )}
              </div>
            </div>
            {showQuestsPanel && (
              <div className="relative w-[372px]">
                {(!selectedQuestId || selectedQuestId <= 0) &&
                  !customRightSide &&
                  !selectedMarker && (
                    <div className="flex flex-col">
                      <Suspense fallback={null}>
                        <QuestPanel
                          questCategories={questCategories}
                          selectedQuestId={selectedQuestId}
                          onSelectQuest={onSelectQuest}
                          isFetching={isFetching}
                          isFetched={isFetched}
                          refetchQuests={refetchQuests}
                          playerInfo={playerInfo}
                          activeGroupsNeedingPlayers={
                            activeGroupsNeedingPlayers
                          }
                          zoneExploreProgress={zoneExploreProgress}
                          showAllQuests={showAllQuests}
                          setShowAllQuests={setShowAllQuests}
                        />
                      </Suspense>
                    </div>
                  )}
                {selectedQuestId >= 0 &&
                  selectedQuest &&
                  !selectedMarker &&
                  !customRightSide && (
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
                  )}
                {(selectedMarker || customRightSide) && (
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
                      markerSearch={markerSearch}
                      onMarkerSearchChange={setMarkerSearch}
                    />
                  </Suspense>
                )}
                {hoveredFogArea && showMonsterThreat && (
                  <div className="pointer-events-none absolute top-0 left-0 right-0 z-[9999] border-b border-[#4a4540]/45 bg-black px-3 py-2">
                    <div className="ysabeauBold truncate text-sm leading-tight text-btgold mb-1.5">
                      {hoveredFogArea.name}
                    </div>
                    {hoveredFogArea.composition && (
                      <>
                        <div className="mb-1 text-[10px] uppercase tracking-widest text-neutral-500">
                          Monster Threat
                        </div>
                        <div
                          className="mb-1 border border-[#4a4540]/30 overflow-hidden"
                          style={{ height: 8, display: "flex" }}
                        >
                          {hoveredFogArea.composition.total > 0 ? (
                            hoveredFogArea.composition.segments
                              .filter((s) => s.percent > 0)
                              .map((s) => (
                                <div
                                  key={s.label}
                                  style={{
                                    width: `${s.percent}%`,
                                    background: s.color,
                                  }}
                                />
                              ))
                          ) : (
                            <div className="w-full bg-neutral-800" />
                          )}
                        </div>
                        <div
                          className="text-xs font-semibold"
                          style={{
                            color: hoveredFogArea.composition.dominantColor,
                          }}
                        >
                          {hoveredFogArea.composition.dominantLabel}
                        </div>
                      </>
                    )}
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Map;
