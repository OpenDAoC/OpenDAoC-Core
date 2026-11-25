import { getBundledZoneBounds } from "./mapCoordinates";
import { AtlasContext, HabitatSpot } from "./zoneAtlas";
import { memo, useContext, useEffect, useMemo, useRef, useState } from "react";
import { ExplorationPolygon } from "../api/player";
import { MapZone } from "../../models/MapZone";
import {
  EXPLORATION_POLYGONS_CACHE_CLEARED_EVENT,
  getCachedExplorationPolygons,
  isPlayerNotReadyResponse,
} from "./exploration";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { useListen } from "../../hooks/useListen";
import { MessageType } from "../../websockets/MessageType";

const MAP_PX = 588;
const ZONE_UNITS = 65536;
const POLYGON_FETCH_RETRY_MS = 3000;
const CATCH_UP_FETCH_COOLDOWN_MS = 2000;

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
  const bounds = map && getBundledZoneBounds(map.ZoneID);
  if (bounds)
    return {
      x: ((x - bounds.offsetX) / bounds.width) * MAP_PX,
      y: ((y - bounds.offsetY) / bounds.height) * MAP_PX,
    };
  // Priority 2: zone_data.json MapFix (cities)
  if (
    map?.MapFixStartX != null &&
    map.MapFixWidth &&
    map.MapFixStartY != null
  ) {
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

/** Zone units per bestiary habitat cell (ZoneBestiary.HabitatCell on the server). */
const HABITAT_CELL = 4096;

/**
 * Where the picked bestiary creature lives, as a warm heatmap: each habitat
 * cell is a soft blob weighted by how many of the species spawn there, and the
 * summed density is coloured from pale amber (a few) to deep red (a camp).
 */
function BestiaryHeatmap({
  spots,
  project,
}: {
  spots: HabitatSpot[];
  project: (x: number, y: number) => { x: number; y: number };
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const ctx = canvasRef.current?.getContext("2d", {
      willReadFrequently: true,
    });
    if (!ctx) return;
    ctx.clearRect(0, 0, MAP_PX, MAP_PX);
    if (!spots.length) return;
    const origin = project(0, 0);
    const step = project(HABITAT_CELL, 0);
    const radius = Math.max(14, Math.abs(step.x - origin.x) * 0.95);
    const most = Math.max(...spots.map((spot) => spot.count ?? 1));
    for (const spot of spots) {
      const at = project(spot.x, spot.y);
      const weight = 0.3 + 0.6 * Math.sqrt((spot.count ?? 1) / most);
      const gradient = ctx.createRadialGradient(
        at.x,
        at.y,
        0,
        at.x,
        at.y,
        radius,
      );
      gradient.addColorStop(0, `rgba(0, 0, 0, ${weight})`);
      gradient.addColorStop(1, "rgba(0, 0, 0, 0)");
      ctx.fillStyle = gradient;
      ctx.beginPath();
      ctx.arc(at.x, at.y, radius, 0, Math.PI * 2);
      ctx.fill();
    }
    const image = ctx.getImageData(0, 0, MAP_PX, MAP_PX);
    const data = image.data;
    for (let i = 0; i < data.length; i += 4) {
      const density = data[i + 3] / 255;
      if (!density) continue;
      data[i] = 255 - Math.round(60 * density);
      data[i + 1] = Math.round(214 - 184 * density);
      data[i + 2] = Math.round(90 - 70 * density);
      data[i + 3] = Math.round(255 * Math.min(0.78, 0.15 + density * 0.8));
    }
    ctx.putImageData(image, 0, 0);
  }, [spots, project]);
  return (
    <canvas
      data-bestiary-heatmap=""
      ref={canvasRef}
      width={MAP_PX}
      height={MAP_PX}
      style={{
        position: "absolute",
        top: 0,
        left: 0,
        width: MAP_PX,
        height: MAP_PX,
        pointerEvents: "none",
        zIndex: 81,
      }}
    />
  );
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

  const lastCatchUpFetchRef = useRef(0);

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
    setPolygons(polygonsByZoneRef.current.get(zoneId) ?? []);
    fetchPolygons(zoneId, force ? { force: true } : undefined);
  };

  useEffect(() => {
    if (!currentMap) return;
    if (currentMap.ZoneType === "dungeon") {
      currentZoneRef.current = currentMap.ZoneID;
      hideTooltip();
      setPolygons([]);
      return;
    }
    showZone(currentMap.ZoneID, false);
  }, [currentMap?.ZoneID, currentMap?.ZoneType]);

  // Another character: everything cached belongs to the old one.
  const playerNameRef = useRef(playerInfo?.name);
  useEffect(() => {
    if (playerNameRef.current === playerInfo?.name) return;
    playerNameRef.current = playerInfo?.name;
    if (currentMap && currentMap.ZoneType !== "dungeon")
      showZone(currentMap.ZoneID, true);
  }, [playerInfo?.name]);

  useEffect(() => {
    const handleCacheCleared = () => {
      polygonFetchesRef.current.clear();
      polygonsByZoneRef.current.clear();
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

  // Refresh discovery progress when the player reopens the map.
  const catchUp = (): void => {
    const zoneId = currentZoneRef.current;
    if (zoneId == null || isDungeonZone) return;
    const now = Date.now();
    if (now - lastCatchUpFetchRef.current < CATCH_UP_FETCH_COOLDOWN_MS) return;
    lastCatchUpFetchRef.current = now;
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
    };
  }, []);

  useListen("btwebsocketmessage", (wspayload: any) => {
    const message = wspayload.payload;
    if (message.Type !== MessageType.RefetchExplorationPolygons) return;
    const zoneId: number | undefined = message.Data?.zoneId;
    if (zoneId == null || zoneId !== currentZoneRef.current) return;
    polygonFetchesRef.current.delete(zoneId);
    polygonsByZoneRef.current.delete(zoneId);
    fetchPolygons(zoneId, { force: true });
  });

  const atlas = useContext(AtlasContext);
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

  const projectHabitat = useMemo(
    () => (x: number, y: number) =>
      gameToPixel(
        x,
        y,
        currentMap,
        playerZoneWidth,
        playerZoneHeight,
        playerMapAreaX,
        playerMapAreaY,
        playerMapAreaWidth,
        playerMapAreaHeight,
      ),
    [
      currentMap,
      playerZoneWidth,
      playerZoneHeight,
      playerMapAreaX,
      playerMapAreaY,
      playerMapAreaWidth,
      playerMapAreaHeight,
    ],
  );

  if (!currentMap) return null;

  return (
    <>
      {atlas.habitats.length > 0 && (
        <BestiaryHeatmap spots={atlas.habitats} project={projectHabitat} />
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
        <defs>
          <filter
            id="atlas-clouds"
            x="0"
            y="0"
            width={MAP_PX}
            height={MAP_PX}
            filterUnits="userSpaceOnUse"
            colorInterpolationFilters="sRGB"
          >
            <feTurbulence
              type="fractalNoise"
              baseFrequency=".015 .027"
              numOctaves="4"
              seed="17"
              result="wind"
            />
            <feDisplacementMap
              in="SourceGraphic"
              in2="wind"
              scale="104"
              xChannelSelector="R"
              yChannelSelector="G"
              result="banks"
            />
            <feColorMatrix
              in="wind"
              type="matrix"
              values="0 0 0 0 .89  0 0 0 0 .91  0 0 0 0 .87  2.3 0 0 0 -.67"
              result="vapor"
            />
            <feComposite in="vapor" in2="banks" operator="in" result="wisps" />
            <feMerge>
              <feMergeNode in="banks" />
              <feMergeNode in="wisps" />
            </feMerge>
          </filter>
          <radialGradient id="atlas-mist">
            <stop stopColor="#879e9d" stopOpacity=".77" />
            <stop offset=".45" stopColor="#80999a" stopOpacity=".68" />
            <stop offset=".76" stopColor="#657c83" stopOpacity=".36" />
            <stop offset="1" stopColor="#536971" stopOpacity="0" />
          </radialGradient>
        </defs>
        {atlas.points.length > 0 && (
          <g filter="url(#atlas-clouds)">
            {atlas.points.map((p) => {
              const pixel = gameToPixel(
                p.x,
                p.y,
                currentMap,
                playerZoneWidth,
                playerZoneHeight,
                playerMapAreaX,
                playerMapAreaY,
                playerMapAreaWidth,
                playerMapAreaHeight,
              );
              return (
                <ellipse
                  data-fog-bank=""
                  key={p.x + "/" + p.y}
                  cx={Math.max(0, Math.min(MAP_PX, pixel.x))}
                  cy={Math.max(0, Math.min(MAP_PX, pixel.y))}
                  rx={136}
                  ry={90}
                  transform={`rotate(-16 ${Math.max(0, Math.min(MAP_PX, pixel.x))} ${Math.max(0, Math.min(MAP_PX, pixel.y))})`}
                  fill="url(#atlas-mist)"
                />
              );
            })}
          </g>
        )}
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
