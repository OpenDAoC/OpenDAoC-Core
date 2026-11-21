import { memo, useEffect, useMemo, useRef, useState } from "react";
import { ExplorationPolygon } from "../api/player";
import { MapZone } from "../../models/MapZone";
import {
  EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
  getCachedExplorationPolygons,
  isPlayerNotReadyResponse,
} from "./exploration";
import {
  MapFogState,
  fetchMapFog,
  fogCellIndex,
  mergeFogCells,
  stampFog,
} from "./mapFog";
import MapFogLayer, { FogRect } from "./MapFogLayer";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";

const MAP_PX = 588;
const ZONE_UNITS = 65536;
const POLYGON_FETCH_RETRY_MS = 3000;
const FOG_FETCH_RETRY_MS = 3000;
const CATCH_UP_FETCH_COOLDOWN_MS = 2000;
export const BTMAP_PLAYER_POSITION_EVENT = "btmap-player-position";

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

const FogOfWarOverlay: React.FC<FogOfWarOverlayProps> = ({
  currentMap,
  playerZoneWidth,
  playerZoneHeight,
  playerMapAreaX,
  playerMapAreaY,
  playerMapAreaWidth,
  playerMapAreaHeight,
  highlightedPolygonIds = [],
}) => {
  const { playerInfo } = usePlayerInfo();
  const [polygons, setPolygons] = useState<ExplorationPolygon[]>([]);
  const [hoveredPolygon, setHoveredPolygon] =
    useState<HoveredPolygonState | null>(null);
  const hoveredPolygonRef = useRef<ExplorationPolygon | null>(null);
  const hideTooltipTimeoutRef = useRef<number | null>(null);
  // The zone the overlay is showing; late replies for another zone are dropped.
  const currentZoneRef = useRef<number | undefined>(undefined);
  const polygonFetchesRef = useRef<Map<number, Promise<void>>>(new Map());
  const polygonsByZoneRef = useRef<Map<number, ExplorationPolygon[]>>(
    new Map(),
  );
  const polygonRetryRef = useRef<number | null>(null);

  // Fog of war. The server keeps the reveal grid; while the map is open the
  // launcher predicts new reveals from the player position with the same rule,
  // so the fog clears as you walk without any traffic, and the grid is only
  // fetched when a zone is shown.
  const [fog, setFog] = useState<MapFogState | null>(null);
  const [fogVersion, setFogVersion] = useState(0);
  const [fogUnavailable, setFogUnavailable] = useState(false);
  const fogRef = useRef<MapFogState | null>(null);
  const fogByZoneRef = useRef<Map<number, MapFogState>>(new Map());
  const fogFetchesRef = useRef<Map<number, Promise<void>>>(new Map());
  const fogRetryRef = useRef<number | null>(null);
  const lastCellRef = useRef<{ zoneId: number; cell: number } | null>(null);
  const lastCatchUpFetchRef = useRef(0);

  const playerPositionRef = useRef<{
    zoneId: number;
    x: number;
    y: number;
  } | null>(null);

  const hoverColor = getPolygonHoverColor();
  const highlightedPolygonIdSet = useMemo(
    () => new Set(highlightedPolygonIds),
    [highlightedPolygonIds],
  );
  const isDungeonZone = currentMap?.ZoneType === "dungeon";

  const clearHideTooltipTimeout = () => {
    if (hideTooltipTimeoutRef.current != null) {
      window.clearTimeout(hideTooltipTimeoutRef.current);
      hideTooltipTimeoutRef.current = null;
    }
  };

  const dispatchAreaHover = (polygon: ExplorationPolygon | null) => {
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
  };

  const hideTooltip = () => {
    clearHideTooltipTimeout();
    if (hoveredPolygonRef.current === null) return;
    hoveredPolygonRef.current = null;
    setHoveredPolygon(null);
    dispatchAreaHover(null);
  };

  const scheduleHideTooltip = () => {
    clearHideTooltipTimeout();
    hideTooltipTimeoutRef.current = window.setTimeout(() => {
      hideTooltip();
      hideTooltipTimeoutRef.current = null;
    }, 90);
  };

  const setTooltipFromEvent = (
    _event: React.MouseEvent<SVGPolygonElement>,
    polygon: ExplorationPolygon,
  ) => {
    clearHideTooltipTimeout();
    if (hoveredPolygonRef.current === polygon) return;
    hoveredPolygonRef.current = polygon;
    setHoveredPolygon({ polygon });
    dispatchAreaHover(polygon);
  };

  // ------------------------------------------------------------ fog

  /** Reveals around the player, as the server does, when they enter a new cell. */
  const predictReveal = (): void => {
    const state = fogRef.current;
    const position = playerPositionRef.current;
    if (!state || !state.enabled || !position) return;
    if (position.zoneId !== state.zoneId) return;
    const cell = fogCellIndex(
      position.x,
      position.y,
      state.zoneWidth,
      state.zoneHeight,
    );
    const last = lastCellRef.current;
    if (
      cell < 0 ||
      (last && last.zoneId === state.zoneId && last.cell === cell)
    )
      return;
    lastCellRef.current = { zoneId: state.zoneId, cell };
    if (
      stampFog(
        state.cells,
        cell,
        state.zoneWidth,
        state.zoneHeight,
        state.revealRadius,
      )
    )
      setFogVersion((v) => v + 1);
  };

  const showFog = (state: MapFogState | null) => {
    fogRef.current = state;
    lastCellRef.current = null;
    setFog(state);
    setFogVersion((v) => v + 1);
    predictReveal();
  };

  const scheduleFogRetry = (zoneId: number): void => {
    if (fogRetryRef.current != null) return;
    fogRetryRef.current = window.setTimeout(() => {
      fogRetryRef.current = null;
      if (currentZoneRef.current === zoneId) loadFog(zoneId);
    }, FOG_FETCH_RETRY_MS);
  };

  const loadFog = (zoneId: number): Promise<void> => {
    const inFlight = fogFetchesRef.current.get(zoneId);
    if (inFlight) return inFlight;

    const request = fetchMapFog(zoneId)
      .then((result) => {
        if (currentZoneRef.current !== zoneId) return;
        if (result === "dungeon") {
          setFogUnavailable(true);
          showFog(null);
          return;
        }
        if (!result) {
          scheduleFogRetry(zoneId);
          return;
        }
        // Keep reveals predicted while the reply was on its way.
        const known = fogByZoneRef.current.get(zoneId);
        if (known) mergeFogCells(result.cells, known.cells);
        fogByZoneRef.current.set(zoneId, result);
        setFogUnavailable(!result.enabled);
        showFog(result);
      })
      .catch((error) => {
        console.error(`[Map] Failed to load map fog for zone ${zoneId}`, error);
        scheduleFogRetry(zoneId);
      })
      .finally(() => {
        if (fogFetchesRef.current.get(zoneId) === request)
          fogFetchesRef.current.delete(zoneId);
      });
    fogFetchesRef.current.set(zoneId, request);
    return request;
  };

  // ------------------------------------------------------------ hover areas

  const schedulePolygonRetry = (zoneId: number): void => {
    if (polygonRetryRef.current != null) return;
    polygonRetryRef.current = window.setTimeout(() => {
      polygonRetryRef.current = null;
      if (currentZoneRef.current !== zoneId) return;
      fetchPolygons(zoneId, { force: true });
    }, POLYGON_FETCH_RETRY_MS);
  };

  const fetchPolygons = (
    zoneId: number,
    options?: { force?: boolean },
  ): Promise<void> => {
    const inFlight = polygonFetchesRef.current.get(zoneId);
    if (inFlight) return inFlight;

    const request = getCachedExplorationPolygons(zoneId, options)
      .then((data) => {
        if (currentZoneRef.current !== zoneId) return;
        if (isPlayerNotReadyResponse(data)) {
          schedulePolygonRetry(zoneId);
          return;
        }
        const next = data?.success ? (data.polygons ?? []) : [];
        polygonsByZoneRef.current.set(zoneId, next);
        setPolygons(next);
      })
      .catch((error) => {
        console.error(
          `[Map] Failed to load exploration polygons for zone ${zoneId}`,
          error,
        );
        schedulePolygonRetry(zoneId);
      })
      .finally(() => {
        if (polygonFetchesRef.current.get(zoneId) === request)
          polygonFetchesRef.current.delete(zoneId);
      });

    polygonFetchesRef.current.set(zoneId, request);
    return request;
  };

  // ------------------------------------------------------------ lifecycle

  const showZone = (zoneId: number, force: boolean) => {
    currentZoneRef.current = zoneId;
    hideTooltip();
    const cachedFog = fogByZoneRef.current.get(zoneId) ?? null;
    setFogUnavailable(cachedFog ? !cachedFog.enabled : false);
    showFog(cachedFog);
    setPolygons(polygonsByZoneRef.current.get(zoneId) ?? []);
    loadFog(zoneId);
    fetchPolygons(zoneId, force ? { force: true } : undefined);
  };

  useEffect(() => {
    if (!currentMap) return;
    if (currentMap.ZoneType === "dungeon") {
      currentZoneRef.current = currentMap.ZoneID;
      hideTooltip();
      setPolygons([]);
      showFog(null);
      return;
    }
    showZone(currentMap.ZoneID, false);
  }, [currentMap?.ZoneID, currentMap?.ZoneType]);

  // Another character: everything cached belongs to the old one.
  const playerNameRef = useRef(playerInfo?.name);
  useEffect(() => {
    if (playerNameRef.current === playerInfo?.name) return;
    playerNameRef.current = playerInfo?.name;
    fogByZoneRef.current.clear();
    fogFetchesRef.current.clear();
    if (currentMap && currentMap.ZoneType !== "dungeon")
      showZone(currentMap.ZoneID, true);
  }, [playerInfo?.name]);

  useEffect(() => {
    const handleCacheCleared = () => {
      polygonFetchesRef.current.clear();
      polygonsByZoneRef.current.clear();
      fogFetchesRef.current.clear();
      fogByZoneRef.current.clear();
      hideTooltip();
      setPolygons([]);
      if (currentMap && currentMap.ZoneType !== "dungeon")
        showZone(currentMap.ZoneID, true);
    };

    window.addEventListener(
      EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
      handleCacheCleared,
    );
    return () =>
      window.removeEventListener(
        EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
        handleCacheCleared,
      );
  }, [currentMap]);

  // Showing the window is when the server's grid may be ahead of ours: the
  // player walked around with the map closed.
  const catchUp = (): void => {
    const zoneId = currentZoneRef.current;
    if (zoneId == null || isDungeonZone) return;
    const now = Date.now();
    if (now - lastCatchUpFetchRef.current < CATCH_UP_FETCH_COOLDOWN_MS) return;
    lastCatchUpFetchRef.current = now;
    loadFog(zoneId);
    fetchPolygons(zoneId, { force: true });
  };

  useEffect(() => {
    const handleVisibilityChange = () => {
      if (!document.hidden) catchUp();
    };
    document.addEventListener("visibilitychange", handleVisibilityChange);
    return () =>
      document.removeEventListener("visibilitychange", handleVisibilityChange);
  }, [isDungeonZone]);

  // The game can raise an already-visible window from Rust, which produces no
  // visibility transition of its own.
  useListen("force_show", (payload: any) => {
    if (payload?.payload?.url !== window.location.pathname) return;
    catchUp();
  });

  useEffect(() => {
    return () => {
      clearHideTooltipTimeout();
      if (polygonRetryRef.current != null)
        window.clearTimeout(polygonRetryRef.current);
      if (fogRetryRef.current != null) window.clearTimeout(fogRetryRef.current);
    };
  }, []);

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type !== MessageType.RefetchExplorationPolygons) return;
    const zoneId: number | undefined = message.Data?.zoneId;
    if (zoneId == null || zoneId !== currentZoneRef.current) return;
    polygonFetchesRef.current.delete(zoneId);
    polygonsByZoneRef.current.delete(zoneId);
    fetchPolygons(zoneId);
  });

  useEffect(() => {
    const handlePlayerPosition = (event: Event) => {
      const detail = (
        event as CustomEvent<{ zoneId?: number; x?: number; y?: number }>
      ).detail;
      if (detail?.zoneId == null || detail.x == null || detail.y == null)
        return;
      playerPositionRef.current = {
        zoneId: detail.zoneId,
        x: detail.x,
        y: detail.y,
      };
      predictReveal();
    };

    window.addEventListener(BTMAP_PLAYER_POSITION_EVENT, handlePlayerPosition);
    return () =>
      window.removeEventListener(
        BTMAP_PLAYER_POSITION_EVENT,
        handlePlayerPosition,
      );
  }, []);

  const zoneWidth = fog?.zoneWidth ?? playerZoneWidth;
  const zoneHeight = fog?.zoneHeight ?? playerZoneHeight;
  const fogRect = useMemo<FogRect>(() => {
    const w = zoneWidth && zoneWidth > 0 ? zoneWidth : ZONE_UNITS;
    const h = zoneHeight && zoneHeight > 0 ? zoneHeight : ZONE_UNITS;
    const args = [
      currentMap,
      zoneWidth,
      zoneHeight,
      playerMapAreaX,
      playerMapAreaY,
      playerMapAreaWidth,
      playerMapAreaHeight,
    ] as const;
    const a = gameToPixel(0, 0, ...args);
    const b = gameToPixel(w, h, ...args);
    return { x: a.x, y: a.y, w: b.x - a.x, h: b.y - a.y };
  }, [
    currentMap,
    zoneWidth,
    zoneHeight,
    playerMapAreaX,
    playerMapAreaY,
    playerMapAreaWidth,
    playerMapAreaHeight,
  ]);

  const toSvgPoints = (points: { x: number; y: number }[]) =>
    polygonToSvgPoints(
      points,
      currentMap,
      playerZoneWidth,
      playerZoneHeight,
      playerMapAreaX,
      playerMapAreaY,
      playerMapAreaWidth,
      playerMapAreaHeight,
    );

  if (!currentMap) return null;
  if (isDungeonZone) return null;

  return (
    <>
      {!fogUnavailable && (
        <MapFogLayer
          cells={fog?.zoneId === currentMap.ZoneID ? fog.cells : null}
          version={fogVersion}
          rect={fogRect}
        />
      )}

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
        {polygons
          .filter((poly) => highlightedPolygonIdSet.has(poly.npcId))
          .map((poly) => (
            <polygon
              key={`named-highlight-${poly.npcId}`}
              points={toSvgPoints(poly.points)}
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
            points={toSvgPoints(hoveredPolygon.polygon.points)}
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
        onMouseLeave={scheduleHideTooltip}
      >
        {polygons.map((poly, i) => (
          <polygon
            key={`hover-${poly.npcId}-${i}`}
            points={toSvgPoints(poly.points)}
            fill="rgba(255,255,255,0.01)"
            stroke="none"
            style={{ pointerEvents: "all" }}
            onMouseEnter={(event) => setTooltipFromEvent(event, poly)}
            onMouseMove={(event) => setTooltipFromEvent(event, poly)}
            onMouseLeave={scheduleHideTooltip}
          />
        ))}
      </svg>
    </>
  );
};

export default memo(FogOfWarOverlay, (prev, next) => {
  return (
    prev.currentMap === next.currentMap &&
    prev.playerZoneWidth === next.playerZoneWidth &&
    prev.playerZoneHeight === next.playerZoneHeight &&
    prev.playerMapAreaX === next.playerMapAreaX &&
    prev.playerMapAreaY === next.playerMapAreaY &&
    prev.playerMapAreaWidth === next.playerMapAreaWidth &&
    prev.playerMapAreaHeight === next.playerMapAreaHeight &&
    prev.highlightedPolygonIds === next.highlightedPolygonIds
  );
});
