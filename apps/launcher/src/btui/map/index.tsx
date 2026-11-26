import { AtlasContext, useZoneAtlas } from "./zoneAtlas";
import "./../shared.css";
import "./../components/tooltip.css";
import { useEntityInfluences } from "../../hooks/useEntityInfluences";
import zoneData from "../../data/zone_data.json";
import regionData from "../../data/region_data.json";

import { ToastContainer } from "react-toastify";
import "react-toastify/dist/ReactToastify.css";
import { hideCurrentBTUIWindow } from "../runtime/windowControl";
import { isCompanionWindow } from "../../http/http";
import { useQuery } from "@tanstack/react-query";
import { Suspense, lazy, useEffect, useMemo, useRef, useState } from "react";
import { useGetQuests } from "../../hooks/useGetQuests";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { usePlayerInventory } from "../../hooks/usePlayerInventory";
import { NO_ZONE_ID, WindowType } from "../../util";
import { clearWindowExtraData, readWindowExtraData } from "../windowExtraData";
import { readBestiaryCreaturePayload } from "../bestiary/bestiaryLinks";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useIconVersion } from "../hooks/useIconVersion";
import IconVersionPicker from "../components/IconVersionPicker";
import { MapZone } from "../../models/MapZone";
import { MapMarkerType } from "../components/MapMarker";
import { MapMarker, Quest } from "../../models/Quest";
import {
  getEchoesOfZone,
  getLootRecommendations,
  requestDynamicMapUpdate,
  LootRecommendation,
  ZoneEchoMob,
  getQuestMapMarkers,
  NamedTomeStatus,
  TomeRedeemerInfo,
} from "../api/player";
import SelectedMapMarker from "../components/SelectedMapMarker";
import {
  FULL_SIZE,
  ONLY_MAP_SIZE,
  ADJACENT_ZONE_IDS_BY_ZONE_ID,
} from "./MapConstants";
import { useMapWebsocket } from "./useMapWebsocket";
import TerritoryHoverCard from "./TerritoryHoverCard";
import { useMapPanZoom } from "./useMapPanZoom";
import { useMapMarkers } from "./useMapMarkers";
import { useTomeRedeemerMarker } from "./useTomeRedeemerMarker";
import { getNpcLocationKey } from "./questMarkerDiscovery";
import { useQuestLogic } from "./useQuestLogic";
import { useZoneData } from "./useZoneData";
import { signalRService } from "../../services/signalRService";
import {
  MarkerVisibilitySettings,
  normalizeMarkerVisibility,
  configurableMarkerTypes,
} from "./markerSettings";
import { DEFAULT_MAP_SETTINGS } from "./mapSettings";
import { useWindowSettings } from "../hooks/useWindowSettings";
import {
  getCachedExplorationPolygons,
  invalidateExplorationPolygonsCache,
  isPlayerNotReadyResponse,
  subscribeExplorationPolygons,
  ExplorationPolygonsResult,
} from "./exploration";
import { buildTownClusters, TownCluster } from "./townClustering";
import { BTWindowShell, BTTooltip } from "../design-system";
import { usePlayerPosition } from "../../hooks/usePlayerPosition";
import { applyLivePlayerCoordinates } from "./livePlayerMarker";
import LinkInChatButton from "../chat-links/LinkInChatButton";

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

