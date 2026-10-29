import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import areDataMid from "../../data/areadata_mid.json";
import { MapZone } from "../../models/MapZone";
import { MapMarker, Quest } from "../../models/Quest";
import { isCefInGame } from "../../http/http";
import UIMapMarker, {
  MapMarkerType,
  serviceMarkerTypes,
} from "../components/MapMarker";
import AreaRegions from "../components/AreaRegions";
import MapGrid from "./MapGrid";
import MapHeatmap from "./MapHeatmap";
import { isAreaRegionsEnabled } from "./MapConstants";
import FogOfWarOverlay, {
  BTMAP_PLAYER_POSITION_EVENT,
} from "./FogOfWarOverlay";
import {
  getLocFromSingleZonePixel,
  MapCursorLocDisplay,
  CursorLoc,
} from "./MapCursorLoc";
import { MAP_RENDER_SIZE } from "./mapCoordinates";
import { isMarkerNameVisible } from "./markerSettings";
import { TownCluster } from "./townClustering";
import TownClusterBadge from "./TownClusterBadge";
import {
  addMapImagePrefetchLinks,
  getAdjacentZoneMapUrls,
} from "./mapImageLoading";
import { BTTooltip } from "../design-system";
import { useZoneMapImage } from "./useZoneMapImage";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { DEFAULT_MAP_SETTINGS } from "./mapSettings";

const isLauncherControlledCef =
  isCefInGame &&
  new URLSearchParams(window.location.search).get("btuiController") ===
    "launcher";

interface SingleZoneMapProps {
  currentMap: MapZone | undefined;
  showAreaRegions: boolean;
  showAreaLabels: boolean;
  townClusters: TownCluster[];
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
  showGrid?: boolean;
  gridSpacing?: number;
  mapMarkersToDraw: MapMarker[];
  onSelectMarker: (marker: MapMarker) => void;
  heatmapMarkers: MapMarker[];
  singleTargetQuestMarkers: MapMarker[];
  heatmapQuests: Quest[];
  hoveredHeatmapQuestId?: number;
  focusedMarkerId?: string | null;
  connectedZones: {
    north: MapZone[];
    south: MapZone[];
    west: MapZone[];
    east: MapZone[];
  };
  onSelectMap: (map: MapZone) => void;
  showRealmOverview: boolean;
  showingFrontiers: boolean;
  playerInfo: any;
  onPingToGroup?: (ping: {
    zoneId: number;
    x: number;
    y: number;
    z?: number;
    clientX?: number;
    clientY?: number;
    menuX?: number;
    menuY?: number;
  }) => void;
  highlightedNamedPolygonIds?: string[];
  mapTransform: { x: number; y: number; scale: number };
  isDragging: boolean;
  dragDistance: number;
  onClearSelection?: () => void;
  handleMouseDown: (e: React.MouseEvent) => void;
  handleMouseMove: (e: React.MouseEvent) => void;
  handleMouseUp: () => void;
  handleMouseLeave: () => void;
  handleWheel: (e: React.WheelEvent) => void;
  innerTransformRef?: React.RefObject<HTMLDivElement | null>;
  onResetZoom: () => void;
}

