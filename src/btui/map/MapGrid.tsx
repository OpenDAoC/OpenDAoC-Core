import { useMemo } from "react";
import { MapZone } from "../../models/MapZone";
import { MapMarker } from "../../models/Quest";
import { getLocFromSingleZonePixel } from "./MapCursorLoc";
import { MAP_GRID_BRIGHTNESS, MAP_GRID_INTERVAL } from "./MapConstants";
import { MAP_RENDER_SIZE } from "./mapCoordinates";

const GRID_ALPHA = 0.22;

/** Line width in map-surface pixels, divided by the zoom before it is drawn. */
const MAP_GRID_LINE_WIDTH = 2;
const MAX_LINES_PER_AXIS = 128;

/** 0 is black, 100 white - the line keeps its alpha either way, so a dark grid
 *  reads on a snowfield and a light one on a dungeon floor. */
export const getMapGridColor = (brightness: number) => {
  const channel = Math.round(
    (Math.min(Math.max(brightness, 0), 100) / 100) * 255,
  );
  return `rgba(${channel}, ${channel}, ${channel}, ${GRID_ALPHA})`;
};

interface MapGridProps {
  currentMap: MapZone | undefined;
  /** Carries the zone's playable rectangle for dungeons, as it does for the
   *  cursor readout, so the grid lands on the same loc values the game shows. */
  playerMarker?: MapMarker;
  scale: number;
  interval?: number;
  brightness?: number;
}

const getLinePixels = (
  fromLoc: number,
  toLoc: number,
  unitsPerPixel: number,
  interval: number,
) => {
  const pixels: number[] = [];
  const start = Math.ceil(fromLoc / interval) * interval;

  for (
    let loc = start;
    loc <= toLoc && pixels.length < MAX_LINES_PER_AXIS;
    loc += interval
  ) {
    pixels.push((loc - fromLoc) / unitsPerPixel);
  }

  return pixels;
};

const MapGrid: React.FC<MapGridProps> = ({
  currentMap,
  playerMarker,
  scale,
  interval = MAP_GRID_INTERVAL,
  brightness = MAP_GRID_BRIGHTNESS,
}) => {
  const mapAreaX = playerMarker?.mapAreaX;
  const mapAreaY = playerMarker?.mapAreaY;
  const mapAreaWidth = playerMarker?.mapAreaWidth;
  const mapAreaHeight = playerMarker?.mapAreaHeight;

  const lines = useMemo(() => {
    const boundsMarker =
      mapAreaWidth != null && mapAreaWidth > 0
        ? ({
            mapAreaX,
            mapAreaY,
            mapAreaWidth,
            mapAreaHeight,
          } as MapMarker)
        : undefined;
    const topLeft = getLocFromSingleZonePixel(0, 0, currentMap, boundsMarker);
    const bottomRight = getLocFromSingleZonePixel(
      MAP_RENDER_SIZE,
      MAP_RENDER_SIZE,
      currentMap,
      boundsMarker,
    );
    if (!topLeft || !bottomRight) return null;

    const unitsPerPixelX = (bottomRight.x - topLeft.x) / MAP_RENDER_SIZE;
    const unitsPerPixelY = (bottomRight.y - topLeft.y) / MAP_RENDER_SIZE;
    if (!(unitsPerPixelX > 0) || !(unitsPerPixelY > 0)) return null;

    return {
      vertical: getLinePixels(
        topLeft.x,
        bottomRight.x,
        unitsPerPixelX,
        interval,
      ),
      horizontal: getLinePixels(
        topLeft.y,
        bottomRight.y,
        unitsPerPixelY,
        interval,
      ),
    };
  }, [currentMap, interval, mapAreaHeight, mapAreaWidth, mapAreaX, mapAreaY]);

  if (!lines) return null;

  // Zooming scales the whole map surface, so the lines are pre-divided to stay
  // the same width on screen at any zoom.
  const lineWidth = MAP_GRID_LINE_WIDTH / Math.max(scale, 0.01);
  const color = getMapGridColor(brightness);

  return (
    <div className="pointer-events-none absolute inset-0" aria-hidden="true">
      {lines.vertical.map((left) => (
        <div
          key={`map-grid-v-${left}`}
          className="absolute top-0 bottom-0"
          style={{ left, width: lineWidth, background: color }}
        />
      ))}
      {lines.horizontal.map((top) => (
        <div
          key={`map-grid-h-${top}`}
          className="absolute left-0 right-0"
          style={{ top, height: lineWidth, background: color }}
        />
      ))}
    </div>
  );
};

export default MapGrid;
