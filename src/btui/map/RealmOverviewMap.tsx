import { useRef, useState } from "react";
import regionData from "../../data/region_data.json";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import UIMapMarker, {
  MapMarkerType,
  serviceMarkerTypes,
} from "../components/MapMarker";
import LazyZoneImage from "./LazyZoneImage";
import { CursorLoc, MapCursorLocDisplay } from "./MapCursorLoc";

interface RealmOverviewMapProps {
  showingFrontiers: boolean;
  playerInfo: any;
  allZones: MapZone[];
  mapMarkersToDraw: MapMarker[];
  currentMap: MapZone | undefined;
  mapTransform: { x: number; y: number; scale: number };
  isDragging: boolean;
  onSelectMap: (map: MapZone) => void;
  onSelectMarker: (marker: MapMarker) => void;
  dragDistance: number;
  handleMouseDown: (e: React.MouseEvent) => void;
  handleMouseMove: (e: React.MouseEvent) => void;
  handleMouseUp: () => void;
  handleMouseLeave: () => void;
  handleWheel: (e: React.WheelEvent) => void;
  focusedMarkerId?: string | null;
  setMapTransform: React.Dispatch<
    React.SetStateAction<{ x: number; y: number; scale: number }>
  >;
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
}

const RealmOverviewMap: React.FC<RealmOverviewMapProps> = ({
  showingFrontiers,
  playerInfo,
  allZones,
  mapMarkersToDraw,
  currentMap,
  mapTransform,
  isDragging,
  onSelectMap,
  onSelectMarker,
  dragDistance,
  handleMouseDown,
  handleMouseMove,
  handleMouseUp,
  handleMouseLeave,
  handleWheel,
  focusedMarkerId,
  setMapTransform,
  onPingToGroup,
}) => {
  const mapContainerRef = useRef<HTMLDivElement>(null);
  const [cursorLoc, setCursorLoc] = useState<CursorLoc | null>(null);

  if (!playerInfo?.realm) {
    return <div>You are realm 0, no map found</div>;
  }

  // Use regionName (what the player sees in the top-left button) as the source
  // of truth. Deriving from zone data is unreliable because frontier/RvR zones
  // have Realm=0, which causes the fallback to the player's home realm.
  const realmToShow = playerInfo.regionName
    ? Number(
        Object.keys(regionData).find(
          (key) =>
            (regionData[key as keyof typeof regionData] as any).RegionName ===
            playerInfo.regionName,
        ),
      ) || playerInfo.realm
    : playerInfo.realm;

  const playerRegion =
    regionData[realmToShow.toString() as keyof typeof regionData];

  const playerRegionData = playerRegion.Zones;
  for (let key of Object.keys(regionData)) {
    for (
      let i = 0;
      i < regionData[key as keyof typeof regionData].Zones.length;
      i++
    ) {
      const rr: any = regionData[key as keyof typeof regionData].Zones[i];
      rr.Realm = parseInt(key);
    }
  }
  const zonesToShow = showingFrontiers ? allZones : playerRegionData;

  const minX = Math.min(...zonesToShow.map((zone) => zone.OffsetX));
  const maxX = Math.max(...zonesToShow.map((zone) => zone.OffsetX));
  const minY = Math.min(...zonesToShow.map((zone) => zone.OffsetY));
  const maxY = Math.max(...zonesToShow.map((zone) => zone.OffsetY));

  console.log(
    `minX ${minX}, maxX ${maxX}, minY ${minY}, maxY ${maxY}`,
    mapTransform,
  );
  const padding = 0;
  const baseScale = 588 / 8;

  const transformX = (x: number) => padding + (x - minX) * baseScale;
  const transformY = (y: number) => padding + (y - minY) * baseScale;

  const transform = (zone: any) => {
    let x = transformX(zone.OffsetX);
    let y = transformY(zone.OffsetY);
    if (showingFrontiers && zone.Realm === 1) {
      x = x - 100;
    }
    if (showingFrontiers && zone.Realm === 2) {
      x = x + 200;
      y = y - 4000;
    }
    if (showingFrontiers && zone.Realm === 3) {
      x = x + 3200;
    }
    if (showingFrontiers && zone.ZoneName === "Thidranki") {
      x = x - 700;
      y = y - 3500;
    }
    return { x, y };
  };

  const getCursorLocFromOverviewPixel = (
    pixelX: number,
    pixelY: number,
  ): (CursorLoc & { zoneId: number }) | null => {
    const worldX = (pixelX - mapTransform.x) / mapTransform.scale;
    const worldY = (pixelY - mapTransform.y) / mapTransform.scale;
    const zoneSize = 588;

    for (const zone of zonesToShow) {
      if (showingFrontiers && !(zone as any).IsFrontiers) {
        continue;
      }

      const transformZone = transform(zone);
      const localX = worldX - transformZone.x;
      const localY = worldY - transformZone.y;

      if (
        localX >= 0 &&
        localY >= 0 &&
        localX <= zoneSize &&
        localY <= zoneSize
      ) {
        return {
          zoneId: zone.ZoneID,
          x: (localX / zoneSize) * 65536,
          y: (localY / zoneSize) * 65536,
        };
      }
    }

    return null;
  };

  const handleMapContextMenu = (event: React.MouseEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();
    if (!onPingToGroup) return;

    const rect = mapContainerRef.current?.getBoundingClientRect();
    if (!rect) return;
    const localX = event.clientX - rect.left;
    const localY = event.clientY - rect.top;

    const loc = getCursorLocFromOverviewPixel(localX, localY);
    if (!loc) return;

    onPingToGroup({
      zoneId: loc.zoneId,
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
      ref={mapContainerRef}
      className="w-[588px] h-[588px] overflow-hidden cursor-grab"
      style={{ position: "relative" }}
      onMouseDown={(event) => {
        if (event.button === 2) {
          return;
        }
        handleMouseDown(event);
      }}
      onMouseDownCapture={(event) => {
        if (event.button !== 2) return;
        handleMapContextMenu(event);
      }}
      onMouseMove={(event) => {
        handleMouseMove(event);
        const rect = event.currentTarget.getBoundingClientRect();
        setCursorLoc(
          getCursorLocFromOverviewPixel(
            event.clientX - rect.left,
            event.clientY - rect.top,
          ),
        );
      }}
      onMouseUp={handleMouseUp}
      onMouseLeave={() => {
        handleMouseLeave();
        setCursorLoc(null);
      }}
      onWheel={handleWheel}
      onContextMenu={handleMapContextMenu}
      onContextMenuCapture={handleMapContextMenu}
    >
      <div
        className="absolute bg-transparent"
        style={{
          width: "100%",
          height: "100%",
          transform: `translate(${mapTransform.x}px, ${mapTransform.y}px) scale(${mapTransform.scale})`,
          transformOrigin: "0 0",
          transition: isDragging ? "none" : "transform 0.1s ease-out",
          cursor: isDragging ? "grabbing" : "grab",
        }}
      >
        {zonesToShow.map((zone: any) => {
          if (showingFrontiers && !zone.IsFrontiers) {
            return null;
          }
          let transformZone = transform(zone);
          let x = transformZone.x;
          let y = transformZone.y;

          let zoneIdStr = zone.ZoneID.toString();
          if (zone.ZoneID < 10) {
            zoneIdStr = "00" + zoneIdStr;
          } else if (zone.ZoneID < 100) {
            zoneIdStr = "0" + zoneIdStr;
          }
          const zoneImageUrl = `https://blackthorn-daoc.com/maps/zone${zoneIdStr}_2048.webp`; ///client/maps/zone${zoneIdStr}_2048.jpg`;

          const zoneSize = 588;
          return (
            <div
              key={zone.ZoneID}
              className="absolute overflow-hidden cursor-pointer transition-all hover:brightness-110"
              style={{
                left: `${x}px`,
                top: `${y}px`,
                width: `${zoneSize}px`,
                height: `${zoneSize}px`,
                zIndex: 0,
                border: "none",
                outline: "none",
              }}
              title={zone.ZoneName}
              onClick={(e) => {
                e.stopPropagation();

                if (dragDistance < 5) {
                  onSelectMap({
                    ZoneID: zone.ZoneID,
                    RegionID: playerRegion.RegionID,
                    ZoneName: zone.ZoneName,
                    Realm: playerInfo?.realm || 0,
                    color: "#FFFFFF",
                    IsFrontiers: zone.IsFrontiers || false,
                    ZoneType: "normal",
                    OffsetX: zone.OffsetX,
                    OffsetY: zone.OffsetY,
                  });
                }
              }}
              onContextMenu={handleMapContextMenu}
              onContextMenuCapture={handleMapContextMenu}
            >
              <LazyZoneImage
                zoneImageUrl={zoneImageUrl}
                zoneName={zone.ZoneName}
                className="w-full h-full"
                style={{
                  backgroundSize: "cover",
                  backgroundPosition: "center",
                  border: "none",
                }}
              />
            </div>
          );
        })}

        {mapMarkersToDraw
          .filter((marker) => {
            const zone = allZones.find((zone) => zone.ZoneID === marker.zoneId);
            if (
              (showingFrontiers || currentMap?.ZoneName === "Frontiers") &&
              !zone?.IsFrontiers
            ) {
              //return null;
            }

            return zone !== undefined;
          })
          .map((marker) => {
            const zone = allZones.find((zone) => zone.ZoneID === marker.zoneId);
            if (!zone) {
              return null;
            }

            let transformZone = transform(zone);
            let zoneX = transformZone.x;
            let zoneY = transformZone.y;
            const zoneW =
              marker.zoneWidth && marker.zoneWidth > 0
                ? marker.zoneWidth
                : 65536;
            const zoneH =
              marker.zoneHeight && marker.zoneHeight > 0
                ? marker.zoneHeight
                : 65536;
            const relativeX = marker.x / zoneW;
            const relativeY = marker.y / zoneH;

            const zoneSize = Math.max(60, baseScale * 8);
            const adjustedX = zoneX + relativeX * zoneSize;
            const adjustedY = zoneY + relativeY * zoneSize;

            const width =
              marker.type === MapMarkerType.MainPlayer
                ? 120
                : marker.type === MapMarkerType.GroupMember
                  ? 32
                  : marker.type === MapMarkerType.Keep
                    ? 52
                    : marker.type === MapMarkerType.SupplyCamp ||
                        marker.type === MapMarkerType.ScoutCamp
                      ? 48
                      : serviceMarkerTypes.has(marker.type)
                        ? 28
                        : 40;
            const adjustedMarker = {
              ...marker,
              x: (adjustedX * zoneW) / 588,
              y: (adjustedY * zoneH) / 588,
            };

            return (
              <div
                className="z-[5000] relative"
                key={`realm-overview-${marker.id}`}
              >
                <UIMapMarker
                  currentMap={currentMap}
                  marker={adjustedMarker}
                  setSelectedMarker={() => onSelectMarker(marker)}
                  width={width}
                  isFocused={marker.id === focusedMarkerId}
                />
              </div>
            );
          })}
      </div>

      <div className="absolute bottom-4 right-4 flex flex-col space-y-2 z-20">
        <button
          className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
          onClick={() =>
            setMapTransform((prev) => ({
              ...prev,
              scale: Math.min(5, prev.scale * 1.2),
            }))
          }
        >
          +
        </button>
        <button
          className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
          onClick={() =>
            setMapTransform((prev) => ({
              ...prev,
              scale: Math.max(0.5, prev.scale / 1.2),
            }))
          }
        >
          -
        </button>
        <button
          className="bg-gray-800 text-white w-8 h-8 rounded-md flex items-center justify-center hover:bg-gray-700"
          onClick={() => setMapTransform({ x: 0, y: 0, scale: 1.5 })}
          title="Reset View"
        >
          ↺
        </button>
      </div>
      <MapCursorLocDisplay
        loc={cursorLoc}
        className="bottom-[10px] right-[56px]"
      />
    </div>
  );
};

export default RealmOverviewMap;