// Where the map was left, as opposed to how it is configured. This is view
// state for the session — the settings themselves live in config.json.
interface PersistedMapView {
  showRealmOverview?: boolean;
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
const SINGLE_ZONE_TRANSFORM = { x: 0, y: 0, scale: 1 };
// The server answers "no player found" until the login it is waiting on
// completes, so a read that lands early is retried rather than believed. The
// attempts are bounded: giving up leaves the count to the next read of the
// endpoint, which is a far more likely rescue than a fourth timer.
const TOME_NOT_READY_RETRY_MS = 1500;
const TOME_NOT_READY_RETRIES = 3;
const FRONTIERS_OVERVIEW_TRANSFORM = { x: -413, y: 262, scale: 0.176 };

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

const deriveNamedTomeProgress = (
  zoneId: number,
  response: ExplorationPolygonsResult | undefined,
) => {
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

  return {
    current: tome?.current ?? fallbackCurrent,
    max: tome?.max ?? fallbackMax,
    missingPolygonIds,
    loading: false,
    loadedZoneId: zoneId,
    status: tome?.status,
    tomeName: tome?.tomeName,
    redeemer: tome?.redeemer ?? null,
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
  const playerPosition = usePlayerPosition();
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
  const [mapSettings, updateMapSettings] = useWindowSettings(
    "mapSettings",
    DEFAULT_MAP_SETTINGS,
  );
  const {
    showAreaRegions,
    showAreaLabels,
    onlyShowMyQuests,
    showMonsterThreat,
    showTownNames,
    showKeepNames,
    showDungeonNames,
    hideGreyNamed,
    showGrid,
    gridSpacing,
    showQuestsPanel,
  } = mapSettings;
  const markerVisibility = useMemo<MarkerVisibilitySettings>(
    () => normalizeMarkerVisibility(mapSettings.markerVisibility),
    [mapSettings.markerVisibility],
  );
  const setMarkerVisibility = (value: MarkerVisibilitySettings) =>
    updateMapSettings({ markerVisibility: value as Record<string, boolean> });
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
  const liveStateMarkers = useMemo(
    () => applyLivePlayerCoordinates(stateMarkers, allZones, playerPosition),
    [allZones, playerPosition, stateMarkers],
  );

  // Group members are the only grouping signal the map receives, and the
  // server stops sending them as soon as the player leaves the group.
  const isGrouped = useMemo(
    () =>
      stateMarkers.some((marker) => marker.type === MapMarkerType.GroupMember),
    [stateMarkers],
  );

  // Live position, which stays correct even while the map is showing another
  // zone - unlike the zone-filtered marker lists further down.
  const playerMarker = useMemo(
    () => liveStateMarkers.find((m) => m.type === MapMarkerType.MainPlayer),
    [liveStateMarkers],
  );

  // Use zone data hook
  const { realmXZones, playerZones, connectedZones, zoneExploreProgress } =
    useZoneData({
      allZones,
      currentMap,
      playerInfo,
    });

  const [atlasResponse, setAtlasResponse] = useState<{
    zone: number;
    character?: string;
    data: ExplorationPolygonsResult;
  }>();
  const [bestiaryOpen, setBestiaryOpen] = useState(false);
  const atlas = useZoneAtlas(
    currentMap?.ZoneID,
    quests,
    atlasResponse &&
      atlasResponse.zone === currentMap?.ZoneID &&
      atlasResponse.character === playerInfo?.name
      ? atlasResponse.data
      : undefined,
  );

  const handleShowMissingExploration = async (options?: {
    force?: boolean;
    silent?: boolean;
  }) => {
    if (!currentMap) return;

    setShowMissingExploration(true);
    if (!options?.silent) {
      setMissingExplorationLoading(true);
    }
    try {
      const response = await getCachedExplorationPolygons(currentMap.ZoneID, {
        force: options?.force,
      });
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
      if (!options?.silent) {
        setMissingExplorationItems([]);
      }
    } finally {
      setMissingExplorationLoading(false);
    }
  };

  // The exploration tab stays open across zone changes, so its list has to
  // follow the zone the map is showing.
  useEffect(() => {
    if (!showMissingExploration || !currentMap) return;
    void handleShowMissingExploration();
  }, [currentMap?.ZoneID]);

  // The zone whose tome the panel is currently showing. Reads are in flight
  // across zone changes now that arriving in a zone starts several, and a
  // response for the zone the player just left must not land on top of the one
  // they are in.
  const tomeZoneRef = useRef<number | undefined>(undefined);

  const tomeRetryRef = useRef<{
    zoneId?: number;
    attempts: number;
    timeout?: number;
  }>({ attempts: 0 });

  const clearTomeRetry = () => {
    if (tomeRetryRef.current.timeout != null) {
      window.clearTimeout(tomeRetryRef.current.timeout);
    }
    tomeRetryRef.current = { attempts: 0 };
  };

  const scheduleTomeRetry = (zoneId: number, highlight?: boolean) => {
    if (tomeRetryRef.current.zoneId !== zoneId) {
      clearTomeRetry();
      tomeRetryRef.current.zoneId = zoneId;
    }

    if (tomeRetryRef.current.attempts >= TOME_NOT_READY_RETRIES) {
      // Out of attempts. Stop claiming to be loading, and leave the count to
      // whatever reads the endpoint next - the player arriving, a zone change,
      // or another window's fetch arriving through the subscription below.
      setNamedTomeProgress((prev) => ({ ...prev, loading: false }));
      return;
    }

    tomeRetryRef.current.attempts += 1;
    tomeRetryRef.current.timeout = window.setTimeout(() => {
      if (tomeZoneRef.current !== zoneId) return;
      void loadNamedTomeProgress(zoneId, {
        highlight,
        silent: true,
        force: true,
      });
    }, TOME_NOT_READY_RETRY_MS);
  };

  const loadNamedTomeProgress = async (
    zoneId: number,
    options?: { highlight?: boolean; silent?: boolean; force?: boolean },
  ) => {
    const isStale = () =>
      tomeZoneRef.current !== zoneId ||
      tomeCharacterRef.current !== playerInfo?.name;

    if (!options?.silent) {
      setNamedTomeProgress((prev) => ({ ...prev, loading: true }));
    }
    try {
      const response = await getCachedExplorationPolygons(zoneId, {
        force: options?.force,
      });

      // The server has no player to answer for yet. Deriving from this would
      // put 0/0 on screen, which the panel renders as "Named -" - the zone
      // saying it has no tome at all, which is not what was asked or answered.
      if (isPlayerNotReadyResponse(response)) {
        if (!isStale()) {
          setNamedTomeProgress((prev) => ({ ...prev, loading: true }));
          scheduleTomeRetry(zoneId, options?.highlight);
        }
        return null;
      }

      const nextProgress = deriveNamedTomeProgress(zoneId, response);

      if (isStale()) {
        return nextProgress;
      }

      setAtlasResponse({
        zone: zoneId,
        character: playerInfo?.name,
        data: response,
      });
      setNamedTomeProgress(nextProgress);

      if (options?.highlight) {
        setHighlightedNamedPolygonIds(
          nextProgress.status === "ready" ? [] : nextProgress.missingPolygonIds,
        );
      }

      return nextProgress;
    } catch (error) {
      console.error("[Map] Failed to load named tome progress", error);
      if (isStale()) {
        return null;
      }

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

  // The tome count is pulled, not pushed the way the explore percentage beside
  // it is. The character is part of what triggers the pull because logging in
  // doesn't change the zone id - the map is usually already showing the zone
  // the player appears in - so the zone id alone would never ask again for the
  // one read that matters.
  const activeCharacterName = playerInfo?.isValid ? playerInfo.name : undefined;
  const tomeCharacterRef = useRef<string | undefined>(undefined);
  useEffect(() => {
    setHighlightedNamedPolygonIds([]);
    const characterChanged = tomeCharacterRef.current !== activeCharacterName;
    tomeCharacterRef.current = activeCharacterName;

    if (
      !currentMap ||
      currentMap.ZoneName === "Overview" ||
      !activeCharacterName
    ) {
      tomeZoneRef.current = undefined;
      clearTomeRetry();
      setNamedTomeProgress({
        current: 0,
        max: 0,
        missingPolygonIds: [],
        loading: false,
      });
      return;
    }

    const zoneId = currentMap.ZoneID;
    tomeZoneRef.current = zoneId;
    clearTomeRetry();

    void loadNamedTomeProgress(zoneId, { force: characterChanged });

    return () => {
      clearTomeRetry();
    };
  }, [currentMap?.ZoneID, activeCharacterName]);

  // Whoever fetched it, the freshest exploration payload carries the freshest
  // tome, so the counter takes it rather than waiting for a read of its own.
  // This is also how a named kill reaches the counter: the fog overlay already
  // refetches on the server's RefetchExplorationPolygons push, and a second
  // listener here would only mean a second request for the same event.
  const isHighlightingNamed = highlightedNamedPolygonIds.length > 0;
  useEffect(
    () =>
      subscribeExplorationPolygons((zoneId, response) => {
        if (zoneId !== tomeZoneRef.current) return;

        setAtlasResponse({
          zone: zoneId,
          character: tomeCharacterRef.current,
          data: response,
        });
        const progress = deriveNamedTomeProgress(zoneId, response);
        setNamedTomeProgress(progress);
        if (isHighlightingNamed) {
          setHighlightedNamedPolygonIds(
            progress.status === "ready" ? [] : progress.missingPolygonIds,
          );
        }
      }),
    [isHighlightingNamed],
  );

  // The server pushes new explore counts when something gets credited - a named
  // kill in a dungeon, an area discovered - but not the entries that dropped off
  // the missing list, so re-pull the polygons whenever the count moves.
  const lastExploreProgressRef = useRef<{
    zoneId: number;
    current: number;
    max: number;
  } | null>(null);
  useEffect(() => {
    if (!currentMap) return;

    const previous = lastExploreProgressRef.current;
    lastExploreProgressRef.current = {
      zoneId: currentMap.ZoneID,
      current: zoneExploreProgress.current,
      max: zoneExploreProgress.max,
    };

    // Zone changes are already covered by the effects keyed on the zone id.
    if (!previous || previous.zoneId !== currentMap.ZoneID) return;
    if (
      previous.current === zoneExploreProgress.current &&
      previous.max === zoneExploreProgress.max
    ) {
      return;
    }

    invalidateExplorationPolygonsCache(currentMap.ZoneID);
    if (showMissingExploration) {
      void handleShowMissingExploration({ force: true, silent: true });
    }
    if (currentMap.ZoneName !== "Overview") {
      void loadNamedTomeProgress(currentMap.ZoneID, {
        highlight: highlightedNamedPolygonIds.length > 0,
        silent: true,
      });
    }
  }, [
    currentMap?.ZoneID,
    zoneExploreProgress.current,
    zoneExploreProgress.max,
  ]);

  // Use quest logic hoo k
  const {
    selectedQuestId,
    setSelectedQuestId,
    questMapMarkers,
    singleTargetQuestMarkers,
    heatmapMarkers,
    heatmapQuests,
    heatmapQuestIds,
    hoveredHeatmapQuestId,
    previewQuestHeatmap,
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
    isFetched,
    onlyShowMyQuests,
    playerInfo,
    playerMarker,
    realmXZones,
    currentMapZoneId: currentMap?.ZoneID,
    setOverrideMapZone,
  });

  const [sharedQuestRequest, setSharedQuestRequest] = useState<{
    id: number;
  }>();
  const [sharedQuestError, setSharedQuestError] = useState("");
  useEffect(() => {
    const apply = (data: { sharedQuestId?: number } | undefined) => {
      if (Number.isInteger(data?.sharedQuestId) && data!.sharedQuestId! > 0)
        setSharedQuestRequest({ id: data!.sharedQuestId! });
    };
    const listener = (event: Event) => apply((event as CustomEvent).detail);
    apply(
      (
        window as unknown as {
          __btuiWindowExtraData?: { sharedQuestId?: number };
        }
      ).__btuiWindowExtraData,
    );
    window.addEventListener("btui-window-extra-data", listener);
    return () => window.removeEventListener("btui-window-extra-data", listener);
  }, []);
  useEffect(() => {
    if (!sharedQuestRequest || !isFetched || !quests) return;
    const quest = quests.find((q) => q.id === sharedQuestRequest.id);
    setSharedQuestRequest(undefined);
    updateMapSettings({ showQuestsPanel: true });
    if (!quest) {
      setSharedQuestError(
        "This quest is unavailable for your current character.",
      );
      return;
    }
    setSharedQuestError("");
    // Whatever the panel was showing gives way to the requested quest (the
    // /questsview overlay and chat links both land here).
    setCustomRightSide("");
    setNpcQuestMarker(null);
    setFocusedMarkerId(null);
    onSelectQuest(quest);
  }, [sharedQuestRequest, quests, isFetched, onSelectQuest, updateMapSettings]);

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
    stateMarkers: liveStateMarkers,
    allZones,
    overviewRealm,
    overviewFocusZoneId,
    overviewFrontiersOnly,
    initialTransform: persistedMapView.mapTransform,
    dragElementRef: innerTransformRef,
  });
  const {
    marker: tomeRedeemerMarker,
    focus: focusTomeMarker,
    focusMarker: retainTomeMarker,
    dismiss: dismissTomeMarker,
  } = useTomeRedeemerMarker(namedTomeProgress, activeCharacterName);

  const focusTomeRedeemer = (progress = namedTomeProgress) => {
    if (progress.status !== "ready" || !progress.redeemer) return false;

    const marker = focusTomeMarker(progress);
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

  // The Bestiary window's "Show on map": open that creature's zone with the
  // Bestiary tab on it, so its habitat heatmap is drawn.
  const selectAtlasCreature = atlas.select;
  useEffect(() => {
    const apply = (payload: unknown) => {
      const creature = readBestiaryCreaturePayload(payload);
      if (!creature) return;
      const zone = allZones.find((item) => item.ZoneID === creature.zoneId);
      if (!zone) return;
      clearWindowExtraData();
      updateMapSettings({ showQuestsPanel: true });
      setOverrideMapZone(zone);
      setShowRealmOverview(false);
      setMapTransform(SINGLE_ZONE_TRANSFORM);
      setSelectedMarker(undefined);
      setFocusedMarkerId(null);
      setNpcQuestMarker(null);
      setSelectedQuestId(-1);
      setCustomRightSide("");
      setShowMissingExploration(false);
      setBestiaryOpen(true);
      selectAtlasCreature(creature.name);
    };
    apply(readWindowExtraData());
    const listener = (event: Event) => apply((event as CustomEvent).detail);
    window.addEventListener("btui-window-extra-data", listener);
    return () => window.removeEventListener("btui-window-extra-data", listener);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [allZones]);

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
      getEchoesOfZone(playerInfo?.zoneId ?? NO_ZONE_ID).then((data) => {
        setEchoesOfZone(data.items);
      });
    }
    if (customRightSide === "loot") {
      getLootRecommendations(playerInfo?.zoneId ?? NO_ZONE_ID).then((data) => {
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
    tomeNamedMarkers: atlas.namedMarkers,
    tomeZoneId: atlas.unlocked ? currentMap?.ZoneID : undefined,
    quests,
    visibleQuests,
    questMapMarkers,
    currentMap,
    selectedQuestId,
    stateMarkers: liveStateMarkers,
    showRealmOverview,
    showingFrontiers,
    lootRecommendationsMapMarkers,
    focusedMarkerId,
    markerVisibility: effectiveMarkerVisibility,
    playerLevel: playerInfo?.level,
    hideGreyNamed,
  });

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
    retainTomeMarker(marker);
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
    retainTomeMarker(marker);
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

  const clearLocationMarker = (marker: MapMarker) => {
    if (marker.id === sharedLocationMarker?.id) {
      setSharedLocationMarker(null);
      clearWindowExtraData();
    }
    if (marker.metadata?.tomeZoneId != null) dismissTomeMarker(marker);
    clearMarkerSelection();
    setCustomRightSide("");
  };

  useEffect(() => {
    if (
      selectedMarker?.metadata?.tomeZoneId != null &&
      selectedMarker.id !== tomeRedeemerMarker?.id
    ) {
      clearMarkerSelection();
    }
  }, [selectedMarker, tomeRedeemerMarker]);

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
    void signalRService.setWindowOpen("Map", true).catch((error) => {
      console.warn("[Map] Failed to announce open map window", error);
    });

    return () => {
      void signalRService.setWindowOpen("Map", false).catch((error) => {
        console.warn("[Map] Failed to announce closed map window", error);
      });
    };
  }, []);

  // The map window is never remounted on a character switch, so explicitly
  // refresh character-specific markers when the active character changes.
  useCharacterChange(() => {
    requestDynamicMapUpdate(true);
  });

  const renderMapWindowContent = () => {
    const mapSize = BASE_MAP_SIZE;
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
            onClick={() => void hideCurrentBTUIWindow()}
            className="absolute right-[0px] top-0 h-[30px] w-[30px]"
          ></button>

          <div className="flex h-full min-h-0 w-full items-start justify-start gap-2 ysabeau">
            <div
              className={`relative ${
                isCompanionWindow ? "" : "border border-[#4a4540]/45"
              }`}
              style={{ width: `${mapSize}px` }}
            >
              <Suspense fallback={null}>
                <MapControls
                  showingFrontiers={showingFrontiers}
                  showRealmOverview={showRealmOverview}
                  playerInfo={playerInfo}
                  currentMap={currentMap}
                  showQuestsPanel={showQuestsPanel}
                  setShowQuestsPanel={(value) =>
                    updateMapSettings({ showQuestsPanel: value })
                  }
                  onlyShowMyQuests={onlyShowMyQuests}
                  setOnlyShowMyQuests={(value) =>
                    updateMapSettings({ onlyShowMyQuests: value })
                  }
                  showAllQuests={showAllQuests}
                  setShowAllQuests={setShowAllQuests}
                  showMonsterThreat={showMonsterThreat}
                  setShowMonsterThreat={(value) =>
                    updateMapSettings({ showMonsterThreat: value })
                  }
                  showAreaRegions={showAreaRegions}
                  setShowAreaRegions={(value) =>
                    updateMapSettings({ showAreaRegions: value })
                  }
                  showAreaLabels={showAreaLabels}
                  setShowAreaLabels={(value) =>
                    updateMapSettings({ showAreaLabels: value })
                  }
                  showTownNames={showTownNames}
                  setShowTownNames={(value) =>
                    updateMapSettings({ showTownNames: value })
                  }
                  showKeepNames={showKeepNames}
                  setShowKeepNames={(value) =>
                    updateMapSettings({ showKeepNames: value })
                  }
                  showDungeonNames={showDungeonNames}
                  setShowDungeonNames={(value) =>
                    updateMapSettings({ showDungeonNames: value })
                  }
                  hideGreyNamed={hideGreyNamed}
                  setHideGreyNamed={(value) =>
                    updateMapSettings({ hideGreyNamed: value })
                  }
                  showGrid={showGrid}
                  setShowGrid={(value) =>
                    updateMapSettings({ showGrid: value })
                  }
                  gridSpacing={gridSpacing}
                  setGridSpacing={(value) =>
                    updateMapSettings({ gridSpacing: value })
                  }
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
                    <BTTooltip
                      tooltip={
                        customRightSide === "markers"
                          ? "Hide markers"
                          : "Show markers"
                      }
                    >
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
                      >
                        <img
                          src="/client/ui/map-markers-icon.webp"
                          alt=""
                          className="h-[30px] w-[30px]"
                          draggable={false}
                        />
                      </button>
                    </BTTooltip>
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
                          showTownNames={showTownNames}
                          showKeepNames={showKeepNames}
                          showDungeonNames={showDungeonNames}
                          showGrid={showGrid}
                          gridSpacing={gridSpacing}
                          heatmapMarkers={heatmapMarkers}
                          singleTargetQuestMarkers={singleTargetQuestMarkers}
                          heatmapQuests={heatmapQuests}
                          hoveredHeatmapQuestId={hoveredHeatmapQuestId}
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
                    <div className="p-2">
                      <LinkInChatButton
                        request={{
                          kind: "location",
                          zoneId: mapPingContextMenu.zoneId,
                          x: mapPingContextMenu.x,
                          y: mapPingContextMenu.y,
                          z: mapPingContextMenu.z,
                        }}
                      />
                    </div>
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
              <div className="relative flex h-full min-h-0 w-[372px] flex-col">
                {sharedQuestError && (
                  <p
                    role="alert"
                    className="bg-neutral-950 p-2 text-sm text-neutral-200"
                  >
                    {sharedQuestError}
                  </p>
                )}
                {showNpcQuestList &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !customRightSide &&
                  !selectedMarker && (
                    <Suspense fallback={null}>
                      <NpcQuestList
                        npcName={npcQuestMarker?.name || "Quests"}
                        quests={npcOfferedQuests}
                        onSelectQuest={onSelectQuest}
                        onPreviewQuestHeatmap={previewQuestHeatmap}
                        onClickBack={closeNpcQuestList}
                      />
                    </Suspense>
                  )}
                {!showNpcQuestList &&
                  (!selectedQuestId || selectedQuestId <= 0) &&
                  !customRightSide &&
                  !selectedMarker && (
                    <div className="flex flex-col">
                      <Suspense fallback={null}>
                        <QuestPanel
                          activeTab={
                            bestiaryOpen
                              ? "bestiary"
                              : showMissingExploration
                                ? "exploration"
                                : "quests"
                          }
                          onSelectTab={(tab) => {
                            setBestiaryOpen(tab === "bestiary");
                            if (tab !== "bestiary") atlas.select("");
                            if (tab === "exploration") {
                              void handleShowMissingExploration();
                            } else {
                              setShowMissingExploration(false);
                            }
                          }}
                          questCategories={questCategories}
                          selectedQuestId={selectedQuestId}
                          onSelectQuest={onSelectQuestFromPanel}
                          onPreviewQuestHeatmap={previewQuestHeatmap}
                          heatmapQuestIds={heatmapQuestIds}
                          onToggleQuestHeatmap={toggleQuestHeatmap}
                          onClearQuestHeatmaps={clearQuestHeatmaps}
                          isFetching={isFetching}
                          isFetched={isFetched}
                          refetchQuests={refetchQuests}
                          playerInfo={playerInfo}
                          onlyShowMyQuests={onlyShowMyQuests}
                          isGrouped={isGrouped}
                          zoneExploreProgress={zoneExploreProgress}
                          missingExploration={{
                            items: missingExplorationItems,
                            loading: missingExplorationLoading,
                            zoneName:
                              currentMap?.ZoneName ?? playerInfo?.zoneName,
                          }}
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
                        onClickBack={handleQuestBackAndClearMarker}
                        inventoryItems={inventoryItems}
                        questMapMarkers={questMapMarkers}
                        onSelectQuest={onSelectQuestFromPanel}
                        playerInfo={playerInfo}
                        allZones={allZones}
                        allQuests={quests || []}
                        setOverrideMapZone={setOverrideMapZone}
                        heatmapQuestIds={heatmapQuestIds}
                        onToggleQuestHeatmap={toggleQuestHeatmap}
                        isGrouped={isGrouped}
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
                      onClearLocation={clearLocationMarker}
                    />
                  </Suspense>
                )}
                {showMonsterThreat && <TerritoryHoverCard />}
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
    <BTWindowShell
      parentSizes={parentSizes}
      width={windowSize.Width}
      height={windowSize.Height}
      background="none"
      type={WindowType.Map}
      onWebsocketMessage={onWebsocketMessage}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      {showPicker && <IconVersionPicker onSelect={setIconVersion} />}
      <AtlasContext.Provider value={atlas}>
        {renderMapWindowContent()}
      </AtlasContext.Provider>
      <ToastContainer position="top-right" autoClose={3000} />
    </BTWindowShell>
  );
}
export default Map;
