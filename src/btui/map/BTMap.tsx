import { useEffect, useMemo } from "react";
import zoneData from "../../data/zone_data.json";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import { useInterval } from "../../hooks/useInterval";
import { requestDynamicMapUpdate } from "../api/player";
import { MapMarkerType } from "../components/MapMarker";
import { PlayerInfo } from "../api/player";
import RealmOverviewMap from "./RealmOverviewMap";
import { useMapPanZoom } from "./useMapPanZoom";
import { useMapWebsocket } from "./useMapWebsocket";

interface BTMapProps {
  playerInfo?: PlayerInfo;
  onPlayerInfo?: (playerInfo: PlayerInfo) => void;
}

const noopRefetchQuests = async () => undefined;

const getFrontierMarkerTypes = new Set<MapMarkerType>([
  MapMarkerType.Keep,
  MapMarkerType.MainPlayer,
  MapMarkerType.Gravestone,
]);

function BTMap({ playerInfo, onPlayerInfo }: BTMapProps) {
  const allZones = zoneData as MapZone[];
  const frontiersOverview = useMemo<MapZone>(
    () => ({
      ZoneID: 0,
      RegionID: 0,
      ZoneName: "Overview",
      Realm: playerInfo?.realm || 1,
      OffsetX: 0,
      OffsetY: 0,
      IsFrontiers: true,
      ZoneType: "frontiers",
    }),
    [playerInfo?.realm],
  );

  const mapPlayerInfo = useMemo(
    () => ({
      ...playerInfo,
      realm: playerInfo?.realm || 1,
      zoneId: playerInfo?.zoneId || frontiersOverview.ZoneID,
    }),
    [frontiersOverview.ZoneID, playerInfo],
  );

  const { stateMarkers } = useMapWebsocket(
    () => {},
    noopRefetchQuests,
    (nextPlayerInfo) => {
      onPlayerInfo?.(nextPlayerInfo);
    },
  );

  const mapMarkersToDraw = useMemo(
    () =>
      stateMarkers.filter((marker) => {
        if (!getFrontierMarkerTypes.has(marker.type)) {
          return false;
        }

        if (marker.type === MapMarkerType.MainPlayer) {
          return true;
        }

        const zone = allZones.find((item) => item.ZoneID === marker.zoneId);
        return zone?.IsFrontiers === true;
      }),
    [allZones, stateMarkers],
  );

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
  } = useMapPanZoom({
    showRealmOverview: false,
    showingFrontiers: true,
    playerInfo: mapPlayerInfo,
    stateMarkers,
    allZones,
  });

  useEffect(() => {
    requestDynamicMapUpdate(true);
  }, []);

  useInterval(() => {
    requestDynamicMapUpdate();
  }, 5000);

  return (
    <div className="h-[588px] w-[588px] overflow-hidden border border-black/60 bg-black/45">
      <RealmOverviewMap
        showingFrontiers
        playerInfo={mapPlayerInfo}
        allZones={allZones}
        mapMarkersToDraw={mapMarkersToDraw}
        currentMap={frontiersOverview}
        mapTransform={mapTransform}
        isDragging={isDragging}
        onSelectMap={() => {}}
        onSelectMarker={() => {}}
        dragDistance={dragDistance}
        handleMouseDown={handleMouseDown}
        handleMouseMove={handleMouseMove}
        handleMouseUp={handleMouseUp}
        handleMouseLeave={handleMouseLeave}
        handleWheel={handleWheel}
        setMapTransform={setMapTransform}
      />
    </div>
  );
}

export default BTMap;
