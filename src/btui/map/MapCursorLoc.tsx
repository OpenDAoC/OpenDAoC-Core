import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";

export interface CursorLoc {
  x: number;
  y: number;
}

const MAP_PX = 588;
const DEFAULT_ZONE_UNITS = 65536;

export const formatCursorLoc = (loc: CursorLoc | null) => {
  if (!loc) {
    return "/loc --, --";
  }

  return `/loc ${Math.round(loc.x)}, ${Math.round(loc.y)}`;
};

export const getLocFromSingleZonePixel = (
  pixelX: number,
  pixelY: number,
  currentMap: MapZone | undefined,
  playerMarker?: MapMarker,
): CursorLoc | null => {
  if (
    pixelX < 0 ||
    pixelY < 0 ||
    pixelX > MAP_PX ||
    pixelY > MAP_PX ||
    !Number.isFinite(pixelX) ||
    !Number.isFinite(pixelY)
  ) {
    return null;
  }

  if (
    playerMarker?.mapAreaWidth != null &&
    playerMarker.mapAreaWidth > 0 &&
    playerMarker.mapAreaX != null &&
    playerMarker.mapAreaY != null
  ) {
    const mapAreaHeight =
      playerMarker.mapAreaHeight ?? playerMarker.mapAreaWidth;
    return {
      x: playerMarker.mapAreaX + (pixelX / MAP_PX) * playerMarker.mapAreaWidth,
      y: playerMarker.mapAreaY + (pixelY / MAP_PX) * mapAreaHeight,
    };
  }

  if (
    currentMap?.MapFixStartX != null &&
    currentMap.MapFixWidth &&
    currentMap.MapFixStartY != null
  ) {
    return {
      x: currentMap.MapFixStartX + (pixelX / MAP_PX) * currentMap.MapFixWidth,
      y: currentMap.MapFixStartY + (pixelY / MAP_PX) * currentMap.MapFixWidth,
    };
  }

  const zoneW =
    playerMarker?.zoneWidth && playerMarker.zoneWidth > 0
      ? playerMarker.zoneWidth
      : DEFAULT_ZONE_UNITS;
  const zoneH =
    playerMarker?.zoneHeight && playerMarker.zoneHeight > 0
      ? playerMarker.zoneHeight
      : DEFAULT_ZONE_UNITS;
  const scale = Math.min(MAP_PX / zoneW, MAP_PX / zoneH);
  const offsetX = (MAP_PX - zoneW * scale) / 2;
  const offsetY = (MAP_PX - zoneH * scale) / 2;

  return {
    x: (pixelX - offsetX) / scale,
    y: (pixelY - offsetY) / scale,
  };
};

export const MapCursorLocDisplay = ({
  loc,
  className = "bottom-[6px] right-[6px]",
}: {
  loc: CursorLoc | null;
  className?: string;
}) => (
  <div
    className={`pointer-events-none absolute z-[9999] w-fit whitespace-nowrap border border-neutral-700 bg-black/80 px-2 py-[2px] font-mono text-[12px] leading-[16px] shadow-[0_0_0_1px_rgba(0,0,0,0.85),0_2px_8px_rgba(0,0,0,0.8)] ${className}`}
  >
    <span className="text-btgold">{formatCursorLoc(loc)}</span>
  </div>
);
