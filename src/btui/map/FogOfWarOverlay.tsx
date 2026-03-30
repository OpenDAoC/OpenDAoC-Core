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

function getThreatPresentation(
  count: number,
  kind: "yellow" | "orange" | "red" | "purple",
): {
  label: string;
  subtitle: string;
  fillPercent: string;
  glow: string;
} {
  if (count <= 0) {
    return {
      label: "Absent",
      subtitle:
        kind === "purple"
          ? "No apex threat detected"
          : `No ${kind} threat detected`,
      fillPercent: "0%",
      glow:
        kind === "yellow"
          ? "rgba(247,203,83,0.18)"
          : kind === "orange"
            ? "rgba(240,141,60,0.18)"
            : kind === "red"
              ? "rgba(220,91,87,0.18)"
              : "rgba(157,108,255,0.18)",
    };
  }

  if (count <= 10) {
    return {
      label:
        kind === "yellow"
          ? "Scattered"
          : kind === "orange"
            ? "Sparking"
            : kind === "red"
              ? "Hungry"
              : "Faint",
      subtitle:
        kind === "yellow"
          ? "A light yellow presence drifts through the area"
          : kind === "orange"
            ? "Orange threats show up in brief pockets"
            : kind === "red"
              ? "A few lethal enemies stalk this polygon"
              : "A few overwhelming creatures linger here",
      fillPercent: "24%",
      glow:
        kind === "yellow"
          ? "rgba(247,203,83,0.28)"
          : kind === "orange"
            ? "rgba(240,141,60,0.28)"
            : kind === "red"
              ? "rgba(220,91,87,0.28)"
              : "rgba(157,108,255,0.28)",
    };
  }

  if (count <= 30) {
    return {
      label:
        kind === "yellow"
          ? "Common"
          : kind === "orange"
            ? "Rising"
            : kind === "red"
              ? "Dangerous"
              : "Rising",
      subtitle:
        kind === "yellow"
          ? "Yellow mobs appear regularly across this polygon"
          : kind === "orange"
            ? "Orange threats are becoming common"
            : kind === "red"
              ? "Red threats are consistently present"
              : "Purple threats are becoming common",
      fillPercent: "46%",
      glow:
        kind === "yellow"
          ? "rgba(247,203,83,0.38)"
          : kind === "orange"
            ? "rgba(240,141,60,0.38)"
            : kind === "red"
              ? "rgba(220,91,87,0.38)"
              : "rgba(157,108,255,0.38)",
    };
  }

  if (count <= 70) {
    return {
      label:
        kind === "yellow"
          ? "Dense"
          : kind === "orange"
            ? "Pressing"
            : kind === "red"
              ? "Severe"
              : "Ominous",
      subtitle:
        kind === "yellow"
          ? "The area is crowded with yellow threats"
          : kind === "orange"
            ? "Orange threats hold meaningful territory here"
            : kind === "red"
              ? "Heavy lethal presence across this polygon"
              : "Heavy apex presence across this polygon",
      fillPercent: "72%",
      glow:
        kind === "yellow"
          ? "rgba(247,203,83,0.48)"
          : kind === "orange"
            ? "rgba(240,141,60,0.48)"
            : kind === "red"
              ? "rgba(220,91,87,0.48)"
              : "rgba(157,108,255,0.48)",
    };
  }

  return {
    label:
      kind === "yellow"
        ? "Flooded"
        : kind === "orange"
          ? "Hostile"
          : kind === "red"
            ? "Deadly"
            : "Overrun",
    subtitle:
      kind === "yellow"
        ? "Yellow mobs saturate nearly every route through the area"
        : kind === "orange"
          ? "Orange threats dominate this polygon"
          : kind === "red"
            ? "This area is saturated with lethal enemies"
            : "This area is saturated with apex threats",
    fillPercent: "100%",
    glow:
      kind === "yellow"
        ? "rgba(247,203,83,0.62)"
        : kind === "orange"
          ? "rgba(240,141,60,0.62)"
          : kind === "red"
            ? "rgba(220,91,87,0.62)"
            : "rgba(157,108,255,0.62)",
  };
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
  const yellowThreat = hoveredPolygon?.polygon?.tooltip?.monsters
    ? getThreatPresentation(
        hoveredPolygon.polygon.tooltip.monsters.yellowCount,
        "yellow",
      )
    : null;
  const orangeThreat = hoveredPolygon?.polygon?.tooltip?.monsters
    ? getThreatPresentation(
        hoveredPolygon.polygon.tooltip.monsters.orangeCount,
        "orange",
      )
    : null;
  const redThreat = hoveredPolygon?.polygon?.tooltip?.monsters
    ? getThreatPresentation(
        hoveredPolygon.polygon.tooltip.monsters.redCount,
        "red",
      )
    : null;
  const purpleThreat = hoveredPolygon?.polygon?.tooltip?.monsters
    ? getThreatPresentation(
        hoveredPolygon.polygon.tooltip.monsters.purpleCount,
        "purple",
      )
    : null;

  const setTooltipFromEvent = (
    event: React.MouseEvent<SVGPolygonElement>,
    polygon: ExplorationPolygon,
  ) => {
    const svgBounds =
      event.currentTarget.ownerSVGElement?.getBoundingClientRect();
    if (!svgBounds) return;

    const tooltipWidth = 244;
    const tooltipHeight = 336;
    const margin = 12;
    const rawX = event.clientX - svgBounds.left + margin;
    const rawY = event.clientY - svgBounds.top + margin;

    setHoveredPolygon({
      polygon,
      x: Math.max(8, Math.min(rawX, MAP_PX - tooltipWidth - 8)),
      y: Math.max(8, Math.min(rawY, MAP_PX - tooltipHeight - 8)),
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
            width: 244,
            pointerEvents: "none",
            overflow: "hidden",
            border: "1px solid rgba(231, 191, 113, 0.42)",
            borderRadius: 14,
            background:
              "linear-gradient(145deg, rgba(18,19,22,0.96) 0%, rgba(10,11,14,0.92) 52%, rgba(22,18,12,0.9) 100%)",
            backdropFilter: "blur(10px)",
            color: "#f6ecd2",
            boxShadow:
              "0 18px 36px rgba(0,0,0,0.42), inset 0 1px 0 rgba(255,255,255,0.06)",
            padding: 0,
            fontSize: 12,
            lineHeight: 1.35,
          }}
        >
          <div
            style={{
              position: "absolute",
              inset: 0,
              background:
                "radial-gradient(circle at top right, rgba(255,196,92,0.18), transparent 34%), radial-gradient(circle at bottom left, rgba(87,142,255,0.12), transparent 28%)",
            }}
          />
          <div
            style={{
              position: "relative",
              padding: "12px 14px 14px",
            }}
          >
            <div
              style={{
                display: "flex",
                alignItems: "center",
                justifyContent: "space-between",
                gap: 12,
                marginBottom: 10,
              }}
            >
              <div>
                <div
                  style={{
                    fontSize: 10,
                    letterSpacing: "0.18em",
                    textTransform: "uppercase",
                    color: "rgba(255, 216, 150, 0.72)",
                    marginBottom: 4,
                  }}
                >
                  Polygon Intel
                </div>
                <div
                  style={{
                    fontWeight: 700,
                    fontSize: 16,
                    color: "#fff4da",
                    textShadow: "0 1px 10px rgba(255, 212, 123, 0.12)",
                  }}
                >
                  {hoveredPolygon.polygon.name}
                </div>
              </div>
              <div
                style={{
                  padding: "4px 8px",
                  borderRadius: 999,
                  border: "1px solid rgba(255,255,255,0.12)",
                  background: "rgba(255,255,255,0.05)",
                  color: hoveredPolygon.polygon.discovered
                    ? "#dff4cd"
                    : "#f2d9ac",
                  fontSize: 10,
                  letterSpacing: "0.08em",
                  textTransform: "uppercase",
                }}
              >
                {hoveredPolygon.polygon.discovered
                  ? "Discovered"
                  : "Undiscovered"}
              </div>
            </div>

            <div
              style={{
                display: "grid",
                gridTemplateColumns: "1fr auto",
                alignItems: "center",
                gap: 10,
                padding: "9px 10px",
                borderRadius: 10,
                background: "rgba(255,255,255,0.045)",
                border: "1px solid rgba(255,255,255,0.06)",
                marginBottom: 10,
              }}
            >
              <div>
                <div
                  style={{
                    fontSize: 10,
                    letterSpacing: "0.12em",
                    textTransform: "uppercase",
                    color: "rgba(206, 219, 255, 0.72)",
                    marginBottom: 3,
                  }}
                >
                  Quest Window
                </div>
                <div style={{ color: "#f7f2e5" }}>
                  Quests from -1 to +5 levels
                </div>
              </div>
              <div
                style={{
                  minWidth: 34,
                  height: 34,
                  borderRadius: 10,
                  display: "flex",
                  alignItems: "center",
                  justifyContent: "center",
                  background:
                    "linear-gradient(180deg, rgba(255,213,131,0.22), rgba(255,165,66,0.12))",
                  border: "1px solid rgba(255, 208, 122, 0.28)",
                  color: "#ffeec3",
                  fontSize: 16,
                  fontWeight: 700,
                }}
              >
                {hoveredPolygon?.polygon?.tooltip?.quests?.inRangeCount}
              </div>
            </div>

            <div
              style={{
                fontSize: 10,
                letterSpacing: "0.16em",
                textTransform: "uppercase",
                color: "rgba(255,255,255,0.56)",
                marginBottom: 7,
              }}
            >
              Monster Threat
            </div>

            <div style={{ display: "grid", gap: 6 }}>
              {[
                {
                  label: "Yellow presence",
                  tone: "rgba(247,203,83,0.14)",
                  border: "rgba(247,203,83,0.16)",
                  dot: "#f7cb53",
                  threat: yellowThreat,
                  gradient:
                    "linear-gradient(90deg, rgba(186,138,34,0.7), rgba(255,224,118,0.96))",
                },
                {
                  label: "Orange presence",
                  tone: "rgba(240,141,60,0.14)",
                  border: "rgba(240,141,60,0.16)",
                  dot: "#f08d3c",
                  threat: orangeThreat,
                  gradient:
                    "linear-gradient(90deg, rgba(188,94,25,0.72), rgba(255,176,90,0.96))",
                },
                {
                  label: "Red presence",
                  tone: "rgba(220,91,87,0.14)",
                  border: "rgba(220,91,87,0.16)",
                  dot: "#dc5b57",
                  threat: redThreat,
                  gradient:
                    "linear-gradient(90deg, rgba(159,47,44,0.72), rgba(255,125,120,0.96))",
                },
              ].map((item) =>
                item.threat ? (
                  <div
                    key={item.label}
                    style={{
                      padding: "9px 10px",
                      borderRadius: 10,
                      background: `linear-gradient(90deg, ${item.tone}, rgba(255,255,255,0.02))`,
                      border: `1px solid ${item.border}`,
                    }}
                  >
                    <div
                      style={{
                        display: "flex",
                        alignItems: "center",
                        justifyContent: "space-between",
                        gap: 10,
                        marginBottom: 6,
                      }}
                    >
                      <div
                        style={{
                          display: "flex",
                          alignItems: "center",
                          gap: 8,
                          color: "#f3ede0",
                        }}
                      >
                        <span
                          style={{
                            width: 8,
                            height: 8,
                            borderRadius: 999,
                            background: item.dot,
                            boxShadow: `0 0 12px ${item.dot}`,
                            flexShrink: 0,
                          }}
                        />
                        <span>{item.label}</span>
                      </div>
                      <span
                        style={{
                          fontWeight: 700,
                          letterSpacing: "0.08em",
                          textTransform: "uppercase",
                          color: "#fff0da",
                          fontSize: 10,
                        }}
                      >
                        {item.threat.label}
                      </span>
                    </div>

                    <div
                      style={{
                        height: 8,
                        borderRadius: 999,
                        overflow: "hidden",
                        background: "rgba(255,255,255,0.06)",
                        boxShadow: "inset 0 1px 3px rgba(0,0,0,0.35)",
                        marginBottom: 6,
                      }}
                    >
                      <div
                        style={{
                          width: item.threat.fillPercent,
                          height: "100%",
                          borderRadius: 999,
                          background: item.gradient,
                          boxShadow: `0 0 14px ${item.threat.glow}`,
                        }}
                      />
                    </div>

                    <div
                      style={{
                        color: "rgba(245, 236, 222, 0.8)",
                        fontSize: 11,
                      }}
                    >
                      {item.threat.subtitle}
                    </div>
                  </div>
                ) : null,
              )}

              {purpleThreat && (
                <div
                  style={{
                    padding: "9px 10px",
                    borderRadius: 10,
                    background:
                      "linear-gradient(90deg, rgba(157,108,255,0.16), rgba(255,255,255,0.02))",
                    border: "1px solid rgba(177, 134, 255, 0.16)",
                  }}
                >
                  <div
                    style={{
                      display: "flex",
                      alignItems: "center",
                      justifyContent: "space-between",
                      gap: 10,
                      marginBottom: 6,
                    }}
                  >
                    <div
                      style={{
                        display: "flex",
                        alignItems: "center",
                        gap: 8,
                        color: "#f3ede0",
                      }}
                    >
                      <span
                        style={{
                          width: 8,
                          height: 8,
                          borderRadius: 999,
                          background: "#9d6cff",
                          boxShadow: "0 0 12px rgba(157,108,255,0.9)",
                          flexShrink: 0,
                        }}
                      />
                      <span>Purple presence</span>
                    </div>
                    <span
                      style={{
                        fontWeight: 700,
                        letterSpacing: "0.08em",
                        textTransform: "uppercase",
                        color: "#e5d4ff",
                        fontSize: 10,
                      }}
                    >
                      {purpleThreat.label}
                    </span>
                  </div>

                  <div
                    style={{
                      height: 8,
                      borderRadius: 999,
                      overflow: "hidden",
                      background: "rgba(255,255,255,0.06)",
                      boxShadow: "inset 0 1px 3px rgba(0,0,0,0.35)",
                      marginBottom: 6,
                    }}
                  >
                    <div
                      style={{
                        width: purpleThreat.fillPercent,
                        height: "100%",
                        borderRadius: 999,
                        background:
                          "linear-gradient(90deg, rgba(120,76,214,0.7), rgba(186,145,255,0.95))",
                        boxShadow: `0 0 14px ${purpleThreat.glow}`,
                      }}
                    />
                  </div>

                  <div
                    style={{
                      color: "rgba(240, 231, 255, 0.8)",
                      fontSize: 11,
                    }}
                  >
                    {purpleThreat.subtitle}
                  </div>
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </>
  );
};

export default FogOfWarOverlay;