const SingleZoneMap: React.FC<SingleZoneMapProps> = ({
  currentMap,
  showAreaRegions,
  showAreaLabels,
  townClusters,
  showTownNames,
  showKeepNames,
  showDungeonNames,
  showGrid,
  gridSpacing,
  mapMarkersToDraw,
  onSelectMarker,
  heatmapMarkers,
  singleTargetQuestMarkers,
  heatmapQuests,
  hoveredHeatmapQuestId,
  focusedMarkerId,
  connectedZones,
  onSelectMap,
  showRealmOverview,
  showingFrontiers,
  onPingToGroup,
  highlightedNamedPolygonIds,
  mapTransform,
  isDragging,
  dragDistance,
  onClearSelection,
  handleMouseDown,
  handleMouseMove,
  handleMouseUp,
  handleMouseLeave,
  handleWheel,
  innerTransformRef,
  onResetZoom,
}) => {
  const zoneImageUrl = useZoneMapImage(currentMap?.ZoneID);
  const [imageSettings] = useWindowSettings(
    "mapSettings",
    DEFAULT_MAP_SETTINGS,
  );
  const [cursorLoc, setCursorLoc] = useState<CursorLoc | null>(null);
  const cursorLocFrameRef = useRef<number | null>(null);
  const pendingCursorLocRef = useRef<CursorLoc | null>(null);
  const displayedCursorLocRef = useRef<CursorLoc | null>(null);

  const scheduleCursorLoc = (next: CursorLoc | null) => {
    pendingCursorLocRef.current = next
      ? { x: Math.round(next.x), y: Math.round(next.y) }
      : null;
    if (cursorLocFrameRef.current !== null) return;

    cursorLocFrameRef.current = requestAnimationFrame(() => {
      cursorLocFrameRef.current = null;
      const nextLoc = pendingCursorLocRef.current;
      const previousLoc = displayedCursorLocRef.current;
      if (previousLoc?.x === nextLoc?.x && previousLoc?.y === nextLoc?.y) {
        return;
      }
      displayedCursorLocRef.current = nextLoc;
      setCursorLoc(nextLoc);
    });
  };

  useEffect(
    () => () => {
      if (cursorLocFrameRef.current !== null) {
        cancelAnimationFrame(cursorLocFrameRef.current);
      }
    },
    [],
  );
  const [mayPreloadZoneMaps, setMayPreloadZoneMaps] = useState(
    !isLauncherControlledCef,
  );
  const playerMarker = mapMarkersToDraw.find(
    (m) => m.type === MapMarkerType.MainPlayer,
  );
  const markerSizeScale =
    mapTransform.scale > 1 ? 1 - (1 - 1 / mapTransform.scale) * 0.2 : 1;
  const zoomPercent = Math.round(mapTransform.scale * 100);
  const showZoomReset = Math.abs(mapTransform.scale - 1) > 0.005;
  const adjacentZoneMapUrls = useMemo(
    () => getAdjacentZoneMapUrls(connectedZones),
    [connectedZones],
  );

  useEffect(() => {
    if (
      currentMap?.ZoneID == null ||
      playerMarker?.x == null ||
      playerMarker?.y == null
    ) {
      return;
    }

    window.dispatchEvent(
      new CustomEvent(BTMAP_PLAYER_POSITION_EVENT, {
        detail: {
          zoneId: currentMap.ZoneID,
          x: playerMarker.x,
          y: playerMarker.y,
        },
      }),
    );
  }, [currentMap?.ZoneID, playerMarker?.x, playerMarker?.y]);

  useLayoutEffect(() => {
    if (innerTransformRef?.current) {
      innerTransformRef.current.style.transform = `translate3d(${mapTransform.x}px, ${mapTransform.y}px, 0) scale(${mapTransform.scale})`;
    }
  }, [innerTransformRef, mapTransform]);

  useEffect(() => {
    if (!isLauncherControlledCef) return;

    const handleVisibilityChanged = (event: Event) => {
      const visible = Boolean(
        (event as CustomEvent<{ visible?: boolean }>).detail?.visible,
      );
      if (visible) setMayPreloadZoneMaps(true);
    };

    window.addEventListener(
      "btui-window-visibility-changed",
      handleVisibilityChanged,
    );
    return () =>
      window.removeEventListener(
        "btui-window-visibility-changed",
        handleVisibilityChanged,
      );
  }, []);

  useEffect(() => {
    if (
      imageSettings.useClientMapImages ||
      !mayPreloadZoneMaps ||
      adjacentZoneMapUrls.length === 0
    )
      return;

    const prefetchAdjacentMaps = () =>
      addMapImagePrefetchLinks(adjacentZoneMapUrls);

    const idleWindow = window as Window &
      Partial<Pick<Window, "requestIdleCallback" | "cancelIdleCallback">>;
    if (typeof idleWindow.requestIdleCallback === "function") {
      const idleCallbackId = idleWindow.requestIdleCallback(
        prefetchAdjacentMaps,
        { timeout: 1500 },
      );
      return () => idleWindow.cancelIdleCallback?.(idleCallbackId);
    }

    const timeoutId = globalThis.setTimeout(prefetchAdjacentMaps, 250);
    return () => globalThis.clearTimeout(timeoutId);
  }, [
    adjacentZoneMapUrls,
    mayPreloadZoneMaps,
    imageSettings.useClientMapImages,
  ]);

  const getMarkerWidth = (marker: MapMarker) => {
    if (marker.type === MapMarkerType.MainPlayer) {
      return 100;
    }
    if (marker.type === MapMarkerType.GroupMember) {
      return 34;
    }
    if (marker.type === MapMarkerType.Dungeon) {
      return 64;
    }
    if (
      marker.type === MapMarkerType.QuestAccept ||
      marker.type === MapMarkerType.QuestFinish
    ) {
      return 34;
    }
    if (serviceMarkerTypes.has(marker.type)) {
      if (
        marker.type === MapMarkerType.SupplyCamp ||
        marker.type === MapMarkerType.ScoutCamp
      ) {
        return 58 * 0.7;
      }
      if (marker.type === MapMarkerType.ClassTrainer) {
        return 50;
      }
      return 34;
    }
    return 50;
  };

  const isMapSurfaceEvent = (event: React.MouseEvent<HTMLDivElement>) => {
    const target = event.nativeEvent.target;
    return target instanceof Node && event.currentTarget.contains(target);
  };

  const handleMapContextMenu = (event: React.MouseEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();
    if (!currentMap || !onPingToGroup) return;

    const rect = event.currentTarget.getBoundingClientRect();
    const cssScale = rect.width / event.currentTarget.offsetWidth;
    const localX = (event.clientX - rect.left) / cssScale;
    const localY = (event.clientY - rect.top) / cssScale;
    const mapX = (localX - mapTransform.x) / mapTransform.scale;
    const mapY = (localY - mapTransform.y) / mapTransform.scale;
    const loc = getLocFromSingleZonePixel(mapX, mapY, currentMap, playerMarker);
    if (!loc) return;

    onPingToGroup({
      zoneId: currentMap.ZoneID,
      x: loc.x,
      y: loc.y,
      clientX: event.clientX,
      clientY: event.clientY,
      menuX: event.clientX - rect.left,
      menuY: event.clientY - rect.top,
    });
  };

  return (
    <div
      className="w-[588px] h-[588px] "
      style={{
        position: "relative",
        backgroundColor: "black",
        overflow: "hidden",
      }}
      onMouseMove={(event) => {
        handleMouseMove(event);
        const rect = event.currentTarget.getBoundingClientRect();
        const cssScale = rect.width / event.currentTarget.offsetWidth;
        const localX = (event.clientX - rect.left) / cssScale;
        const localY = (event.clientY - rect.top) / cssScale;
        scheduleCursorLoc(
          getLocFromSingleZonePixel(
            (localX - mapTransform.x) / mapTransform.scale,
            (localY - mapTransform.y) / mapTransform.scale,
            currentMap,
            playerMarker,
          ),
        );
      }}
      onMouseUp={handleMouseUp}
      onMouseLeave={() => {
        handleMouseLeave();
        scheduleCursorLoc(null);
      }}
      onClick={(event) => {
        // Markers stop their own clicks, so anything reaching here is empty map.
        if (event.button !== 0 || dragDistance >= 5) return;
        onClearSelection?.();
      }}
      onWheel={handleWheel}
      onMouseDownCapture={(event) => {
        if (!isMapSurfaceEvent(event) || event.button !== 2) return;
        handleMapContextMenu(event);
      }}
      onContextMenu={handleMapContextMenu}
      onContextMenuCapture={(event) => {
        if (!isMapSurfaceEvent(event)) return;
        handleMapContextMenu(event);
      }}
    >
      <div
        ref={innerTransformRef}
        className={`absolute left-0 top-0 h-full w-full ${
          isDragging ? "cursor-grabbing" : "cursor-grab"
        }`}
        style={{
          backgroundImage: zoneImageUrl ? `url('${zoneImageUrl}')` : undefined,
          backgroundSize: "cover",
          transform: innerTransformRef
            ? undefined
            : `translate3d(${mapTransform.x}px, ${mapTransform.y}px, 0) scale(${mapTransform.scale})`,
          transformOrigin: "0 0",
        }}
        onMouseDown={(event) => {
          if (event.button === 2) return;
          event.preventDefault();
          event.stopPropagation();
          event.nativeEvent.stopImmediatePropagation();
          handleMouseDown(event);
        }}
      >
        {showGrid && (
          <MapGrid
            key="map-grid"
            currentMap={currentMap}
            playerMarker={playerMarker}
            scale={mapTransform.scale}
            interval={gridSpacing}
          />
        )}

        {isAreaRegionsEnabled && showAreaRegions && currentMap && (
          <AreaRegions
            key="area-regions"
            areas={areDataMid.areas}
            currentZoneId={currentMap.ZoneID}
            mapWidth={588}
            mapHeight={588}
            showLabels={showAreaLabels}
            onAreaClick={(area) => {
              console.log("Area clicked:", area);
            }}
          />
        )}

        {mapMarkersToDraw
          .filter((marker) => marker.zoneId === currentMap?.ZoneID)
          .map((marker) => (
            <UIMapMarker
              key={marker.id}
              currentMap={currentMap}
              marker={marker}
              setSelectedMarker={() => onSelectMarker(marker)}
              width={getMarkerWidth(marker)}
              sizeScale={markerSizeScale}
              isFocused={marker.id === focusedMarkerId}
              showLabel={isMarkerNameVisible(marker.type, {
                showTownNames,
                showKeepNames,
                showDungeonNames,
              })}
              labelBottomBound={MAP_RENDER_SIZE}
            />
          ))}
        {townClusters.map((cluster) => (
          <TownClusterBadge
            key={`town-cluster-${cluster.town.id}`}
            cluster={cluster}
            sizeScale={markerSizeScale}
            townWidth={getMarkerWidth(cluster.town) * markerSizeScale}
          />
        ))}
        <MapHeatmap
          key="map-heatmap"
          currentMap={currentMap}
          markers={heatmapMarkers}
          quests={heatmapQuests}
          highlightedQuestId={hoveredHeatmapQuestId}
        />
        <FogOfWarOverlay
          key={`fog-of-war-${currentMap?.ZoneID ?? "none"}`}
          currentMap={currentMap}
          playerZoneWidth={playerMarker?.zoneWidth}
          playerZoneHeight={playerMarker?.zoneHeight}
          playerMapAreaX={playerMarker?.mapAreaX}
          playerMapAreaY={playerMarker?.mapAreaY}
          playerMapAreaWidth={playerMarker?.mapAreaWidth}
          playerMapAreaHeight={playerMarker?.mapAreaHeight}
          highlightedPolygonIds={highlightedNamedPolygonIds}
        />
        {singleTargetQuestMarkers.map((marker) => (
          <UIMapMarker
            key={`single-target-${marker.questId}-${marker.questStepId ?? marker.id}`}
            currentMap={currentMap}
            marker={marker}
            setSelectedMarker={() => onSelectMarker(marker)}
            width={getMarkerWidth(marker)}
            sizeScale={markerSizeScale}
            isFocused={marker.id === focusedMarkerId}
          />
        ))}
      </div>
      {showZoomReset && (
        <BTTooltip tooltip="Reset zoom to 100%">
          <button
            type="button"
            className="absolute bottom-[30px] right-[6px] z-[10000] w-fit whitespace-nowrap border border-neutral-700 bg-black/85 px-2 py-[2px] font-mono text-[12px] leading-[16px] text-btgold shadow-[0_0_0_1px_rgba(0,0,0,0.85),0_2px_8px_rgba(0,0,0,0.8)] hover:border-neutral-500 hover:bg-neutral-900"
            onMouseDown={(event) => {
              event.preventDefault();
              event.stopPropagation();
              event.nativeEvent.stopImmediatePropagation();
            }}
            onClick={(event) => {
              event.preventDefault();
              event.stopPropagation();
              onResetZoom();
            }}
          >
            {zoomPercent}%
          </button>
        </BTTooltip>
      )}
      <MapCursorLocDisplay loc={cursorLoc} />

      {!showRealmOverview &&
        !showingFrontiers &&
        currentMap &&
        (connectedZones.north.length > 0 ||
          connectedZones.south.length > 0 ||
          connectedZones.west.length > 0 ||
          connectedZones.east.length > 0) && (
          <>
            {connectedZones.north.length > 0 && (
              <div className="pointer-events-none absolute top-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1 h-4   ">
                {connectedZones.north.map((z) => (
                  <BTTooltip
                    key={`north-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    tooltip={`Open ${z.ZoneName}`}
                  >
                    <button
                      className="pointer-events-auto px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                      onClick={() => onSelectMap(z)}
                    >
                      {z.ZoneName}
                    </button>
                  </BTTooltip>
                ))}
              </div>
            )}

            {connectedZones.south.length > 0 && (
              <div className="pointer-events-none absolute bottom-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1">
                {connectedZones.south.map((z) => (
                  <BTTooltip
                    key={`south-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    tooltip={`Open ${z.ZoneName}`}
                  >
                    <button
                      className="pointer-events-auto px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                      onClick={() => onSelectMap(z)}
                    >
                      {z.ZoneName}
                    </button>
                  </BTTooltip>
                ))}
              </div>
            )}

            {connectedZones.west.length > 0 && (
              <div className="pointer-events-none absolute top-0 bottom-0 left-0 z-[9998] flex flex-col items-start justify-center gap-2">
                {connectedZones.west.map((z) => (
                  <BTTooltip
                    key={`west-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    tooltip={`Open ${z.ZoneName}`}
                  >
                    <button
                      className="pointer-events-auto whitespace-nowrap text-base text-white mapShadow hover:bg-white/10 transition-colors py-1"
                      onClick={() => onSelectMap(z)}
                    >
                      <span
                        className="block"
                        style={{
                          writingMode: "vertical-rl",
                          transform: "rotate(180deg)",
                        }}
                      >
                        {z.ZoneName}
                      </span>
                    </button>
                  </BTTooltip>
                ))}
              </div>
            )}

            {connectedZones.east.length > 0 && (
              <div className="pointer-events-none absolute top-0 bottom-0 right-0 z-[9998] flex flex-col items-end justify-center gap-2">
                {connectedZones.east.map((z) => (
                  <BTTooltip
                    key={`east-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    tooltip={`Open ${z.ZoneName}`}
                  >
                    <button
                      className="pointer-events-auto whitespace-nowrap text-base text-white mapShadow hover:bg-white/10 transition-colors py-1"
                      onClick={() => onSelectMap(z)}
                    >
                      <span
                        className="block"
                        style={{ writingMode: "vertical-rl" }}
                      >
                        {z.ZoneName}
                      </span>
                    </button>
                  </BTTooltip>
                ))}
              </div>
            )}
          </>
        )}
    </div>
  );
};

export default SingleZoneMap;
