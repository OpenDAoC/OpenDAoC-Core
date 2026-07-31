import { useEffect, useLayoutEffect, useMemo, useState } from "react";
import areDataMid from "../../data/areadata_mid.json";
import zoneData from "../../data/zone_data.json";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import UIMapMarker, {
  MapMarkerType,
  serviceMarkerTypes,
} from "../components/MapMarker";
import AreaRegions from "../components/AreaRegions";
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
import { buildTownClusters } from "./townClustering";
import TownClusterOverlay from "./TownClusterOverlay";

const MAP_BASE_URL = "https://blackthorn-daoc.com/maps";
const formatZoneMapFileName = (zoneId: number) =>
  `zone${zoneId.toString().padStart(3, "0")}_2048`;

const PRELOADED_ZONE_MAP_URLS = Array.from(
  new Set(zoneData.map((zone) => zone.ZoneID)),
).map((zoneId) => `${MAP_BASE_URL}/${formatZoneMapFileName(zoneId)}.webp`);

interface SingleZoneMapProps {
  currentMap: MapZone | undefined;
  showAreaRegions: boolean;
  showAreaLabels: boolean;
  groupTownMarkers: boolean;
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
  mapMarkersToDraw: MapMarker[];
  onSelectMarker: (marker: MapMarker) => void;
  selectedQuest: any;
  heatmapMarkers: MapMarker[];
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
  groupTownMarkers,
  showTownNames,
  showKeepNames,
  showDungeonNames,
  mapMarkersToDraw,
  onSelectMarker,
  selectedQuest,
  heatmapMarkers,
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
  const [cursorLoc, setCursorLoc] = useState<CursorLoc | null>(null);
  const [openTownClusterId, setOpenTownClusterId] = useState<string | null>(
    null,
  );
  const playerMarker = mapMarkersToDraw.find(
    (m) => m.type === MapMarkerType.MainPlayer,
  );
  const markerSizeScale =
    mapTransform.scale > 1 ? 1 - (1 - 1 / mapTransform.scale) * 0.2 : 1;
  const zoomPercent = Math.round(mapTransform.scale * 100);
  const showZoomReset = Math.abs(mapTransform.scale - 1) > 0.005;

  const { visibleMarkers, clusters } = useMemo(
    () =>
      groupTownMarkers
        ? buildTownClusters(mapMarkersToDraw, currentMap, {
            focusedMarkerId,
            selectedQuestId: selectedQuest?.id,
          })
        : { visibleMarkers: mapMarkersToDraw, clusters: [] },
    [
      groupTownMarkers,
      mapMarkersToDraw,
      currentMap,
      focusedMarkerId,
      selectedQuest?.id,
    ],
  );

  // Panning shouldn't drag an open ring around with the cursor, and a zone
  // change or a toggle invalidates whichever town was open.
  useEffect(() => {
    if (isDragging) setOpenTownClusterId(null);
  }, [isDragging]);

