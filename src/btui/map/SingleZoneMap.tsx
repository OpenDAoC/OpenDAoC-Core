import { useEffect, useState } from "react";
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
import FogOfWarOverlay from "./FogOfWarOverlay";
import {
  getLocFromSingleZonePixel,
  MapCursorLocDisplay,
  CursorLoc,
} from "./MapCursorLoc";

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
  mapMarkersToDraw: MapMarker[];
  onSelectMarker: (marker: MapMarker) => void;
  quests: any;
  selectedQuest: any;
  questMapMarkers: MapMarker[];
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
}

const SingleZoneMap: React.FC<SingleZoneMapProps> = ({
  currentMap,
  showAreaRegions,
  showAreaLabels,
  mapMarkersToDraw,
  onSelectMarker,
  quests,
  selectedQuest,
  questMapMarkers,
  focusedMarkerId,
  connectedZones,
  onSelectMap,
  showRealmOverview,
  showingFrontiers,
  onPingToGroup,
  highlightedNamedPolygonIds,
}) => {
  const [cursorLoc, setCursorLoc] = useState<CursorLoc | null>(null);
  const playerMarker = mapMarkersToDraw.find(
    (m) => m.type === MapMarkerType.MainPlayer,
  );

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
        return 58;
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
    const loc = getLocFromSingleZonePixel(
      localX,
      localY,
      currentMap,
      playerMarker,
    );
    if (!loc) return;

    onPingToGroup({
      zoneId: currentMap.ZoneID,
      x: loc.x,
      y: loc.y,
      clientX: event.clientX,
      clientY: event.clientY,
      menuX: localX,
      menuY: localY,
    });
  };

  return (
    <div
      className="w-[588px] h-[588px] "
      style={{
        backgroundImage: `url('${MAP_BASE_URL}/${getCurrentMapFileName()}.webp')`,
        backgroundSize: "cover",
        position: "relative",
        backgroundColor: "black",
        overflow: "hidden",
      }}
      onMouseMove={(event) => {
        const rect = event.currentTarget.getBoundingClientRect();
        const cssScale = rect.width / event.currentTarget.offsetWidth;
        setCursorLoc(
          getLocFromSingleZonePixel(
            (event.clientX - rect.left) / cssScale,
            (event.clientY - rect.top) / cssScale,
            currentMap,
            playerMarker,
          ),
        );
      }}
      onMouseLeave={() => setCursorLoc(null)}
      onMouseDownCapture={(event) => {
        if (event.button !== 2) return;
        handleMapContextMenu(event);
      }}
      onContextMenu={handleMapContextMenu}
      onContextMenuCapture={handleMapContextMenu}
    >
      {isAreaRegionsEnabled && showAreaRegions && currentMap && (
        <AreaRegions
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

      {mapMarkersToDraw.map((marker) => (
        <UIMapMarker
          key={marker.id}
          currentMap={currentMap}
          marker={marker}
          setSelectedMarker={() => onSelectMarker(marker)}
          width={getMarkerWidth(marker)}
          isFocused={marker.id === focusedMarkerId}
        />
      ))}
      <MapHeatmap
        quests={quests}
        currentMap={currentMap}
        selectedQuest={selectedQuest}
        questMapMarkers={questMapMarkers}
      />
      <FogOfWarOverlay
        currentMap={currentMap}
        playerZoneX={playerMarker?.x}
        playerZoneY={playerMarker?.y}
        playerZoneWidth={playerMarker?.zoneWidth}
        playerZoneHeight={playerMarker?.zoneHeight}
        playerMapAreaX={playerMarker?.mapAreaX}
        playerMapAreaY={playerMarker?.mapAreaY}
        playerMapAreaWidth={playerMarker?.mapAreaWidth}
        playerMapAreaHeight={playerMarker?.mapAreaHeight}
        highlightedPolygonIds={highlightedNamedPolygonIds}
      />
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
