import {
  memo,
  useCallback,
  useEffect,
  useId,
  useMemo,
  useRef,
  useState,
} from "react";
import { ExplorationPolygon, discoverArea } from "../api/player";
import { MapZone } from "../../models/MapZone";
import {
  EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
  getCachedExplorationPolygons,
  loadDiscoveredIds,
  pointInPolygon,
  saveDiscoveredIds,
} from "./exploration";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";

const MAP_PX = 588;
const ZONE_UNITS = 65536;
const FOG_PAD = 24;
const FOG_TOTAL_PX = MAP_PX + FOG_PAD * 2;
const EMPTY_HIGHLIGHTED_POLYGON_IDS: string[] = [];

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
  highlightedPolygonIds?: string[];
}

interface HoveredPolygonState {
  polygon: ExplorationPolygon;
}

interface FogVisualLayerProps {
  currentMap: MapZone;
  polygons: ExplorationPolygon[];
  discoveredPolygons: ExplorationPolygon[];
  hoveredPolygon: HoveredPolygonState | null;
  highlightedPolygonIdSet: Set<string>;
  borderFilterId: string;
  playerZoneWidth?: number;
  playerZoneHeight?: number;
  playerMapAreaX?: number;
  playerMapAreaY?: number;
  playerMapAreaWidth?: number;
  playerMapAreaHeight?: number;
  onSetTooltipFromEvent: (
    event: React.MouseEvent<SVGPolygonElement>,
    polygon: ExplorationPolygon,
  ) => void;
  onScheduleHideTooltip: () => void;
}

interface FogMaskCanvasProps {
  currentMap: MapZone;
  discoveredPolygons: ExplorationPolygon[];
  playerZoneWidth?: number;
  playerZoneHeight?: number;
  playerMapAreaX?: number;
  playerMapAreaY?: number;
  playerMapAreaWidth?: number;
  playerMapAreaHeight?: number;
}

interface MonsterCompositionSegment {
  label: string;
  count: number;
  color: string;
  glow: string;
  percent: number;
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
      label: "Grey",
      count: monsters.greyCount,
      color: "#adaba5",
      glow: "rgba(173, 171, 165, 0.55)",
    },
    {
      label: "Green",
      count: monsters.greenCount,
      color: "#87f753",
      glow: "rgba(135, 247, 83, 0.55)",
    },
    {
      label: "Blue",
      count: monsters.blueCount,
      color: "#5379f7",
      glow: "rgba(83, 121, 247, 0.55)",
    },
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
      dominantColor: "#adaba5",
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

function getPolygonHoverColor(): {
  fill: string;
  stroke: string;
} {
  return {
    fill: "rgba(214, 188, 126, 0.07)",
    stroke: "rgba(232, 214, 166, 0.46)",
  };
}

function areFogPolygonsEqual(
  a: ExplorationPolygon[] | undefined,
  b: ExplorationPolygon[],
): boolean {
  if (!a || a.length !== b.length) {
    return false;
  }

  return a.every((left, index) => {
    const right = b[index];
    if (
      left.npcId !== right.npcId ||
      left.name !== right.name ||
      left.discovered !== right.discovered ||
      left.points.length !== right.points.length ||
      JSON.stringify(left.tooltip) !== JSON.stringify(right.tooltip) ||
      JSON.stringify(left.progress) !== JSON.stringify(right.progress)
    ) {
      return false;
    }

    return left.points.every((point, pointIndex) => {
      const other = right.points[pointIndex];
      return point.x === other.x && point.y === other.y;
    });
  });
}

const FogMaskCanvas = memo(function FogMaskCanvas({
  currentMap,
  discoveredPolygons,
  playerZoneWidth,
  playerZoneHeight,
  playerMapAreaX,
  playerMapAreaY,
  playerMapAreaWidth,
  playerMapAreaHeight,
}: FogMaskCanvasProps) {
  const canvasRef = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;

    const ratio = window.devicePixelRatio || 1;
    canvas.width = FOG_TOTAL_PX * ratio;
    canvas.height = FOG_TOTAL_PX * ratio;
    canvas.style.width = `${FOG_TOTAL_PX}px`;
    canvas.style.height = `${FOG_TOTAL_PX}px`;

    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    ctx.clearRect(0, 0, FOG_TOTAL_PX, FOG_TOTAL_PX);
    ctx.fillStyle = "rgba(0,0,0,0.8)";
    ctx.fillRect(0, 0, FOG_TOTAL_PX, FOG_TOTAL_PX);

    ctx.globalCompositeOperation = "destination-out";
    ctx.shadowColor = "rgba(0,0,0,1)";
    ctx.shadowBlur = 14;

    for (const polygon of discoveredPolygons) {
      if (polygon.points.length === 0) continue;

      ctx.beginPath();
      polygon.points.forEach((point, index) => {
        const pixel = gameToPixel(
          point.x,
          point.y,
          currentMap,
          playerZoneWidth,
          playerZoneHeight,
          playerMapAreaX,
          playerMapAreaY,
          playerMapAreaWidth,
          playerMapAreaHeight,
        );
        const x = pixel.x + FOG_PAD;
        const y = pixel.y + FOG_PAD;
        if (index === 0) {
          ctx.moveTo(x, y);
        } else {
          ctx.lineTo(x, y);
        }
      });
      ctx.closePath();
      ctx.fillStyle = "rgba(0,0,0,1)";
      ctx.fill();
    }

    ctx.globalCompositeOperation = "source-over";
    ctx.shadowBlur = 0;
  }, [
    currentMap,
    discoveredPolygons,
    playerZoneWidth,
    playerZoneHeight,
    playerMapAreaX,
    playerMapAreaY,
    playerMapAreaWidth,
    playerMapAreaHeight,
  ]);

  return (
    <canvas
      ref={canvasRef}
      width={FOG_TOTAL_PX}
      height={FOG_TOTAL_PX}
      style={{
        position: "absolute",
        top: -FOG_PAD,
        left: -FOG_PAD,
        pointerEvents: "none",
        zIndex: 80,
      }}
    />
  );
});

