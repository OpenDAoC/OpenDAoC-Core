import { useEffect, useMemo, useRef, useState } from "react";
import {
  getExplorationPolygons,
  ExplorationPolygon,
  discoverArea,
} from "../api/player";
import { MapZone } from "../../models/MapZone";
import {
  EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
  loadDiscoveredIds,
  pointInPolygon,
  saveDiscoveredIds,
} from "./exploration";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

const MAP_PX = 588;
const ZONE_UNITS = 65536;

function gameToPixel(
  x: number,
  y: number,
  map: MapZone | undefined,
  zoneWidth?: number,
  zoneHeight?: number,
  mapAreaX?: number,
  mapAreaY?: number,
  mapAreaWidth?: number,
  mapAreaHeight?: number,
): { x: number; y: number } {
  // Priority 1: server-sent map area bounds (dungeons)
  if (
    mapAreaWidth != null &&
    mapAreaWidth > 0 &&
    mapAreaX != null &&
    mapAreaY != null
  ) {
    const mapAreaH = mapAreaHeight ?? mapAreaWidth; // fallback to width if height not provided
    return {
      x: ((x - mapAreaX) / mapAreaWidth) * MAP_PX,
      y: ((y - mapAreaY) / mapAreaH) * MAP_PX,
    };
  }
  // Priority 2: zone_data.json MapFix (cities)
  if (map?.MapFixStartX && map?.MapFixWidth && map?.MapFixStartY) {
    return {
      x: MAP_PX * ((x - map.MapFixStartX) / map.MapFixWidth),
      y: MAP_PX * ((y - map.MapFixStartY) / map.MapFixWidth),
    };
  }
  // Priority 3: full zone space (overworld)
  const zoneW = zoneWidth && zoneWidth > 0 ? zoneWidth : ZONE_UNITS;
  const zoneH = zoneHeight && zoneHeight > 0 ? zoneHeight : ZONE_UNITS;
  const scale = Math.min(MAP_PX / zoneW, MAP_PX / zoneH);
  const offsetX = (MAP_PX - zoneW * scale) / 2;
  const offsetY = (MAP_PX - zoneH * scale) / 2;
  return {
    x: offsetX + x * scale,
    y: offsetY + y * scale,
  };
}

function polygonToSvgPoints(
  points: { x: number; y: number }[],
  map: MapZone | undefined,
  zoneWidth?: number,
  zoneHeight?: number,
  mapAreaX?: number,
  mapAreaY?: number,
  mapAreaWidth?: number,
  mapAreaHeight?: number,
): string {
  return points
    .map((p) => {
      const px = gameToPixel(
        p.x,
        p.y,
        map,
        zoneWidth,
        zoneHeight,
        mapAreaX,
        mapAreaY,
        mapAreaWidth,
        mapAreaHeight,
      );
      return `${px.x.toFixed(1)},${px.y.toFixed(1)}`;
    })
    .join(" ");
}

interface FogOfWarOverlayProps {
  currentMap: MapZone | undefined;
  playerZoneX: number | undefined;
  playerZoneY: number | undefined;
  playerZoneWidth?: number;
  playerZoneHeight?: number;
  playerMapAreaX?: number;
  playerMapAreaY?: number;
  playerMapAreaWidth?: number;
  playerMapAreaHeight?: number;
}

interface HoveredPolygonState {
  polygon: ExplorationPolygon;
  x: number;
  y: number;
  uiScale: number;
}

interface MonsterCompositionSegment {
  label: string;
  count: number;
  color: string;
  glow: string;
  percent: number;
}

interface HoveredCompositionSegment {
  label: string;
  percent: number;
  color: string;
}

