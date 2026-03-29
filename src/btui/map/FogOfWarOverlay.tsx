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

interface HoveredPolygonState {
  polygon: ExplorationPolygon;
  x: number;
  y: number;
}

const FogOfWarOverlay: React.FC<FogOfWarOverlayProps> = ({
  currentMap,
  playerZoneX,
  playerZoneY,
}) => {
  const [polygons, setPolygons] = useState<ExplorationPolygon[]>([]);
  const [hoveredPolygon, setHoveredPolygon] =
    useState<HoveredPolygonState | null>(null);
  const discoveringRef = useRef(false);

  const setTooltipFromEvent = (
    event: React.MouseEvent<SVGPolygonElement>,
    polygon: ExplorationPolygon,
  ) => {
    const svgBounds =
      event.currentTarget.ownerSVGElement?.getBoundingClientRect();
    if (!svgBounds) return;

    const tooltipWidth = 220;
    const tooltipHeight = 86;
    const margin = 12;
    const rawX = event.clientX - svgBounds.left + margin;
    const rawY = event.clientY - svgBounds.top + margin;

    setHoveredPolygon({
      polygon,
      x: Math.min(rawX, MAP_PX - tooltipWidth - 8),
      y: Math.min(rawY, MAP_PX - tooltipHeight - 8),
    });
  };

  const fetchPolygons = (zoneId: number) => {
    getExplorationPolygons(zoneId).then((data) => {
      if (data?.success) setPolygons(data.polygons);
    });
  };

  useEffect(() => {
    if (!currentMap) return;
    setPolygons([]);
    setHoveredPolygon(null);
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
        <defs>
          <filter
            id="polygon-border-soften"
            x="-5%"
            y="-5%"
            width="110%"
            height="110%"
          >
            <feGaussianBlur stdDeviation="0.65" />
          </filter>
        </defs>
        {polygons.map((poly, i) => (
          <polygon
            key={`border-${i}`}
            points={polygonToSvgPoints(poly.points, currentMap)}
            fill="none"
            filter="url(#polygon-border-soften)"
            stroke={
              poly.discovered
                ? "rgba(255,255,255,0.2)"
                : "rgba(255,255,255,0.12)"
            }
            strokeWidth="1.6"
            strokeLinejoin="round"
            strokeLinecap="round"
          />
        ))}
      </svg>

      <svg
        width={MAP_PX}
        height={MAP_PX}
        style={{
          position: "absolute",
          top: 0,
          left: 0,
          zIndex: 1,
          overflow: "visible",
          pointerEvents: "none",
        }}
      >
        {polygons.map((poly, i) => (
          <polygon
            key={`hover-${poly.npcId}-${i}`}
            points={polygonToSvgPoints(poly.points, currentMap)}
            fill="rgba(255,255,255,0.01)"
            stroke="none"
            style={{ pointerEvents: "all" }}
            onMouseEnter={(event) => setTooltipFromEvent(event, poly)}
            onMouseMove={(event) => setTooltipFromEvent(event, poly)}
            onMouseLeave={() => setHoveredPolygon(null)}
          />
        ))}
      </svg>

      {hoveredPolygon && (
        <div
          style={{
            position: "absolute",
            top: hoveredPolygon.y,
            left: hoveredPolygon.x,
            zIndex: 12,
            width: 220,
            pointerEvents: "none",
            border: "1px solid rgba(255, 210, 120, 0.45)",
            background:
              "linear-gradient(180deg, rgba(16,16,18,0.96) 0%, rgba(8,8,10,0.92) 100%)",
            color: "#f4e7c2",
            boxShadow: "0 8px 20px rgba(0,0,0,0.35)",
            padding: "10px 12px",
            fontSize: 12,
            lineHeight: 1.35,
          }}
        >
          <div style={{ fontWeight: 700, marginBottom: 6 }}>
            {hoveredPolygon.polygon.name}
          </div>
          <div>
            Quests ({"-1"} to +5):{" "}
            {hoveredPolygon.polygon.tooltip.quests.inRangeCount}
          </div>
          <div>
            Yellow monsters:{" "}
            {hoveredPolygon.polygon.tooltip.monsters.yellowCount}
          </div>
          <div>
            Orange monsters:{" "}
            {hoveredPolygon.polygon.tooltip.monsters.orangeCount}
          </div>
          <div>
            Red monsters: {hoveredPolygon.polygon.tooltip.monsters.redCount}
          </div>
          <div>
            Purple monsters:{" "}
            {hoveredPolygon.polygon.tooltip.monsters.purpleCount}
          </div>
        </div>
      )}
    </>
  );
};

export default FogOfWarOverlay;