const FogVisualLayer = memo(function FogVisualLayer({
  currentMap,
  polygons,
  discoveredPolygons,
  hoveredPolygon,
  highlightedPolygonIdSet,
  borderFilterId,
  playerZoneWidth,
  playerZoneHeight,
  playerMapAreaX,
  playerMapAreaY,
  playerMapAreaWidth,
  playerMapAreaHeight,
  onSetTooltipFromEvent,
  onScheduleHideTooltip,
}: FogVisualLayerProps) {
  const hoverColor = getPolygonHoverColor();

  return (
    <>
      <FogMaskCanvas
        currentMap={currentMap}
        discoveredPolygons={discoveredPolygons}
        playerZoneWidth={playerZoneWidth}
        playerZoneHeight={playerZoneHeight}
        playerMapAreaX={playerMapAreaX}
        playerMapAreaY={playerMapAreaY}
        playerMapAreaWidth={playerMapAreaWidth}
        playerMapAreaHeight={playerMapAreaHeight}
      />

      <svg
        width={MAP_PX}
        height={MAP_PX}
        style={{
          position: "absolute",
          top: 0,
          left: 0,
          pointerEvents: "none",
          zIndex: 81,
        }}
      >
        <defs>
          <filter
            id={borderFilterId}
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
            filter={`url(#${borderFilterId})`}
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
        {polygons
          .filter((poly) => highlightedPolygonIdSet.has(poly.npcId))
          .map((poly) => (
            <polygon
              key={`named-highlight-${poly.npcId}`}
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
              fill="rgba(220, 58, 58, 0.2)"
              stroke="rgba(255, 84, 84, 0.98)"
              strokeWidth="2.4"
              strokeDasharray="7 4"
              strokeLinejoin="round"
              strokeLinecap="round"
            />
          ))}
        {hoveredPolygon?.polygon && (
          <polygon
            points={polygonToSvgPoints(
              hoveredPolygon.polygon.points,
              currentMap,
              playerZoneWidth,
              playerZoneHeight,
              playerMapAreaX,
              playerMapAreaY,
              playerMapAreaWidth,
              playerMapAreaHeight,
            )}
            fill={hoverColor.fill}
            stroke={hoverColor.stroke}
            strokeWidth="1.6"
            strokeLinejoin="round"
            strokeLinecap="round"
          />
        )}
      </svg>

      <svg
        width={MAP_PX}
        height={MAP_PX}
        style={{
          position: "absolute",
          top: 0,
          left: 0,
          zIndex: 0,
          pointerEvents: "visiblePainted",
        }}
        onMouseLeave={onScheduleHideTooltip}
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
            onMouseEnter={(event) => onSetTooltipFromEvent(event, poly)}
            onMouseMove={(event) => onSetTooltipFromEvent(event, poly)}
            onMouseLeave={onScheduleHideTooltip}
          />
        ))}
      </svg>
    </>
  );
});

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
  highlightedPolygonIds = EMPTY_HIGHLIGHTED_POLYGON_IDS,
}) => {
  const { playerInfo } = usePlayerInfo();
  const overlayId = useId().replace(/:/g, "");
  const [polygons, setPolygons] = useState<ExplorationPolygon[]>([]);
  const [polygonsLoadedForZone, setPolygonsLoadedForZone] = useState<
    number | undefined
  >(undefined);
  const [hoveredPolygon, setHoveredPolygon] =
    useState<HoveredPolygonState | null>(null);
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
  // Tracks which zone the component is currently showing - used to discard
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
  const highlightedPolygonIdSet = useMemo(
    () => new Set(highlightedPolygonIds),
    [highlightedPolygonIds],
  );
  const isDungeonZone = currentMap?.ZoneType === "dungeon";

  const clearHideTooltipTimeout = useCallback(() => {
    if (hideTooltipTimeoutRef.current != null) {
      window.clearTimeout(hideTooltipTimeoutRef.current);
      hideTooltipTimeoutRef.current = null;
    }
  }, []);

  const dispatchAreaHover = useCallback(
    (polygon: ExplorationPolygon | null) => {
      const comp = polygon?.tooltip?.monsters
        ? getMonsterComposition(polygon.tooltip.monsters)
        : null;
      window.dispatchEvent(
        new CustomEvent("fog-area-hover", {
          detail: polygon
            ? {
                name: polygon.name,
                composition: comp,
                progress: polygon.progress,
                areaQuestDiscoveredCount:
                  polygon.tooltip?.quests?.areaQuestDiscoveredCount ?? 0,
                areaQuestCount: polygon.tooltip?.quests?.areaQuestCount ?? 0,
                namedMonsterKilledCount:
                  polygon.tooltip?.monsters?.namedDiscoveredCount ?? 0,
                namedMonsterCount: polygon.tooltip?.monsters?.namedCount ?? 0,
              }
            : null,
        }),
      );
    },
    [],
  );

  const hideTooltip = useCallback(() => {
    clearHideTooltipTimeout();
    setHoveredPolygon(null);
    dispatchAreaHover(null);
  }, [clearHideTooltipTimeout, dispatchAreaHover]);

  const scheduleHideTooltip = useCallback(() => {
    clearHideTooltipTimeout();
    hideTooltipTimeoutRef.current = window.setTimeout(() => {
      setHoveredPolygon(null);
      dispatchAreaHover(null);
      hideTooltipTimeoutRef.current = null;
    }, 90);
  }, [clearHideTooltipTimeout, dispatchAreaHover]);

  const setTooltipFromEvent = useCallback(
    (
      _event: React.MouseEvent<SVGPolygonElement>,
      polygon: ExplorationPolygon,
    ) => {
      clearHideTooltipTimeout();
      setHoveredPolygon({ polygon });
      dispatchAreaHover(polygon);
    },
    [clearHideTooltipTimeout, dispatchAreaHover],
  );

  const fetchPolygons = (
    zoneId: number,
    checkTeleport = false,
    force = false,
  ): Promise<void> => {
    const inFlight = polygonFetchesRef.current.get(zoneId);
    if (inFlight) {
      return inFlight;
    }

    const request = getCachedExplorationPolygons(zoneId, { force })
      .then((data) => {
        // Discard if player has already switched to a different zone
        if (currentZoneRef.current !== zoneId) return;
        // Zone has no fog-of-war data - mark as loaded with zero polygons so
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
        const previous = polygonsByZoneRef.current.get(zoneId);
        const polygonsChanged = !areFogPolygonsEqual(previous, merged);
        polygonsByZoneRef.current.set(
          zoneId,
          polygonsChanged ? merged : previous!,
        );
        if (polygonsChanged) {
          setPolygons(merged);
        }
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
                fetchPolygons(zoneId, false, true).finally(() => {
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
    // Do NOT reset localDiscoveredIds here - the per-zone Map persists across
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
    // Always fetch fresh - picks up server-side changes and updates the cache.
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

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type !== MessageType.RefetchExplorationPolygons) return;
    const zoneId: number | undefined = message.Data?.zoneId;
    if (zoneId == null || zoneId !== currentZoneRef.current) return;
    fetchPolygons(zoneId, false, true);
  });

  // Keep player position refs up to date for teleport checks
  useEffect(() => {
    playerXRef.current = playerZoneX;
    playerYRef.current = playerZoneY;
  }, [playerZoneX, playerZoneY]);

  // Check if player has entered an undiscovered polygon
  useEffect(() => {
    if (!currentMap || playerZoneX == null || playerZoneY == null) return;
    // polygonsZoneRef guards against running with stale polygons from the previous
    // zone - both effects run in the same React commit when the zone changes, so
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
      fetchPolygons(currentMap.ZoneID, false, true).finally(() => {
        discoveringRef.current = false;
      });
    });
    // currentMap?.ZoneID intentionally excluded - teleport is handled in fetchPolygons
  }, [playerZoneX, playerZoneY]);

  const borderFilterId = `polygon-border-soften-${overlayId}`;

  const discoveredPolygons = useMemo(
    () => polygons.filter((p) => p.discovered),
    [polygons],
  );

  if (!currentMap) return null;
  if (isDungeonZone) return null;
  if (polygonsLoadedForZone === currentMap.ZoneID && polygons.length === 0)
    return null;

  return (
    <FogVisualLayer
      currentMap={currentMap}
      polygons={polygons}
      discoveredPolygons={discoveredPolygons}
      hoveredPolygon={hoveredPolygon}
      highlightedPolygonIdSet={highlightedPolygonIdSet}
      borderFilterId={borderFilterId}
      playerZoneWidth={playerZoneWidth}
      playerZoneHeight={playerZoneHeight}
      playerMapAreaX={playerMapAreaX}
      playerMapAreaY={playerMapAreaY}
      playerMapAreaWidth={playerMapAreaWidth}
      playerMapAreaHeight={playerMapAreaHeight}
      onSetTooltipFromEvent={setTooltipFromEvent}
      onScheduleHideTooltip={scheduleHideTooltip}
    />
  );
};

export default FogOfWarOverlay;
