import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import zoneData from "../../data/zone_data.json";
import regionData from "../../data/region_data.json";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow, { useBTUIWindowLayout } from "../components/BTUIWindow";
import {
  Suspense,
  lazy,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { useGetQuests } from "../../hooks/useGetQuests";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { WindowType } from "../../util";
import { readWindowExtraData } from "../windowExtraData";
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
  NamedTomeStatus,
  TomeRedeemerInfo,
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
import { getNpcLocationKey, useMapMarkers } from "./useMapMarkers";
import { useQuestLogic } from "./useQuestLogic";
import { useZoneData } from "./useZoneData";
import { signalRService } from "../../services/signalRService";
import {
  MAP_MARKER_VISIBILITY_STORAGE_KEY,
  MarkerVisibilitySettings,
  readMarkerVisibilitySettings,
  configurableMarkerTypes,
} from "./markerSettings";
import { getCachedExplorationPolygons } from "./exploration";
import { buildTownClusters, TownCluster } from "./townClustering";

const MapRenderer = lazy(() => import("./MapRenderer"));
const QuestPanel = lazy(() => import("./QuestPanel"));
const MapControls = lazy(() => import("./MapControls"));
const QuestDetailView = lazy(() => import("./QuestDetailView"));
const RightSidePanel = lazy(() => import("./RightSidePanel"));
const NpcQuestList = lazy(() => import("./NpcQuestList"));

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
  characterName?: string;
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
const LEGACY_MAP_OBJECT_STORAGE_KEY = "allmapobjects";
const BASE_MAP_SIZE = 588;
const MAP_SIZE_PRESETS = [
  { label: "Tiny 200", value: "-388" },
  { label: "Small 300", value: "-288" },
  { label: "Compact 500", value: "-88" },
  { label: "Default 588", value: "0" },
  { label: "Large 700", value: "112" },
  { label: "Huge 820", value: "232" },
] as const;
const SHOW_MAP_SIZE_SELECTOR = false;
const SINGLE_ZONE_TRANSFORM = { x: 0, y: 0, scale: 1 };
const FRONTIERS_OVERVIEW_TRANSFORM = { x: -413, y: 262, scale: 0.176 };

interface MapWindowLayoutRenderProps {
  mapSize: number;
  mapScale: number;
  selectedMapSizePreset: string;
  setUniformResizeDelta: (delta: number) => void | Promise<void>;
}

const MapWindowLayout = ({
  children,
}: {
  children: (props: MapWindowLayoutRenderProps) => ReactNode;
}) => {
  const { setUniformResizeDelta, uniformResizeDelta } = useBTUIWindowLayout();
  const mapSize = BASE_MAP_SIZE + uniformResizeDelta;
  const mapScale = mapSize / BASE_MAP_SIZE;
  const selectedMapSizePreset =
    MAP_SIZE_PRESETS.find(
      (preset) => Number(preset.value) === uniformResizeDelta,
    )?.value ?? "custom";

  return (
    <>
      {children({
        mapSize,
        mapScale,
        selectedMapSizePreset,
        setUniformResizeDelta,
      })}
    </>
  );
};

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
  const parsed = readWindowExtraData();
  if (parsed == null) return null;
  return normalizeSharedLocationPayload(parsed);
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

const getQuestSortLevel = (quest: Quest) =>
  quest.recommendedLevel ?? quest.minLevel ?? 0;

/**
 * Every quest handed out by the NPC a quest marker sits on, hardest first. The
 * clicked quest is always included even when its own marker came from a source
 * that doesn't line up with the NPC's other quest markers.
 */
const getQuestsOfferedAtMarker = (marker: MapMarker, questList: Quest[]) => {
  const locationKey = getNpcLocationKey(marker);

  return questList
    .filter(
      (quest) =>
        quest.id === marker.questId ||
        quest.markers?.some(
          (questMarker) =>
            questMarker.type === MapMarkerType.QuestAccept &&
            getNpcLocationKey(questMarker) === locationKey,
        ),
    )
    .sort((a, b) => getQuestSortLevel(b) - getQuestSortLevel(a));
};

const getTransformForSelectedMap = (map: MapZone) =>
  map.ZoneName === "Overview" && map.ZoneType === "frontiers"
    ? FRONTIERS_OVERVIEW_TRANSFORM
    : SINGLE_ZONE_TRANSFORM;

const getRealmForMap = (
  map: MapZone | undefined,
  fallbackRealm: number | undefined,
): number | undefined => {
  if (!map) {
    return fallbackRealm;
  }

  if (map.Realm > 0) {
    return map.Realm;
  }

  const regionEntry = Object.entries(regionData as Record<string, any>).find(
    ([, region]) =>
      region?.RegionID === map.RegionID ||
      (region?.Zones ?? []).some((zone: any) => zone.ZoneID === map.ZoneID),
  );
  const realm = Number(regionEntry?.[0]);

  return Number.isFinite(realm) && realm > 0 ? realm : fallbackRealm;
};

function Map() {
  const persistedMapView = useMemo(readPersistedMapView, []);
  const { quests, refetchQuests, updateQuestProgress, isFetching, isFetched } =
    useGetQuests();
  const { setEntityInfluences, getInfluence, refetchEntityInfluences } =
    useEntityInfluences();
  const { playerInfo, setPlayerInfo } = usePlayerInfo();
  const { showPicker, setIconVersion } = useIconVersion();
  const { inventoryItems } = usePlayerInventory();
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
    progress?: {
      current: number;
      max: number;
      percent: number;
      missing?: { type: string; name: string }[];
    };
    areaQuestDiscoveredCount?: number;
    areaQuestCount?: number;
    namedMonsterKilledCount?: number;
    namedMonsterCount?: number;
  } | null>(null);
  const [showMissingExploration, setShowMissingExploration] = useState(false);
  const [missingExplorationItems, setMissingExplorationItems] = useState<
    { type: string; name: string; area: string }[]
  >([]);
  const [missingExplorationLoading, setMissingExplorationLoading] =
    useState(false);
  const [namedTomeProgress, setNamedTomeProgress] = useState<{
    current: number;
    max: number;
    missingPolygonIds: string[];
    loading: boolean;
    loadedZoneId?: number;
    status?: NamedTomeStatus["status"];
    tomeName?: string;
    redeemer?: TomeRedeemerInfo | null;
  }>({
    current: 0,
    max: 0,
    missingPolygonIds: [],
    loading: false,
  });
  const [highlightedNamedPolygonIds, setHighlightedNamedPolygonIds] = useState<
    string[]
  >([]);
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
  const [showTownNames, setShowTownNames] = useLocalStorage(
    "btui-map-show-town-names",
    true,
  );
  const [showKeepNames, setShowKeepNames] = useLocalStorage(
    "btui-map-show-keep-names",
    true,
  );
  const [showDungeonNames, setShowDungeonNames] = useLocalStorage(
    "btui-map-show-dungeon-names",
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
  // The quest marker whose NPC offers several quests, so the panel can list
  // them instead of jumping straight into one of them.
  const [npcQuestMarker, setNpcQuestMarker] = useState<MapMarker | null>(null);

  // When the player changes zone, clear manual overrides unless this map was
  // opened from a shared chat location. The first time we learn who's
  // actually logged in, only keep a persisted override if it was left by
  // this same character - otherwise it's a stale zone from a previous
  // login/character and should be discarded so the map syncs to the
  // player's real zone.
  const hasSyncedZoneOnLoginRef = useRef(false);
  useEffect(() => {
    if (sharedLocationMarker) return;
    if (!playerInfo?.isValid) return;

    if (!hasSyncedZoneOnLoginRef.current) {
      hasSyncedZoneOnLoginRef.current = true;
      const persistedCharacterName = persistedMapView.characterName
        ?.trim()
        .toLowerCase();
      const currentCharacterName = playerInfo.name?.trim().toLowerCase();
      if (
        persistedMapView.overrideZoneId != null &&
        persistedCharacterName != null &&
        persistedCharacterName === currentCharacterName
      ) {
        return;
      }
    }

    setOverrideMapZone(undefined);
  }, [
    playerInfo?.isValid,
    playerInfo?.name,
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
  const overviewRealm =
    showRealmOverview && !showingFrontiers
      ? getRealmForMap(currentMap, playerInfo?.realm)
      : undefined;
  const overviewFocusZoneId =
    showRealmOverview && !showingFrontiers
      ? overrideMapZone?.ZoneID
      : undefined;
  const overviewFrontiersOnly =
    showRealmOverview && !showingFrontiers
      ? currentMap?.IsFrontiers === true
      : false;

  // Use websocket hook
  const { stateMarkers } = useMapWebsocket(
    setEntityInfluences,
    refetchQuests,
    updateQuestProgress,
    setPlayerInfo,
  );

  // Use zone data hook
  const { realmXZones, playerZones, connectedZones, zoneExploreProgress } =
    useZoneData({
      allZones,
      currentMap,
      playerInfo,
    });

  const handleShowMissingExploration = async () => {
    if (!currentMap) return;

    setShowMissingExploration(true);
    setMissingExplorationLoading(true);
    try {
      const response = await getCachedExplorationPolygons(currentMap.ZoneID);
      const items = (response?.polygons ?? []).flatMap((polygon) =>
        (polygon.progress?.missing ?? []).map((missing) => ({
          type: missing.type,
          name: missing.name,
          area: polygon.name,
        })),
      );
      setMissingExplorationItems(items);
    } catch (error) {
      console.error("[Map] Failed to load missing exploration", error);
      setMissingExplorationItems([]);
    } finally {
      setMissingExplorationLoading(false);
    }
  };

  const loadNamedTomeProgress = async (
    zoneId: number,
    options?: { highlight?: boolean },
  ) => {
    setNamedTomeProgress((prev) => ({ ...prev, loading: true }));
    try {
      const response = await getCachedExplorationPolygons(zoneId);
      const polygons = response?.polygons ?? [];
      const fallbackCurrent = polygons.reduce(
        (sum, polygon) =>
          sum + (polygon.tooltip?.monsters?.namedDiscoveredCount ?? 0),
        0,
      );
      const fallbackMax = polygons.reduce(
        (sum, polygon) => sum + (polygon.tooltip?.monsters?.namedCount ?? 0),
        0,
      );
      const missingPolygonIds = polygons
        .filter((polygon) =>
          (polygon.progress?.missing ?? []).some(
            (missing) => missing.type === "Named",
          ),
        )
        .map((polygon) => polygon.npcId);
      const tome = response?.tome;

      const nextProgress = {
        current: tome?.current ?? fallbackCurrent,
        max: tome?.max ?? fallbackMax,
        missingPolygonIds,
        loading: false,
        loadedZoneId: zoneId,
        status: tome?.status,
        tomeName: tome?.tomeName,
        redeemer: tome?.redeemer ?? null,
      };

      setNamedTomeProgress(nextProgress);

      if (options?.highlight) {
        setHighlightedNamedPolygonIds(
          tome?.status === "ready" ? [] : missingPolygonIds,
        );
      }

      return nextProgress;
    } catch (error) {
      console.error("[Map] Failed to load named tome progress", error);
      setNamedTomeProgress({
        current: 0,
        max: 0,
        missingPolygonIds: [],
        loading: false,
        loadedZoneId: zoneId,
      });
      if (options?.highlight) {
        setHighlightedNamedPolygonIds([]);
      }
      return null;
    }
  };

  useEffect(() => {
    setHighlightedNamedPolygonIds([]);
    if (!currentMap || currentMap.ZoneName === "Overview") {
      setNamedTomeProgress({
        current: 0,
        max: 0,
        missingPolygonIds: [],
        loading: false,
      });
      return;
    }

    loadNamedTomeProgress(currentMap.ZoneID);
  }, [currentMap?.ZoneID]);

  // Use quest logic hoo k
  const {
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
  } = useMapPanZoom({
    showRealmOverview,
    showingFrontiers,
    playerInfo,
    stateMarkers,
    allZones,
    overviewRealm,
    overviewFocusZoneId,
    overviewFrontiersOnly,
    initialTransform: persistedMapView.mapTransform,
    dragElementRef: innerTransformRef,
  });
  const buildTomeRedeemerMarker = (
    redeemer?: TomeRedeemerInfo | null,
    tomeName?: string,
  ): MapMarker | null => {
    if (!redeemer) return null;

    return {
      id: `tome-redeemer-${namedTomeProgress.loadedZoneId ?? currentMap?.ZoneID ?? redeemer.zoneId}`,
      name: `${redeemer.name} (${tomeName ?? "Zone Tome"})`,
      type: MapMarkerType.SharedLocation,
      x: redeemer.x,
      y: redeemer.y,
      z: redeemer.z,
      zoneId: redeemer.zoneId,
      objectId: redeemer.objectId,
      metadata: {
        zoneName: redeemer.zoneName,
        label: tomeName,
      },
    };
  };

  const focusTomeRedeemer = (progress = namedTomeProgress) => {
    if (progress.status !== "ready" || !progress.redeemer) return false;

    const marker = buildTomeRedeemerMarker(
      progress.redeemer,
      progress.tomeName,
    );
    if (!marker) return false;

    const zone = allZones.find((item) => item.ZoneID === marker.zoneId);
    if (zone) {
      setOverrideMapZone(zone);
    }

    setHighlightedNamedPolygonIds([]);
    setShowRealmOverview(false);
    setSelectedMarker(marker);
    setFocusedMarkerId(marker.id);
    setMapTransform(SINGLE_ZONE_TRANSFORM);
    return true;
  };

  const handleNamedTomeClick = async () => {
    if (!currentMap) return;

    if (focusTomeRedeemer()) return;

    if (
      highlightedNamedPolygonIds.length > 0 &&
      namedTomeProgress.loadedZoneId === currentMap.ZoneID
    ) {
      setHighlightedNamedPolygonIds([]);
      return;
    }

    const loadedProgress = await loadNamedTomeProgress(currentMap.ZoneID, {
      highlight: true,
    });
    if (loadedProgress) {
      focusTomeRedeemer(loadedProgress);
    }
  };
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
      setMapTransform(SINGLE_ZONE_TRANSFORM);
    };

    applySharedLocation();

    const onExtraData = (event: Event) => {
      const customEvent = event as CustomEvent;
      applySharedLocation(customEvent.detail?.sharedLocation);
    };

    window.addEventListener("btui-window-extra-data", onExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", onExtraData);
  }, [allZones, setMapTransform]);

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

  // On the realm overview / frontiers map, only show strategic static markers to keep
  // rendering fast. The user's personal settings are preserved in `markerVisibility`
  // and restore automatically when they select a zone.
  const effectiveMarkerVisibility = useMemo<MarkerVisibilitySettings>(() => {
    if (!showRealmOverview && !showingFrontiers) return markerVisibility;
    const overviewOnly: MarkerVisibilitySettings = {};
    for (const type of configurableMarkerTypes) {
      overviewOnly[type] =
        type === MapMarkerType.Town ||
        type === MapMarkerType.Keep ||
        type === MapMarkerType.RelicTemple;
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
    lootRecommendationsMapMarkers,
    focusedMarkerId,
    markerVisibility: effectiveMarkerVisibility,
    playerLevel: playerInfo?.level,
  });

  const tomeRedeemerMarker = useMemo(
    () =>
      namedTomeProgress.status === "ready"
        ? buildTomeRedeemerMarker(
            namedTomeProgress.redeemer,
            namedTomeProgress.tomeName,
          )
        : null,
    [
      namedTomeProgress.loadedZoneId,
      namedTomeProgress.redeemer,
      namedTomeProgress.status,
      namedTomeProgress.tomeName,
      currentMap?.ZoneID,
    ],
  );

  const visibleMapMarkers = useMemo(() => {
    const extraMarkers = [sharedLocationMarker, tomeRedeemerMarker].filter(
      Boolean,
    ) as MapMarker[];
    return extraMarkers.length > 0
      ? [...mapMarkersToDraw, ...extraMarkers]
      : mapMarkersToDraw;
  }, [mapMarkersToDraw, sharedLocationMarker, tomeRedeemerMarker]);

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

  // Clustering lives here rather than in the map view because the town detail
  // panel lists the same members the map stops drawing. Overview maps show only
  // strategic markers, so there is nothing to gather into a town there.
  const { visibleMarkers: drawableMapMarkers, townClusters } = useMemo(() => {
    if (showRealmOverview || showingFrontiers) {
      return {
        visibleMarkers: searchFilteredMapMarkers,
        townClusters: [] as TownCluster[],
      };
    }

    const { visibleMarkers, clusters } = buildTownClusters(
      searchFilteredMapMarkers,
      currentMap,
      { focusedMarkerId },
    );
    return { visibleMarkers, townClusters: clusters };
  }, [
    searchFilteredMapMarkers,
    currentMap,
    focusedMarkerId,
    showRealmOverview,
    showingFrontiers,
  ]);

  // Everything that belongs to the town currently open in the detail panel.
  const selectedTownMarkers = useMemo(() => {
    if (selectedMarker?.type !== MapMarkerType.Town) return [];
    return (
      townClusters
        .find((cluster) => cluster.town.id === selectedMarker.id)
        ?.members.map((member) => member.marker) ?? []
    );
  }, [selectedMarker, townClusters]);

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
    if (!selectedMarker) {
      return;
    }

    const liveMarker = visibleMapMarkers.find(
      (marker) => marker.id === selectedMarker.id,
    );
    if (!liveMarker || liveMarker === selectedMarker) {
      return;
    }

    setSelectedMarker(liveMarker);
  }, [selectedMarker, setSelectedMarker, visibleMapMarkers]);
  useEffect(() => {
    if (!hasRestoredPersistedMarker) return;

    writePersistedMapView({
      showRealmOverview,
      showQuestsPanel,
      overrideZoneId: overrideMapZone?.ZoneID,
      characterName: playerInfo?.isValid ? playerInfo.name : undefined,
      selectedMarkerId: selectedMarker?.id,
      focusedMarkerId: focusedMarkerId ?? undefined,
      mapTransform,
    });
  }, [
    focusedMarkerId,
    hasRestoredPersistedMarker,
    mapTransform,
    overrideMapZone?.ZoneID,
    playerInfo?.isValid,
    playerInfo?.name,
    selectedMarker?.id,
    showRealmOverview,
    showQuestsPanel,
  ]);

  const onSelectMap = (map: MapZone) => {
    setSharedLocationMarker(null);
    setFocusedMarkerId(null);
    setSelectedMarker(undefined);
    setNpcQuestMarker(null);
    setOverrideMapZone(map);
    setShowRealmOverview(false);
    setMapTransform(getTransformForSelectedMap(map));
  };

  // QuestAccept markers don't get their own detail view. An NPC handing out
  // several quests shows them as a list first - one marker now stands in for
  // all of them - and a lone quest opens its detail straight away.
  const selectQuestFromMarker = (marker: MapMarker): boolean => {
    if (marker.type !== MapMarkerType.QuestAccept) {
      return false;
    }

    const quest = quests?.find((q) => q.id === marker.questId);
    if (!quest) {
      return false;
    }

    setCustomRightSide("");
    setFocusedMarkerId(marker.id);

    if (getQuestsOfferedAtMarker(marker, visibleQuests).length > 1) {
      setNpcQuestMarker(marker);
      setSelectedMarker(undefined);
      setSelectedQuestId(-1);
      return true;
    }

    setNpcQuestMarker(null);
    onSelectQuest(quest);
    return true;
  };

  const onSelectMarker = (marker: MapMarker) => {
    if (selectQuestFromMarker(marker)) {
      return;
    }
    setFocusedMarkerId(marker.id);
    setCustomRightSide("");
    setNpcQuestMarker(null);
    // Align the selected quest with this marker so dismissing the marker
    // doesn't fall back to a previously selected quest's detail view.
    setSelectedQuestId(marker.questId ?? -1);
    setSelectedMarker(marker);
  };

  const onFocusMarker = (marker: MapMarker) => {
    if (selectQuestFromMarker(marker)) {
      return;
    }
    setFocusedMarkerId(marker.id);
    if (marker.zoneId != null) {
      const markerZone = allZones.find((zone) => zone.ZoneID === marker.zoneId);
      if (markerZone) {
        setOverrideMapZone(markerZone);
        setShowRealmOverview(false);
        setMapTransform(SINGLE_ZONE_TRANSFORM);
      }
    }

    setCustomRightSide("");
    setNpcQuestMarker(null);
    setSelectedQuestId(marker.questId ?? -1);
    setSelectedMarker(marker);
  };

  // Clicking empty map drops the current selection, so the right-side panel
  // returns to the quest list without hunting for a close button. Selecting a
  // marker also aligns selectedQuestId with it, which has to be reset here or
  // the quest detail view takes over the panel instead of the list. The zone
  // stays put - a click on the map shouldn't move the view somewhere else.
  const clearMarkerSelection = () => {
    if (!selectedMarker && !focusedMarkerId) return;
    setSelectedMarker(undefined);
    setFocusedMarkerId(null);
    setNpcQuestMarker(null);
    setSelectedQuestId(-1);
  };

  const npcOfferedQuests = useMemo(
    () =>
      npcQuestMarker
        ? getQuestsOfferedAtMarker(npcQuestMarker, visibleQuests)
        : [],
    [npcQuestMarker, visibleQuests],
  );
  const showNpcQuestList = !!npcQuestMarker && npcOfferedQuests.length > 1;

  // Picking a quest from the main list leaves the NPC context behind; picking
  // one from the NPC's own list keeps it so Back returns to that list.
  const onSelectQuestFromPanel = (quest: Quest) => {
    setNpcQuestMarker(null);
    onSelectQuest(quest);
  };

  const closeNpcQuestList = () => {
    setNpcQuestMarker(null);
    setFocusedMarkerId(null);
  };

  const setSelectedMarkerAndFocus = (marker: MapMarker | undefined) => {
    setSelectedMarker(marker);
    if (!marker) {
      setFocusedMarkerId(null);
    }
  };

  // Leaving the quest detail view should also drop any marker highlight that
  // redirected us here (e.g. clicking a QuestAccept marker). When the quest was
  // opened from an NPC's quest list, Back only goes up one level to that list.
  const handleQuestBackAndClearMarker = () => {
    if (showNpcQuestList) {
      setSelectedQuestId(-1);
      return;
    }
    setFocusedMarkerId(null);
    handleQuestBack();
  };

  const showMapPingContextMenu = (
    ping: {
      zoneId: number;
      x: number;
      y: number;
      z?: number;
      clientX?: number;
      clientY?: number;
      menuX?: number;
      menuY?: number;
    },
    mapSize = BASE_MAP_SIZE,
  ) => {
    const menuWidth = 176;
    const menuHeight = 42;
    const left = Math.max(
      8,
      Math.min(ping.menuX ?? 120, mapSize - menuWidth - 8),
    );
    const top = Math.max(
      8,
      Math.min(ping.menuY ?? 120, mapSize - menuHeight - 8),
    );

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
    localStorage.removeItem(LEGACY_MAP_OBJECT_STORAGE_KEY);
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

  const MapWindowContent = ({
    mapSize,
    mapScale,
    selectedMapSizePreset,
    setUniformResizeDelta,
  }: MapWindowLayoutRenderProps) => {
    const handleMapPingContextMenu = (ping: {
      zoneId: number;
      x: number;
      y: number;
      z?: number;
      clientX?: number;
      clientY?: number;
      menuX?: number;
      menuY?: number;
    }) => showMapPingContextMenu(ping, mapSize);

    return (
      <div className="btmap-nine-slice-shell h-full w-full">
        <div
          className="flex h-full flex-col items-start justify-start gap-4 overflow-hidden pl-[9px] pr-[9px] pt-[7px] pb-[2px] text-base text-white select-none"
          onClick={() => setMapPingContextMenu(null)}
        >
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 h-[20px] w-[20px] cursor-move"
          ></button>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-[0px] top-0 h-[30px] w-[30px]"
          ></button>

          {SHOW_MAP_SIZE_SELECTOR && (
            <label className="absolute right-[36px] top-[18px] z-[45] flex items-center gap-2 bg-black/75 px-2 py-1 text-[13px] text-[#cdbd9b] shadow-[0_0_0_1px_rgba(74,69,64,0.55)]">
              <span className="whitespace-nowrap">Map Size</span>
              <select
                aria-label="Map size"
                className="h-[25px] min-w-[126px] border border-[#4a4540]/70 bg-black/85 px-2 text-[13px] text-[#f0e2b6] outline-none"
                value={selectedMapSizePreset}
                onChange={(event) => {
                  const nextValue = event.target.value;
                  if (nextValue === "custom") {
                    return;
                  }

                  void setUniformResizeDelta(Number(nextValue));
                }}
              >
                {MAP_SIZE_PRESETS.map((preset) => (
                  <option
                    key={preset.value}
                    value={preset.value}
                    className="bg-neutral-900 text-[#f0e2b6]"
                  >
                    {preset.label}
                  </option>
                ))}
                <option
                  value="custom"
                  disabled
                  className="bg-neutral-900 text-[#c5b58f]"
                >
                  Custom
                </option>
              </select>
            </label>
          )}

          <div className="flex w-full items-start justify-start gap-2 ysabeau">
            <div
              className="relative border border-[#4a4540]/45"
              style={{ width: `${mapSize}px` }}
            >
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
                  showTownNames={showTownNames as boolean}
                  setShowTownNames={setShowTownNames}
                  showKeepNames={showKeepNames as boolean}
                  setShowKeepNames={setShowKeepNames}
                  showDungeonNames={showDungeonNames as boolean}
                  setShowDungeonNames={setShowDungeonNames}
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
                style={{ width: `${mapSize}px` }}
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
                  <div
                    className="relative overflow-hidden"
                    style={{ width: `${mapSize}px`, height: `${mapSize}px` }}
                  >
                    <div
                      style={{
                        height: `${BASE_MAP_SIZE}px`,
                        transform: `scale(${mapScale})`,
                        transformOrigin: "top left",
                        width: `${BASE_MAP_SIZE}px`,
                      }}
                    >
                      <Suspense fallback={renderLoadingState()}>
                        <MapRenderer
                          showRealmOverview={showRealmOverview}
                          showingFrontiers={showingFrontiers}
                          playerInfo={playerInfo}
                          overviewRealm={overviewRealm}
                          overviewFrontiersOnly={overviewFrontiersOnly}
                          currentMap={currentMap}
                          allZones={allZones}
                          mapMarkersToDraw={drawableMapMarkers}
                          townClusters={townClusters}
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
                          showTownNames={showTownNames as boolean}
                          showKeepNames={showKeepNames as boolean}
                          showDungeonNames={showDungeonNames as boolean}
                          heatmapMarkers={heatmapMarkers}
                          focusedMarkerId={focusedMarkerId}
                          connectedZones={connectedZones}
                          highlightedNamedPolygonIds={
                            highlightedNamedPolygonIds
                          }
                          onPingToGroup={handleMapPingContextMenu}
                          onClearSelection={clearMarkerSelection}
                        />
                      </Suspense>
                    </div>
                  </div>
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
                      className="flex h-[26px] w-full items-center gap-2 whitespace-nowrap px-3 text-left text-[13px] text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white"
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
                {showNpcQuestList &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !customRightSide &&
                  !selectedMarker &&
                  !showMissingExploration && (
                    <Suspense fallback={null}>
                      <NpcQuestList
                        npcName={npcQuestMarker?.name || "Quests"}
                        quests={npcOfferedQuests}
                        onSelectQuest={onSelectQuest}
                        onClickBack={closeNpcQuestList}
                      />
                    </Suspense>
                  )}
                {!showNpcQuestList &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !customRightSide &&
                  !selectedMarker &&
                  !showMissingExploration && (
                    <div className="flex flex-col">
                      <Suspense fallback={null}>
                        <QuestPanel
                          questCategories={questCategories}
                          selectedQuestId={selectedQuestId}
                          onSelectQuest={onSelectQuestFromPanel}
                          heatmapQuestIds={heatmapQuestIds}
                          onToggleQuestHeatmap={toggleQuestHeatmap}
                          onClearQuestHeatmaps={clearQuestHeatmaps}
                          isFetching={isFetching}
                          isFetched={isFetched}
                          refetchQuests={refetchQuests}
                          playerInfo={playerInfo}
                          zoneExploreProgress={zoneExploreProgress}
                          onShowMissingExploration={
                            handleShowMissingExploration
                          }
                          namedTomeProgress={{
                            current: namedTomeProgress.current,
                            max: namedTomeProgress.max,
                            loading: namedTomeProgress.loading,
                            highlighted: highlightedNamedPolygonIds.length > 0,
                            status: namedTomeProgress.status,
                            tomeName: namedTomeProgress.tomeName,
                            redeemer: namedTomeProgress.redeemer,
                          }}
                          onToggleNamedTomeHighlight={handleNamedTomeClick}
                          showAllQuests={showAllQuests}
                          setShowAllQuests={setShowAllQuests}
                        />
                      </Suspense>
                    </div>
                  )}
                {showMissingExploration &&
                  !customRightSide &&
                  !selectedMarker && (
                    <div className="w-full border border-[#4a4540]/45 bg-neutral-950 text-left shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
                      <div className="flex h-[34px] items-center justify-between border-b border-neutral-800 bg-black px-3">
                        <span className="ysabeauBold text-base text-btgold">
                          Exploration
                        </span>
                        <button
                          type="button"
                          onClick={() => setShowMissingExploration(false)}
                          className="mr-[17px] border border-neutral-700 px-2 py-1 text-[13px] text-neutral-300 transition-colors hover:border-neutral-500 hover:text-white"
                        >
                          Back
                        </button>
                      </div>
                      <div className="border-b border-neutral-800 bg-black px-3 py-2">
                        <div className="flex items-center justify-between text-[13px]">
                          <span className="text-neutral-400">
                            {currentMap?.ZoneName ?? playerInfo?.zoneName}
                          </span>
                          <span className="text-neutral-500">
                            Exploration Areas Discovered
                          </span>
                        </div>
                      </div>
                      <div className="custom-scrollbar h-[586px] overflow-y-auto bg-neutral-950/90">
                        {missingExplorationLoading ? (
                          <div className="px-3 py-4 text-sm text-neutral-400">
                            Loading...
                          </div>
                        ) : missingExplorationItems.length === 0 ? (
                          <div className="px-3 py-4 text-sm text-neutral-300">
                            Everything in this zone has been explored.
                          </div>
                        ) : (
                          missingExplorationItems.map((item, index) => (
                            <div
                              key={`${item.type}-${item.name}-${item.area}-${index}`}
                              className="border-b border-neutral-900 bg-black/55 px-3 py-2 last:border-b-0"
                            >
                              <div className="flex items-center justify-between gap-2">
                                <span className="min-w-0 truncate text-sm text-neutral-200">
                                  {item.name}
                                </span>
                                <span className="shrink-0 border border-neutral-700 bg-black px-1.5 py-0.5 text-[13px] uppercase leading-none text-neutral-400">
                                  {item.type}
                                </span>
                              </div>
                              <div className="mt-0.5 truncate text-[13px] text-neutral-500">
                                {item.area}
                              </div>
                            </div>
                          ))
                        )}
                      </div>
                    </div>
                  )}
                {selectedQuestId >= 0 &&
                  selectedQuest &&
                  !selectedMarker &&
                  !customRightSide &&
                  !showMissingExploration && (
                    <Suspense fallback={null}>
                      <QuestDetailView
                        selectedQuest={selectedQuest}
                        refetchQuests={refetchQuests}
                        onClickBack={handleQuestBackAndClearMarker}
                        inventoryItems={inventoryItems}
                        questMapMarkers={questMapMarkers}
                        onSelectQuest={onSelectQuestFromPanel}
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
                      mapMarkers={[
                        ...markerBrowserMarkers,
                        ...([sharedLocationMarker, tomeRedeemerMarker].filter(
                          Boolean,
                        ) as MapMarker[]),
                      ]}
                      allZones={allZones}
                      townMarkers={selectedTownMarkers}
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
                  <div className="pointer-events-none absolute left-0 right-0 top-0 z-[9999] border-b border-[#4a4540]/45 bg-black px-3 py-2">
                    <div className="ysabeauBold mb-1.5 truncate text-sm leading-tight text-btgold">
                      {hoveredFogArea.name}
                    </div>
                    {hoveredFogArea.progress && (
                      <div className="mb-2 flex items-center justify-between gap-3 text-[13px]">
                        <span className="text-neutral-500">
                          Exploration Areas Discovered
                        </span>
                        <span className="ysabeauBold text-neutral-300">
                          {hoveredFogArea.progress.percent}% (
                          {hoveredFogArea.progress.current}/
                          {hoveredFogArea.progress.max})
                        </span>
                      </div>
                    )}
                    <div className="mb-2 grid grid-cols-2 gap-2 text-[13px]">
                      <div className="border border-[#4a4540]/30 bg-neutral-950/80 px-2 py-1">
                        <div className="text-[13px] uppercase text-neutral-500">
                          Area Quests
                        </div>
                        <div className="ysabeauBold text-yellow-200">
                          {hoveredFogArea.areaQuestDiscoveredCount ?? 0}/
                          {hoveredFogArea.areaQuestCount ?? 0}
                        </div>
                      </div>
                      <div className="border border-[#4a4540]/30 bg-neutral-950/80 px-2 py-1">
                        <div className="text-[13px] uppercase text-neutral-500">
                          Named Killed
                        </div>
                        <div className="ysabeauBold text-red-200">
                          {hoveredFogArea.namedMonsterKilledCount ?? 0}/
                          {hoveredFogArea.namedMonsterCount ?? 0}
                        </div>
                      </div>
                    </div>
                    {hoveredFogArea.composition && (
                      <>
                        <div className="mb-1 text-[13px] uppercase text-neutral-500">
                          Monster Threat
                        </div>
                        <div
                          className="mb-1 overflow-hidden border border-[#4a4540]/30"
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
                          className="text-[13px] ysabeauBold"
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
    );
  };

  return (
    <BTUIWindow
      parentSizes={parentSizes}
      width={windowSize.Width}
      height={windowSize.Height}
      type={WindowType.Journal}
      resizeConfig={{
        mode: "uniform-delta",
        defaultDelta: 0,
        minDelta: -388,
        maxDelta: 500,
      }}
      onWebsocketMessage={onWebsocketMessage}
      containerClassName=""
      showCornerIcons
      style={{
        width: `${windowSize.Width}px`,
        height: `${windowSize.Height}px`,
      }}
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <MapWindowLayout>{MapWindowContent}</MapWindowLayout>
    </BTUIWindow>
  );
}
export default Map;