  useEffect(() => {
    setOpenTownClusterId(null);
  }, [currentMap?.ZoneID, groupTownMarkers]);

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
    PRELOADED_ZONE_MAP_URLS.forEach((href) => {
      const existingLink = document.head.querySelector<HTMLLinkElement>(
        `link[rel="preload"][as="image"][href="${href}"]`,
      );

      if (existingLink) {
        return;
      }

      const preloadLink = document.createElement("link");
      preloadLink.rel = "preload";
      preloadLink.as = "image";
      preloadLink.type = "image/webp";
      preloadLink.href = href;
      document.head.appendChild(preloadLink);
    });
  }, []);

  const getCurrentMapFileName = () => {
    if (!currentMap) {
      console.error("[SingleZoneMap] No current map found");
      return "";
    }
    return formatZoneMapFileName(currentMap.ZoneID);
  };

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
        setCursorLoc(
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
        setCursorLoc(null);
      }}
      onClick={(event) => {
        // Markers stop their own clicks, so anything reaching here is empty map.
        if (event.button !== 0 || dragDistance >= 5) return;
        onClearSelection?.();
      }}
      onWheel={handleWheel}
      onMouseDownCapture={(event) => {
        if (event.button !== 2) return;
        handleMapContextMenu(event);
      }}
      onContextMenu={handleMapContextMenu}
      onContextMenuCapture={handleMapContextMenu}
    >
      <div
        ref={innerTransformRef}
        className={`absolute left-0 top-0 h-full w-full ${
          isDragging ? "cursor-grabbing" : "cursor-grab"
        }`}
        style={{
          backgroundImage: `url('${MAP_BASE_URL}/${getCurrentMapFileName()}.webp')`,
          backgroundSize: "cover",
          transform: innerTransformRef
            ? undefined
            : `translate3d(${mapTransform.x}px, ${mapTransform.y}px, 0) scale(${mapTransform.scale})`,
          transformOrigin: "0 0",
          willChange: "transform",
        }}
        onMouseDown={(event) => {
          if (event.button === 2) return;
          event.preventDefault();
          event.stopPropagation();
          event.nativeEvent.stopImmediatePropagation();
          handleMouseDown(event);
        }}
      >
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

        {visibleMarkers.map((marker) => (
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
        {clusters.map((cluster) => (
          <TownClusterOverlay
            key={`town-cluster-${cluster.town.id}`}
            cluster={cluster}
            isOpen={openTownClusterId === cluster.town.id}
            currentMap={currentMap}
            sizeScale={markerSizeScale}
            townWidth={getMarkerWidth(cluster.town) * markerSizeScale}
            onOpen={() => {
              if (!isDragging) setOpenTownClusterId(cluster.town.id);
            }}
            onClose={() => setOpenTownClusterId(null)}
            onSelectMarker={onSelectMarker}
            onSelectTown={onSelectMarker}
          />
        ))}
        <MapHeatmap
          key="map-heatmap"
          currentMap={currentMap}
          markers={heatmapMarkers}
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
      </div>
      {showZoomReset && (
        <button
          type="button"
          className="absolute bottom-[30px] right-[6px] z-[10000] w-fit whitespace-nowrap border border-neutral-700 bg-black/85 px-2 py-[2px] font-mono text-[12px] leading-[16px] text-btgold shadow-[0_0_0_1px_rgba(0,0,0,0.85),0_2px_8px_rgba(0,0,0,0.8)] hover:border-neutral-500 hover:bg-neutral-900"
          title="Reset zoom to 100%"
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
              <div className="absolute top-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1 h-4   ">
                {connectedZones.north.map((z) => (
                  <button
                    key={`north-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    className="px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                    onClick={() => onSelectMap(z)}
                    title={`Open ${z.ZoneName}`}
                  >
                    {z.ZoneName}
                  </button>
                ))}
              </div>
            )}

            {connectedZones.south.length > 0 && (
              <div className="absolute bottom-0 left-0 right-0 z-[9998] flex items-center justify-center gap-2 px-1">
                {connectedZones.south.map((z) => (
                  <button
                    key={`south-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    className="px-3 py-1 text-base text-white  mapShadow hover:bg-white/10 transition-colors"
                    onClick={() => onSelectMap(z)}
                    title={`Open ${z.ZoneName}`}
                  >
                    {z.ZoneName}
                  </button>
                ))}
              </div>
            )}

            {connectedZones.west.length > 0 && (
              <div className="absolute top-0 bottom-0 left-0 z-[9998] flex flex-col items-start justify-center gap-2">
                {connectedZones.west.map((z) => (
                  <button
                    key={`west-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    className="text-base text-white  mapShadow hover:bg-white/10 transition-colors px-1 [writing-mode:vertical-rl] [text-orientation:sideways] rotate-180"
                    onClick={() => onSelectMap(z)}
                    title={`Open ${z.ZoneName}`}
                  >
                    {z.ZoneName}
                  </button>
                ))}
              </div>
            )}

            {connectedZones.east.length > 0 && (
              <div className="absolute top-0 bottom-0 right-0 z-[9998] flex flex-col items-end justify-center gap-2">
                {connectedZones.east.map((z) => (
                  <button
                    key={`east-zone-${currentMap.ZoneID}-${z.ZoneID}`}
                    className="text-base text-white  mapShadow  hover:bg-white/10 transition-colors px-1 [writing-mode:vertical-rl] [text-orientation:sideways]"
                    onClick={() => onSelectMap(z)}
                    title={`Open ${z.ZoneName}`}
                  >
                    {z.ZoneName}
                  </button>
                ))}
              </div>
            )}
          </>
        )}
    </div>
  );
};

export default SingleZoneMap;
