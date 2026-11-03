import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import regionData from "../../data/region_data.json";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import UIMapMarker, {
  MapMarkerType,
  serviceMarkerTypes,
} from "../components/MapMarker";
import LazyZoneImage from "./LazyZoneImage";
import { OVERVIEW_MARKER_LABEL_MIN_ZOOM } from "./MapConstants";
import { isMarkerNameVisible } from "./markerSettings";
import { CursorLoc, MapCursorLocDisplay } from "./MapCursorLoc";
import { BTTooltip } from "../design-system";

interface RealmOverviewMapProps {
  showingFrontiers: boolean;
  playerInfo: any;
  overviewRealm?: number;
  overviewFrontiersOnly?: boolean;
  allZones: MapZone[];
  mapMarkersToDraw: MapMarker[];
  showTownNames: boolean;
  showKeepNames: boolean;
  showDungeonNames: boolean;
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
  animateMapTo?: (target: { x: number; y: number; scale: number }) => void;
  /** Ref forwarded to the inner transform div. When provided, the parent hook
   *  writes drag transforms directly to the DOM, bypassing React re-renders. */
  innerTransformRef?: React.RefObject<HTMLDivElement | null>;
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
  onClearSelection?: () => void;
}

const RealmOverviewMap: React.FC<RealmOverviewMapProps> = ({
  showingFrontiers,
  playerInfo,
  overviewRealm,
  overviewFrontiersOnly,
  allZones,
  mapMarkersToDraw,
  showTownNames,
  showKeepNames,
  showDungeonNames,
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
  animateMapTo,
  innerTransformRef,
  onPingToGroup,
  onClearSelection,
}) => {
  const mapContainerRef = useRef<HTMLDivElement>(null);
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
  const markerSizeScale =
    mapTransform.scale > 1 ? 1 - (1 - 1 / mapTransform.scale) * 0.2 : 1;
  // A whole realm is on screen at the default fit, where names would overlap
  // into noise. They come in once the view is tight enough to read them.
  const zoomAllowsLabels = mapTransform.scale >= OVERVIEW_MARKER_LABEL_MIN_ZOOM;

  const getRegionEntryForZone = (zoneId: number) =>
    Object.entries(regionData as Record<string, any>).find(([, region]) =>
      (region?.Zones ?? []).some((zone: any) => zone.ZoneID === zoneId),
    );

  const getRealmForZone = (zone: MapZone): number => {
    if (zone.Realm > 0) {
      return zone.Realm;
    }

    const regionEntry = getRegionEntryForZone(zone.ZoneID);
    const realm = Number(regionEntry?.[0]);
    return Number.isFinite(realm) ? realm : zone.Realm;
  };

  const getRegionIdForRealm = (realm: number): number | undefined =>
    (regionData as Record<string, any>)[String(realm)]?.RegionID;

  const buildSelectedMapZone = (zone: MapZone): MapZone => {
    const canonicalZone =
      allZones.find((item) => item.ZoneID === zone.ZoneID) ?? zone;
    const realm = getRealmForZone(canonicalZone);
    const isFrontiers = canonicalZone.IsFrontiers ?? zone.IsFrontiers ?? false;

    return {
      ...canonicalZone,
      ZoneID: zone.ZoneID,
      RegionID:
        canonicalZone.RegionID ??
        zone.RegionID ??
        getRegionIdForRealm(realm) ??
        0,
      ZoneName: zone.ZoneName,
      Realm: realm,
      color: "#FFFFFF",
      IsFrontiers: isFrontiers,
      ZoneType:
        canonicalZone.ZoneType ??
        zone.ZoneType ??
        (isFrontiers ? "frontiers" : "normal"),
      OffsetX: zone.OffsetX,
      OffsetY: zone.OffsetY,
    };
  };

  // ── Zone layout (memoized — only recomputes when realm/zones change, not on
  //    every mapTransform update). allZones already carries Realm from JSON so
  //    we no longer mutate regionData on every render.
  const { zonesToShow, minX, minY, baseScale, zoneLayouts } = useMemo(() => {
    const baseScale = 588 / 8;

    const realmToShow = overviewRealm
      ? overviewRealm
      : playerInfo?.regionName
        ? Number(
            Object.keys(regionData).find(
              (key) =>
                (regionData[key as keyof typeof regionData] as any)
                  .RegionName === playerInfo.regionName,
            ),
          ) ||
          playerInfo?.realm ||
          1
        : playerInfo?.realm || 1;

    const playerRegion =
      regionData[realmToShow.toString() as keyof typeof regionData];

    // Build playerRegionData with Realm tag — immutable, no side-effects on
    // imported data (the old mutation loop caused bugs + wasted every render).
    const playerRegionZones: any[] = playerRegion
      ? playerRegion.Zones.map((zone: any) => ({ ...zone, Realm: realmToShow }))
      : [];
    const playerRegionData = overviewFrontiersOnly
      ? playerRegionZones.filter((zone: any) => zone.IsFrontiers)
      : playerRegionZones;

    const zonesToShow: any[] = showingFrontiers ? allZones : playerRegionData;

    const minX = zonesToShow.length
      ? Math.min(...zonesToShow.map((z) => z.OffsetX))
      : 0;
    const minY = zonesToShow.length
      ? Math.min(...zonesToShow.map((z) => z.OffsetY))
      : 0;

    const computePos = (zone: any) => {
      let x = (zone.OffsetX - minX) * baseScale;
      let y = (zone.OffsetY - minY) * baseScale;
      if (showingFrontiers && zone.Realm === 1) x -= 100;
      if (showingFrontiers && zone.Realm === 2) {
        x += 200;
        y -= 4000;
      }
      if (showingFrontiers && zone.Realm === 3) x += 3200;
      if (showingFrontiers && zone.ZoneName === "Thidranki") {
        x -= 700;
        y -= 3500;
      }
      return { x, y };
    };

    const zoneLayouts = zonesToShow.map((zone: any) => {
      const { x, y } = computePos(zone);
      const idStr = String(zone.ZoneID).padStart(3, "0");
      return {
        zone,
        x,
        y,
        imageUrl: `https://blackthorn-daoc.com/maps/zone${idStr}_2048.webp`,
      };
    });

    return { zonesToShow, minX, minY, baseScale, zoneLayouts };
  }, [
    allZones,
    showingFrontiers,
    overviewRealm,
    overviewFrontiersOnly,
    playerInfo?.realm,
    playerInfo?.regionName,
  ]);

  if (!playerInfo?.realm) {
    return <div>You are realm 0, no map found</div>;
  }

  // transform() is only used in event-handler helpers (getCursorLocFromOverviewPixel).
  // It's cheap to recreate and needs fresh minX/minY from the memo above.
  const transform = (zone: any) => {
    let x = (zone.OffsetX - minX) * baseScale;
    let y = (zone.OffsetY - minY) * baseScale;
    if (showingFrontiers && zone.Realm === 1) x -= 100;
    if (showingFrontiers && zone.Realm === 2) {
      x += 200;
      y -= 4000;
    }
    if (showingFrontiers && zone.Realm === 3) x += 3200;
    if (showingFrontiers && zone.ZoneName === "Thidranki") {
      x -= 700;
      y -= 3500;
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
    const cssScale = rect.width / event.currentTarget.offsetWidth || 1;
    const localX = (event.clientX - rect.left) / cssScale;
    const localY = (event.clientY - rect.top) / cssScale;

    const loc = getCursorLocFromOverviewPixel(localX, localY);
    if (!loc) return;

    onPingToGroup({
      zoneId: loc.zoneId,
      x: loc.x,
      y: loc.y,
      clientX: event.clientX,
      clientY: event.clientY,
      menuX: event.clientX - rect.left,
      menuY: event.clientY - rect.top,
    });
  };

  // When innerTransformRef is provided the hook owns the transform via direct
  // DOM writes. We must NOT also write it via the React style prop — otherwise
  // any re-render (e.g. a marker WebSocket update mid-drag) would overwrite the
  // live drag position with the stale mapTransform state, causing a snap-back.
  // useLayoutEffect fires only when mapTransform state actually changes (after
  // drag/momentum/zoom settle), so it never clobbers in-flight animations.
  useLayoutEffect(() => {
    if (innerTransformRef?.current) {
      innerTransformRef.current.style.transform = `translate3d(${mapTransform.x}px, ${mapTransform.y}px, 0) scale(${mapTransform.scale})`;
    }
    // mapTransform is an object — new reference on every state update, which
    // is exactly when we want to re-sync the DOM.
  }, [mapTransform]); // eslint-disable-line react-hooks/exhaustive-deps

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
        const cssScale = rect.width / event.currentTarget.offsetWidth || 1;
        scheduleCursorLoc(
          getCursorLocFromOverviewPixel(
            (event.clientX - rect.left) / cssScale,
            (event.clientY - rect.top) / cssScale,
          ),
        );
      }}
      onMouseUp={handleMouseUp}
      onMouseLeave={() => {
        handleMouseLeave();
        scheduleCursorLoc(null);
      }}
      onClick={(event) => {
        // Zones and markers stop their own clicks, so this is empty space.
        if (event.button !== 0 || dragDistance >= 5) return;
        onClearSelection?.();
      }}
      onWheel={handleWheel}
      onContextMenu={handleMapContextMenu}
      onContextMenuCapture={handleMapContextMenu}
    >
      <div
        ref={innerTransformRef}
        className="absolute bg-transparent"
        style={{
          width: "100%",
          height: "100%",
          // When innerTransformRef is provided, transform is managed by the
          // useLayoutEffect above — omitting it here prevents React from
          // overwriting live drag/momentum DOM writes on re-renders.
          transform: innerTransformRef
            ? undefined
            : `translate3d(${mapTransform.x}px, ${mapTransform.y}px, 0) scale(${mapTransform.scale})`,
          transformOrigin: "0 0",
          cursor: isDragging ? "grabbing" : "grab",
          pointerEvents: isDragging ? "none" : undefined,
        }}
      >
        {zoneLayouts.map(({ zone, x, y, imageUrl }) => {
          if (showingFrontiers && !zone.IsFrontiers) {
            return null;
          }
          const zoneSize = 588;
          return (
            <BTTooltip key={zone.ZoneID} tooltip={zone.ZoneName}>
              <div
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
                onClick={(e) => {
                  e.stopPropagation();

                  if (dragDistance < 5) {
                    onSelectMap(buildSelectedMapZone(zone));
                  }
                }}
                onContextMenu={handleMapContextMenu}
                onContextMenuCapture={handleMapContextMenu}
              >
                <LazyZoneImage
                  zoneImageUrl={imageUrl}
                  zoneId={zone.ZoneID}
                  zoneName={zone.ZoneName}
                  className="w-full h-full"
                  style={{
                    backgroundSize: "cover",
                    backgroundPosition: "center",
                    border: "none",
                  }}
                />
              </div>
            </BTTooltip>
          );
        })}

        {mapMarkersToDraw
          .filter((marker) => {
            const zone = zonesToShow.find(
              (zone) => zone.ZoneID === marker.zoneId,
            );
            if (showingFrontiers && !zone?.IsFrontiers) {
              return false;
            }

            return zone !== undefined;
          })
          .map((marker) => {
            const zone = zonesToShow.find(
              (zone) => zone.ZoneID === marker.zoneId,
            );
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
                    : marker.type === MapMarkerType.RelicTemple
                      ? 48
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
                  sizeScale={markerSizeScale}
                  isFocused={marker.id === focusedMarkerId}
                  showLabel={
                    zoomAllowsLabels &&
                    isMarkerNameVisible(marker.type, {
                      showTownNames,
                      showKeepNames,
                      showDungeonNames,
                    })
                  }
                />
              </div>
            );
          })}
      </div>

      <div className="absolute bottom-3 right-3 flex flex-col gap-[3px] z-20">
        <BTTooltip tooltip="Zoom In">
          <button
            className="w-7 h-7 border border-neutral-600/80 bg-black/75 text-neutral-200 text-[18px] font-bold leading-none flex items-center justify-center hover:bg-neutral-700/70 hover:border-neutral-400/70 active:bg-neutral-800 transition-colors select-none"
            onClick={() => {
              const zoom = (prev: { x: number; y: number; scale: number }) => {
                const VIEW = 588;
                const cx = VIEW / 2;
                const cy = VIEW / 2;
                const newScale = Math.min(5, prev.scale * 1.3);
                const ratio = newScale / prev.scale;
                return {
                  scale: newScale,
                  x: cx - (cx - prev.x) * ratio,
                  y: cy - (cy - prev.y) * ratio,
                };
              };
              if (animateMapTo) {
                animateMapTo(zoom(mapTransform));
              } else {
                setMapTransform(zoom);
              }
            }}
          >
            +
          </button>
        </BTTooltip>
        <BTTooltip tooltip="Zoom Out">
          <button
            className="w-7 h-7 border border-neutral-600/80 bg-black/75 text-neutral-200 text-[18px] font-bold leading-none flex items-center justify-center hover:bg-neutral-700/70 hover:border-neutral-400/70 active:bg-neutral-800 transition-colors select-none"
            onClick={() => {
              const zoom = (prev: { x: number; y: number; scale: number }) => {
                const VIEW = 588;
                const cx = VIEW / 2;
                const cy = VIEW / 2;
                const newScale = Math.max(0.05, prev.scale / 1.3);
                const ratio = newScale / prev.scale;
                return {
                  scale: newScale,
                  x: cx - (cx - prev.x) * ratio,
                  y: cy - (cy - prev.y) * ratio,
                };
              };
              if (animateMapTo) {
                animateMapTo(zoom(mapTransform));
              } else {
                setMapTransform(zoom);
              }
            }}
          >
            −
          </button>
        </BTTooltip>
        <BTTooltip tooltip="Reset View">
          <button
            className="w-7 h-7 border border-neutral-600/80 bg-black/75 text-neutral-300 text-[13px] flex items-center justify-center hover:bg-neutral-700/70 hover:border-neutral-400/70 active:bg-neutral-800 transition-colors select-none mt-[2px]"
            onClick={() => {
              const reset = { x: -413, y: 262, scale: 0.176 };
              if (animateMapTo) {
                animateMapTo(reset);
              } else {
                setMapTransform(reset);
              }
            }}
          >
            ↺
          </button>
        </BTTooltip>
      </div>
      <MapCursorLocDisplay
        loc={cursorLoc}
        className="bottom-[10px] right-[56px]"
      />
    </div>
  );
};

export default RealmOverviewMap;