function getMonsterComposition(
  monsters: ExplorationPolygon["tooltip"]["monsters"],
): {
  total: number;
  dominantLabel: string;
  dominantColor: string;
  segments: MonsterCompositionSegment[];
} {
  const source = [
    {
      label: "Yellow",
      count: monsters.yellowCount,
      color: "#f7cb53",
      glow: "rgba(247,203,83,0.55)",
    },
    {
      label: "Orange",
      count: monsters.orangeCount,
      color: "#f08d3c",
      glow: "rgba(240,141,60,0.55)",
    },
    {
      label: "Red",
      count: monsters.redCount,
      color: "#dc5b57",
      glow: "rgba(220,91,87,0.55)",
    },
    {
      label: "Purple",
      count: monsters.purpleCount,
      color: "#9d6cff",
      glow: "rgba(157,108,255,0.6)",
    },
  ];

  const total = source.reduce((sum, item) => sum + item.count, 0);
  const dominant = source.reduce((best, item) =>
    item.count > best.count ? item : best,
  );

  if (total <= 0) {
    return {
      total: 0,
      dominantLabel: "No threats detected",
      dominantColor: "#f2dfb2",
      segments: source.map((item) => ({ ...item, percent: 0 })),
    };
  }

  return {
    total,
    dominantLabel: `${dominant.label} leaning`,
    dominantColor: dominant.color,
    segments: source.map((item) => ({
      ...item,
      percent: (item.count / total) * 100,
    })),
  };
}

