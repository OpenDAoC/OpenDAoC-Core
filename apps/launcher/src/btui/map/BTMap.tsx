import { useEffect, useMemo, useRef, useState } from "react";
import zoneData from "../../data/zone_data.json";
import { useWindowSettings } from "../hooks/useWindowSettings";
import { DEFAULT_MAP_SETTINGS } from "./mapSettings";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import { useInterval } from "../../hooks/useInterval";
import { requestDynamicMapUpdate } from "../api/player";
import { useCharacterChange } from "../hooks/useCharacterChange";
import { MapMarkerType } from "../components/MapMarker";
import { PlayerInfo } from "../api/player";
import RealmOverviewMap from "./RealmOverviewMap";
import { useMapPanZoom } from "./useMapPanZoom";
import { useMapWebsocket } from "./useMapWebsocket";
import LinkInChatButton from "../chat-links/LinkInChatButton";
import { signalRService } from "../../services/signalRService";
import { usePlayerPosition } from "../../hooks/usePlayerPosition";
import { applyLivePlayerCoordinates } from "./livePlayerMarker";
import { isValidZoneId } from "../../util";

interface BTMapProps {
  playerInfo?: PlayerInfo;
  onPlayerInfo?: (playerInfo: PlayerInfo) => void;
}

const noopRefetchQuests = async () => undefined;

const getFrontierMarkerTypes = new Set<MapMarkerType>([
  MapMarkerType.Keep,
  MapMarkerType.SupplyCamp,
  MapMarkerType.ScoutCamp,
  MapMarkerType.EnemyMark,
  MapMarkerType.MainPlayer,
  MapMarkerType.GroupMember,
  MapMarkerType.Gravestone,
]);

function BTMap({ playerInfo, onPlayerInfo }: BTMapProps) {
  const playerPosition = usePlayerPosition();
  const [mapPingContextMenu, setMapPingContextMenu] = useState<{
    left: number;
    top: number;
    zoneId: number;
    x: number;
    y: number;
    z?: number;
  } | null>(null);
  // Shares the map window's name settings so the two views stay consistent.
  const [{ showTownNames, showKeepNames, showDungeonNames }] =
    useWindowSettings("mapSettings", DEFAULT_MAP_SETTINGS);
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
      zoneId: isValidZoneId(playerInfo?.zoneId)
        ? playerInfo.zoneId
        : frontiersOverview.ZoneID,
    }),
    [frontiersOverview.ZoneID, playerInfo],
  );

  const { stateMarkers } = useMapWebsocket(
    () => {},
    noopRefetchQuests,
    noopRefetchQuests,
    (nextPlayerInfo) => {
      onPlayerInfo?.(nextPlayerInfo);
    },
  );

  const liveStateMarkers = useMemo(
    () => applyLivePlayerCoordinates(stateMarkers, allZones, playerPosition),
    [allZones, playerPosition, stateMarkers],
  );

  const mapMarkersToDraw = useMemo(
    () =>
      liveStateMarkers.filter((marker) => {
        if (!getFrontierMarkerTypes.has(marker.type)) {
          return false;
        }

        if (
          marker.type === MapMarkerType.MainPlayer ||
          marker.type === MapMarkerType.GroupMember
        ) {
          return true;
        }

        const zone = allZones.find((item) => item.ZoneID === marker.zoneId);
        return zone?.IsFrontiers === true;
      }),
    [allZones, liveStateMarkers],
  );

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
  } = useMapPanZoom({
    showRealmOverview: false,
    showingFrontiers: true,
    playerInfo: mapPlayerInfo,
    stateMarkers: liveStateMarkers,
    allZones,
    dragElementRef: innerTransformRef,
  });

  useEffect(() => {
    void signalRService.setWindowOpen("RealmWarMap", true).catch((error) => {
      console.warn("[Map] Failed to announce open map window", error);
    });

    return () => {
      void signalRService.setWindowOpen("RealmWarMap", false).catch((error) => {
        console.warn("[Map] Failed to announce closed map window", error);
      });
    };
  }, []);

  // This map is never remounted on a character switch, so without this the
  // mount-only effect above never fires again and previously-discovered
  // markers (e.g. bosses) for the character we switched back to never get
  // re-synced from the server.
  useCharacterChange(() => {
    requestDynamicMapUpdate(true);
  });

  useInterval(() => {
    requestDynamicMapUpdate();
  }, 5000);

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
    setMapPingContextMenu({
      left: Math.max(8, Math.min(ping.menuX ?? 120, 404)),
      top: Math.max(8, Math.min(ping.menuY ?? 120, 538)),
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
    await signalRService.sendMapPing(ping);
  };

  return (
    <div
      className="relative h-[588px] w-[588px] overflow-hidden border border-black/60 bg-black/45"
      onClick={() => setMapPingContextMenu(null)}
    >
      <RealmOverviewMap
        showingFrontiers
        playerInfo={mapPlayerInfo}
        allZones={allZones}
        mapMarkersToDraw={mapMarkersToDraw}
        showTownNames={showTownNames as boolean}
        showKeepNames={showKeepNames as boolean}
        showDungeonNames={showDungeonNames as boolean}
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
        animateMapTo={animateMapTo}
        innerTransformRef={innerTransformRef}
        onPingToGroup={showMapPingContextMenu}
      />
      {mapPingContextMenu && (
        <div
          className="absolute z-[99999] min-w-[176px] border border-neutral-700 bg-black/95 p-1 text-btgold shadow-[0_8px_20px_rgba(0,0,0,0.55)]"
          style={{ left: mapPingContextMenu.left, top: mapPingContextMenu.top }}
          onClick={(event) => event.stopPropagation()}
          onContextMenu={(event) => event.preventDefault()}
        >
          <LinkInChatButton
            request={{
              kind: "location",
              zoneId: mapPingContextMenu.zoneId,
              x: mapPingContextMenu.x,
              y: mapPingContextMenu.y,
              z: mapPingContextMenu.z,
            }}
          />
          <button
            className="flex h-[30px] w-full items-center justify-start gap-2 px-2 text-left text-[14px] leading-[18px] hover:bg-white/10"
            onClick={() => void sendMapPingToGroup()}
          >
            <img
              src="/client/maps/objects/map_ping_marker_96.webp"
              alt=""
              className="h-[20px] w-[20px] object-contain"
              draggable={false}
            />
            Ping to Group
          </button>
        </div>
      )}
    </div>
  );
}

export default BTMap;
