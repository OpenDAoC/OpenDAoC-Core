import { useEffect, useMemo, useRef, useState } from "react";
import {
  getExplorationPolygons,
  ExplorationPolygon,
  discoverArea,
} from "../api/player";
import { MapZone } from "../../models/MapZone";

const MAP_PX = 588;
const ZONE_UNITS = 65536;

function gameToPixel(
  x: number,
  y: number,
  map: MapZone | undefined,
): { x: number; y: number } {
  if (map?.MapFixStartX && map?.MapFixWidth && map?.MapFixStartY) {
    return {
      x: MAP_PX * ((x - map.MapFixStartX) / map.MapFixWidth),
      y: MAP_PX * ((y - map.MapFixStartY) / map.MapFixWidth),
    };
  }
  return {
    x: MAP_PX * (x / ZONE_UNITS),
    y: MAP_PX * (y / ZONE_UNITS),
  };
}

function polygonToSvgPoints(
  points: { x: number; y: number }[],
  map: MapZone | undefined,
): string {
  return points
    .map((p) => {
      const px = gameToPixel(p.x, p.y, map);
      return `${px.x.toFixed(1)},${px.y.toFixed(1)}`;
    })
    .join(" ");
}

/** Ray-casting point-in-polygon in game coordinate space. */
function pointInPolygon(
  px: number,
  py: number,
  poly: { x: number; y: number }[],
): boolean {
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const xi = poly[i].x,
      yi = poly[i].y;
    const xj = poly[j].x,
      yj = poly[j].y;
    if (yi > py !== yj > py && px < ((xj - xi) * (py - yi)) / (yj - yi) + xi) {
      inside = !inside;
    }
  }
  return inside;
}

interface FogOfWarOverlayProps {
  currentMap: MapZone | undefined;
  playerZoneX: number | undefined;
  playerZoneY: number | undefined;
}

const FogOfWarOverlay: React.FC<FogOfWarOverlayProps> = ({
  currentMap,
  playerZoneX,
  playerZoneY,
}) => {
  const [polygons, setPolygons] = useState<ExplorationPolygon[]>([]);
  const discoveringRef = useRef(false);

  const fetchPolygons = (zoneId: number) => {
    getExplorationPolygons(zoneId).then((data) => {
      if (data?.success) setPolygons(data.polygons);
    });
  };

  useEffect(() => {
    if (!currentMap) return;
    setPolygons([]);
    fetchPolygons(currentMap.ZoneID);
  }, [currentMap?.ZoneID]);

  // Check if player has entered an undiscovered polygon
  useEffect(() => {
    if (!currentMap || playerZoneX == null || playerZoneY == null) return;
    if (polygons.length === 0 || discoveringRef.current) return;

    const entered = polygons.find(
      (p) =>
        !p.discovered && pointInPolygon(playerZoneX, playerZoneY, p.points),
    );
    if (!entered) return;

    discoveringRef.current = true;
    // Optimistically mark as discovered immediately
    setPolygons((prev) =>
      prev.map((p) =>
        p.npcId === entered.npcId ? { ...p, discovered: true } : p,
      ),
    );
    discoverArea(entered.npcId).finally(() => {
      discoveringRef.current = false;
      // Re-fetch to sync any server-side state (XP grant, etc.)
      fetchPolygons(currentMap.ZoneID);
    });
  }, [playerZoneX, playerZoneY]);

  const maskId = `fog-mask-${currentMap?.ZoneID ?? "none"}`;

  const discoveredPolygons = useMemo(
    () => polygons.filter((p) => p.discovered),
    [polygons],
  );

  if (!currentMap) return null;

  // The fog SVG is padded beyond the map bounds so CSS blur doesn't eat into
  // the visible area. The blur feathers the fog edge without touching map content.
  const PAD = 24;
  const TOTAL = MAP_PX + PAD * 2;

  return (
    <>
      {/* Blurred fog layer — soft edges between discovered / undiscovered */}
      <svg
        viewBox={`${-PAD} ${-PAD} ${TOTAL} ${TOTAL}`}
        width={TOTAL}
        height={TOTAL}
        style={{
          position: "absolute",
          top: -PAD,
          left: -PAD,
          pointerEvents: "none",
          zIndex: 10,
          filter: "blur(14px)",
        }}
      >
        <defs>
          <mask
            id={maskId}
            maskUnits="userSpaceOnUse"
            x={-PAD}
            y={-PAD}
            width={TOTAL}
            height={TOTAL}
          >
            {/* White = fog opaque; black = reveals map */}
            <rect x={-PAD} y={-PAD} width={TOTAL} height={TOTAL} fill="white" />
            {discoveredPolygons.map((poly, i) => (
              <polygon
                key={i}
                points={polygonToSvgPoints(poly.points, currentMap)}
                fill="black"
              />
            ))}
          </mask>
        </defs>
        <rect
          x={-PAD}
          y={-PAD}
          width={TOTAL}
          height={TOTAL}
          fill="rgba(0,0,0,0.8)"
          mask={`url(#${maskId})`}
        />
      </svg>

      {/* Crisp grid lines — separate SVG so blur doesn't affect them */}
      {false && (
        <svg
          width={MAP_PX}
          height={MAP_PX}
          style={{
            position: "absolute",
            top: 0,
            left: 0,
            pointerEvents: "none",
            zIndex: 11,
          }}
        >
          {polygons.map((poly, i) => (
            <polygon
              key={`border-${i}`}
              points={polygonToSvgPoints(poly.points, currentMap)}
              fill="none"
              stroke={
                poly.discovered
                  ? "rgba(255,255,255,0.30)"
                  : "rgba(255,255,255,0.08)"
              }
              strokeWidth="1"
            />
          ))}
          {polygons.map((poly, i) => {
            const c = gameToPixel(poly.cx, poly.cy, currentMap);
            return (
              <circle
                key={`dot-${i}`}
                cx={c.x}
                cy={c.y}
                r={3}
                fill={
                  poly.discovered
                    ? "rgba(255,220,50,0.9)"
                    : "rgba(255,220,50,0.25)"
                }
              />
            );
          })}
        </svg>
      )}
    </>
  );
};

export default FogOfWarOverlay;