const FogOfWarOverlay: React.FC<FogOfWarOverlayProps> = ({
  currentMap,
  playerZoneX,
  playerZoneY,
  playerZoneWidth,
  playerZoneHeight,
  playerMapAreaX,
  playerMapAreaY,
  playerMapAreaWidth,
  playerMapAreaHeight,
}) => {
  const { playerInfo } = usePlayerInfo();
  const [polygons, setPolygons] = useState<ExplorationPolygon[]>([]);
  const [polygonsLoadedForZone, setPolygonsLoadedForZone] = useState<
    number | undefined
  >(undefined);
  const [hoveredPolygon, setHoveredPolygon] =
    useState<HoveredPolygonState | null>(null);
  const [hoveredCompositionSegment, setHoveredCompositionSegment] =
    useState<HoveredCompositionSegment | null>(null);
  const discoveringRef = useRef(false);
  const hideTooltipTimeoutRef = useRef<number | null>(null);
  // Tracks locally-confirmed discoveries keyed by zoneId so stale server
  // responses can't un-discover polygons even after switching zones and back.
  // Populated from localStorage on first access so discoveries survive restarts.
  const localDiscoveredIds = useRef<Map<number, Set<string>>>(new Map());
  const getLocalIds = (zoneId: number): Set<string> => {
    if (!localDiscoveredIds.current.has(zoneId))
      localDiscoveredIds.current.set(
        zoneId,
        loadDiscoveredIds(zoneId, playerInfo?.name),
      );
    return localDiscoveredIds.current.get(zoneId)!;
  };
  const addLocalId = (zoneId: number, npcId: string): void => {
    const ids = getLocalIds(zoneId);
    ids.add(npcId);
    saveDiscoveredIds(zoneId, ids, playerInfo?.name);
  };
  // Tracks which zone the component is currently showing — used to discard
  // fetchPolygons responses that arrive after the player switched zones.
  const currentZoneRef = useRef<number | undefined>(undefined);
  // Tracks which zone the currently-loaded polygons belong to. Reset to
  // undefined on every zone change so the discovery effect can't run against
  // stale polygons from the previous zone (stale-closure race condition).
  const polygonsZoneRef = useRef<number | undefined>(undefined);
  const polygonFetchesRef = useRef<Map<number, Promise<void>>>(new Map());
  const polygonsByZoneRef = useRef<Map<number, ExplorationPolygon[]>>(
    new Map(),
  );
  useEffect(() => {
    localDiscoveredIds.current.clear();
  }, [playerInfo?.name]);

  // Latest player position stored in refs so the zone-change fetch can do
  // an immediate teleport check without needing extra effect dependencies.
  const playerXRef = useRef<number | undefined>(undefined);
  const playerYRef = useRef<number | undefined>(undefined);
  const monsterComposition = hoveredPolygon?.polygon?.tooltip?.monsters
    ? getMonsterComposition(hoveredPolygon.polygon.tooltip.monsters)
    : null;
  const isDungeonZone = currentMap?.ZoneType === "dungeon";

  const clearHideTooltipTimeout = () => {
    if (hideTooltipTimeoutRef.current != null) {
      window.clearTimeout(hideTooltipTimeoutRef.current);
      hideTooltipTimeoutRef.current = null;
    }
  };

  const hideTooltip = () => {
    clearHideTooltipTimeout();
    setHoveredPolygon(null);
    setHoveredCompositionSegment(null);
  };

  const scheduleHideTooltip = () => {
    clearHideTooltipTimeout();
    hideTooltipTimeoutRef.current = window.setTimeout(() => {
      setHoveredPolygon(null);
      setHoveredCompositionSegment(null);
      hideTooltipTimeoutRef.current = null;
    }, 90);
  };

  const setTooltipFromEvent = (
    event: React.MouseEvent<SVGPolygonElement>,
    polygon: ExplorationPolygon,
  ) => {
    clearHideTooltipTimeout();
    const tooltipWidth = 262;
    const tooltipHeight = 380;
    const margin = 12;

    // The BTUIWindow applies a CSS scale transform. event.clientX/Y are raw
    // screen pixels, but the SVG is rendered at a scaled size. Derive the
    // actual scale from the SVG's rendered rect vs its logical size so the
    // tooltip always appears right next to the cursor regardless of window scale.
    const svgEl = event.currentTarget.ownerSVGElement;
    const rect = svgEl?.getBoundingClientRect();
    const uiScale = rect ? rect.width / MAP_PX : 1;

    const rawX = event.clientX / uiScale;
    const rawY = event.clientY / uiScale;

    setHoveredPolygon({
      polygon,
      x: Math.max(
        8,
        Math.min(rawX + margin, window.innerWidth / uiScale - tooltipWidth - 8),
      ),
      y: Math.max(
        8,
        Math.min(
          rawY + margin,
          window.innerHeight / uiScale - tooltipHeight - 8,
        ),
      ),
      uiScale,
    });
  };

  const fetchPolygons = (
    zoneId: number,
    checkTeleport = false,
  ): Promise<void> => {
    const inFlight = polygonFetchesRef.current.get(zoneId);
    if (inFlight) {
      return inFlight;
    }

    const request = getExplorationPolygons(zoneId)
      .then((data) => {
        // Discard if player has already switched to a different zone
        if (currentZoneRef.current !== zoneId) return;
        // Zone has no fog-of-war data — mark as loaded with zero polygons so
        // the overlay is not shown.
        if (!data?.success) {
          setPolygonsLoadedForZone(zoneId);
          polygonsZoneRef.current = zoneId;
          return;
        }
        const ids = getLocalIds(zoneId);
        const merged = (data.polygons ?? []).map((p) => ({
          ...p,
          discovered: p.discovered || ids.has(p.npcId),
        }));
        polygonsByZoneRef.current.set(zoneId, merged);
        setPolygons(merged);
        setPolygonsLoadedForZone(zoneId);
        polygonsZoneRef.current = zoneId;

        // Teleport check: player may already be standing in an undiscovered polygon
        // when the zone loads, without any movement to trigger the discovery effect.
        if (checkTeleport && !discoveringRef.current) {
          const px = playerXRef.current;
          const py = playerYRef.current;
          if (px != null && py != null) {
            const entered = merged.find(
              (p) => !p.discovered && pointInPolygon(px, py, p.points),
            );
            if (entered) {
              discoveringRef.current = true;
              addLocalId(zoneId, entered.npcId);
              setPolygons((prev) =>
                prev.map((p) =>
                  p.npcId === entered.npcId ? { ...p, discovered: true } : p,
                ),
              );
              discoverArea(entered.npcId).finally(() => {
                fetchPolygons(zoneId).finally(() => {
                  discoveringRef.current = false;
                });
              });
            }
          }
        }
      })
      .finally(() => {
        if (polygonFetchesRef.current.get(zoneId) === request) {
          polygonFetchesRef.current.delete(zoneId);
        }
      });

    polygonFetchesRef.current.set(zoneId, request);
    return request;
  };

  useEffect(() => {
    if (!currentMap) return;

    if (currentMap.ZoneType === "dungeon") {
      currentZoneRef.current = currentMap.ZoneID;
      discoveringRef.current = false;
      polygonsZoneRef.current = currentMap.ZoneID;
      polygonFetchesRef.current.delete(currentMap.ZoneID);
      hideTooltip();
      setPolygons([]);
      setPolygonsLoadedForZone(currentMap.ZoneID);
      return;
    }

    currentZoneRef.current = currentMap.ZoneID;
    // Do NOT reset localDiscoveredIds here — the per-zone Map persists across
    // zone switches so coming back to a zone still has optimistic-discovery
    // protection against stale server responses.
    discoveringRef.current = false; // cancel any in-flight discovery lock
    polygonsZoneRef.current = undefined; // mark polygons as stale until new zone loads
    hideTooltip();
    // Seed from cache immediately so there is no blank-fog flash on zone switch.
    const cachedPolygons = polygonsByZoneRef.current.get(currentMap.ZoneID);
    if (cachedPolygons && cachedPolygons.length > 0) {
      const ids = getLocalIds(currentMap.ZoneID);
      const withLocal = cachedPolygons.map((p) => ({
        ...p,
        discovered: p.discovered || ids.has(p.npcId),
      }));
      setPolygons(withLocal);
      setPolygonsLoadedForZone(currentMap.ZoneID);
      polygonsZoneRef.current = currentMap.ZoneID;
    } else {
      setPolygonsLoadedForZone(undefined);
      setPolygons([]);
    }
    // Always fetch fresh — picks up server-side changes and updates the cache.
    // Skip the teleport check when seeding from cache; the position effect handles it.
    fetchPolygons(currentMap.ZoneID, !cachedPolygons).catch(() => {
      fetchPolygons(currentMap.ZoneID, !cachedPolygons);
    });
  }, [currentMap?.ZoneID, currentMap?.ZoneType]);

  useEffect(() => {
    const handleCacheCleared = () => {
      discoveringRef.current = false;
      currentZoneRef.current = undefined;
      polygonsZoneRef.current = undefined;
      localDiscoveredIds.current.clear();
      polygonFetchesRef.current.clear();
      polygonsByZoneRef.current.clear();
      hideTooltip();
      setPolygons([]);
      setPolygonsLoadedForZone(undefined);
    };

    window.addEventListener(
      EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
      handleCacheCleared,
    );
    return () => {
      window.removeEventListener(
        EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
        handleCacheCleared,
      );
    };
  }, []);

  useEffect(() => {
    return () => {
      clearHideTooltipTimeout();
    };
  }, []);

  // Keep player position refs up to date for teleport checks
  useEffect(() => {
    playerXRef.current = playerZoneX;
    playerYRef.current = playerZoneY;
  }, [playerZoneX, playerZoneY]);

  // Check if player has entered an undiscovered polygon
  useEffect(() => {
    if (!currentMap || playerZoneX == null || playerZoneY == null) return;
    // polygonsZoneRef guards against running with stale polygons from the previous
    // zone — both effects run in the same React commit when the zone changes, so
    // polygons in this closure may still hold the old zone's data.
    if (polygonsZoneRef.current !== currentMap.ZoneID || discoveringRef.current)
      return;
    if (polygons.length === 0) return;

    const entered = polygons.find(
      (p) =>
        !p.discovered && pointInPolygon(playerZoneX, playerZoneY, p.points),
    );
    if (!entered) return;

    discoveringRef.current = true;
    addLocalId(currentMap.ZoneID, entered.npcId);
    // Optimistically mark as discovered immediately
    setPolygons((prev) =>
      prev.map((p) =>
        p.npcId === entered.npcId ? { ...p, discovered: true } : p,
      ),
    );
    discoverArea(entered.npcId).finally(() => {
      // Re-fetch to sync server state, then release the lock so the player
      // can discover the next polygon. Releasing AFTER the fetch prevents a
      // stale server response from briefly un-discovering the polygon.
      fetchPolygons(currentMap.ZoneID).finally(() => {
        discoveringRef.current = false;
      });
    });
    // currentMap?.ZoneID intentionally excluded — teleport is handled in fetchPolygons
  }, [playerZoneX, playerZoneY]);

  const maskId = `fog-mask-${currentMap?.ZoneID ?? "none"}`;

  const discoveredPolygons = useMemo(
    () => polygons.filter((p) => p.discovered),
    [polygons],
  );

  if (!currentMap) return null;
  if (isDungeonZone) return null;
  if (polygonsLoadedForZone === currentMap.ZoneID && polygons.length === 0)
    return null;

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
                points={polygonToSvgPoints(
                  poly.points,
                  currentMap,
                  playerZoneWidth,
                  playerZoneHeight,
                  playerMapAreaX,
                  playerMapAreaY,
                  playerMapAreaWidth,
                  playerMapAreaHeight,
                )}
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
            points={polygonToSvgPoints(
              poly.points,
              currentMap,
              playerZoneWidth,
              playerZoneHeight,
              playerMapAreaX,
              playerMapAreaY,
              playerMapAreaWidth,
              playerMapAreaHeight,
            )}
            fill="none"
            filter="url(#polygon-border-soften)"
            stroke={
              poly.discovered
                ? "rgba(255,255,255,0.03)"
                : "rgba(255,255,255,0.02)"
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
          pointerEvents: "visiblePainted",
        }}
        onMouseLeave={scheduleHideTooltip}
      >
        {polygons.map((poly, i) => (
          <polygon
            key={`hover-${poly.npcId}-${i}`}
            points={polygonToSvgPoints(
              poly.points,
              currentMap,
              playerZoneWidth,
              playerZoneHeight,
              playerMapAreaX,
              playerMapAreaY,
              playerMapAreaWidth,
              playerMapAreaHeight,
            )}
            fill="rgba(255,255,255,0.01)"
            stroke="none"
            style={{ pointerEvents: "all" }}
            onMouseEnter={(event) => setTooltipFromEvent(event, poly)}
            onMouseMove={(event) => setTooltipFromEvent(event, poly)}
            onMouseLeave={scheduleHideTooltip}
          />
        ))}
      </svg>

      {hoveredPolygon && (
        <div
          style={{
            position: "fixed",
            top: hoveredPolygon.y,
            left: hoveredPolygon.x,
            zIndex: 99999,
            width: 262,
            pointerEvents: "auto",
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
          onMouseEnter={clearHideTooltipTimeout}
          onMouseLeave={scheduleHideTooltip}
        >
          <div
            style={{
              position: "absolute",
              inset: 0,
              pointerEvents: "none",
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

            {monsterComposition && (
              <div
                style={{
                  position: "relative",
                  padding: "16px 16px 14px",
                  borderRadius: 24,
                  background:
                    "linear-gradient(180deg, rgba(26,23,20,0.72), rgba(17,16,18,0.82))",
                  border: "1px solid rgba(192, 150, 98, 0.18)",
                  boxShadow:
                    "inset 0 1px 0 rgba(255,255,255,0.05), 0 12px 28px rgba(0,0,0,0.22)",
                }}
              >
                <div
                  style={{
                    position: "absolute",
                    inset: 0,
                    borderRadius: 24,
                    background: `radial-gradient(circle at 14% 64%, rgba(247,203,83,0.14), transparent 26%), radial-gradient(circle at 48% 56%, rgba(240,141,60,0.18), transparent 24%), radial-gradient(circle at 72% 56%, rgba(220,91,87,0.16), transparent 22%), radial-gradient(circle at 92% 58%, rgba(157,108,255,0.18), transparent 20%)`,
                    pointerEvents: "none",
                    opacity: monsterComposition.total > 0 ? 1 : 0.35,
                  }}
                />
                <div
                  style={{
                    position: "relative",
                    display: "flex",
                    alignItems: "flex-start",
                    justifyContent: "space-between",
                    gap: 12,
                    marginBottom: 14,
                  }}
                >
                  <div
                    className="w-full text-center"
                    style={{
                      color: monsterComposition.dominantColor,
                      fontSize: 14,
                      fontWeight: 800,
                      lineHeight: 1.05,
                      letterSpacing: "0.06em",
                      textTransform: "uppercase",
                      whiteSpace: "pre-line",
                      textShadow: `0 0 18px ${monsterComposition.dominantColor}66`,
                    }}
                  >
                    {monsterComposition.dominantLabel}
                  </div>
                </div>

                <div
                  style={{
                    position: "relative",
                    height: 32,
                    borderRadius: 999,
                    overflow: "hidden",
                    background:
                      "linear-gradient(180deg, rgba(255,255,255,0.16), rgba(255,255,255,0.05) 40%, rgba(0,0,0,0.16) 100%)",
                    boxShadow:
                      "inset 0 2px 8px rgba(255,255,255,0.1), inset 0 -3px 10px rgba(0,0,0,0.42), 0 0 0 1px rgba(255,255,255,0.08), 0 0 24px rgba(255,180,92,0.08)",
                    display: "flex",
                    marginBottom: 0,
                  }}
                >
                  <div
                    style={{
                      position: "absolute",
                      inset: 0,
                      background:
                        "linear-gradient(180deg, rgba(255,255,255,0.4), rgba(255,255,255,0.08) 34%, transparent 34%, transparent 100%)",
                      pointerEvents: "none",
                    }}
                  />
                  <div
                    style={{
                      position: "absolute",
                      inset: 0,
                      borderRadius: 999,
                      boxShadow:
                        "inset 0 0 26px rgba(255,255,255,0.06), 0 0 18px rgba(255,189,96,0.12)",
                      pointerEvents: "none",
                    }}
                  />
                  {monsterComposition.total > 0 ? (
                    monsterComposition.segments
                      .filter((segment) => segment.percent > 0)
                      .map((segment) => (
                        <div
                          key={segment.label}
                          style={{
                            width: `${segment.percent}%`,
                            minWidth: segment.percent > 0 ? 2 : 0,
                            background: `linear-gradient(180deg, rgba(255,255,255,0.34), ${segment.color} 26%, ${segment.color} 68%, rgba(0,0,0,0.22) 100%)`,
                            boxShadow: `0 0 18px ${segment.glow}`,
                            borderRight: "1px solid rgba(255,255,255,0.12)",
                            position: "relative",
                            zIndex: 1,
                            cursor: "default",
                          }}
                          onMouseEnter={() =>
                            setHoveredCompositionSegment({
                              label: segment.label,
                              percent: segment.percent,
                              color: segment.color,
                            })
                          }
                          onMouseLeave={() =>
                            setHoveredCompositionSegment(null)
                          }
                        />
                      ))
                  ) : (
                    <div
                      style={{
                        width: "100%",
                        background:
                          "linear-gradient(90deg, rgba(255,255,255,0.04), rgba(255,255,255,0.02))",
                      }}
                    />
                  )}
                </div>

                {hoveredCompositionSegment && (
                  <div
                    style={{
                      display: "inline-flex",
                      alignItems: "center",
                      gap: 7,
                      marginTop: 12,
                      padding: "5px 9px",
                      borderRadius: 999,
                      background: "rgba(8,8,10,0.78)",
                      border: "1px solid rgba(255,255,255,0.09)",
                      color: "#f3ede0",
                      fontSize: 11,
                      boxShadow: "0 6px 16px rgba(0,0,0,0.26)",
                    }}
                  >
                    <span
                      style={{
                        width: 8,
                        height: 8,
                        borderRadius: 999,
                        background: hoveredCompositionSegment.color,
                        boxShadow: `0 0 10px ${hoveredCompositionSegment.color}`,
                        flexShrink: 0,
                      }}
                    />
                    <span>
                      {hoveredCompositionSegment.label}{" "}
                      {Math.round(hoveredCompositionSegment.percent)}%
                    </span>
                  </div>
                )}

                {!hoveredCompositionSegment && monsterComposition.total > 0 && (
                  <div
                    style={{
                      display: "inline-flex",
                      alignItems: "center",
                      gap: 6,
                      marginTop: 14,
                      color: "rgba(233, 214, 181, 0.76)",
                      fontSize: 12,
                      fontWeight: 600,
                      textShadow: "0 1px 12px rgba(0,0,0,0.3)",
                    }}
                  >
                    <span>Hover the bar for breakdown</span>
                  </div>
                )}

                {monsterComposition.total <= 0 && (
                  <div
                    style={{
                      marginTop: 8,
                      color: "rgba(245, 236, 222, 0.72)",
                      fontSize: 11,
                    }}
                  >
                    No yellow, orange, red, or purple monsters detected.
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      )}
    </>
  );
};

export default FogOfWarOverlay;
