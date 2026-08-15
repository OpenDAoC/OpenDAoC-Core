import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { MapMarker, Quest } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import { BT_TOOLTIP_SURFACE_CLASS } from "../design-system";
import { getMapMarkerDrawCoords } from "./mapCoordinates";
import {
  getHeatmapCanvasPoint,
  getQuestHeatmapTooltipEntries,
  getQuestIdsWithVisibleHeatmapAlpha,
  HEATMAP_ALPHA_THRESHOLD,
  HEATMAP_INTENSITY,
  HEATMAP_RADIUS,
} from "./questHeatmapTooltip";

interface MapHeatmapProps {
  currentMap: MapZone | undefined;
  markers: MapMarker[];
  quests: Quest[];
}

interface HeatmapHover {
  canvasX: number;
  canvasY: number;
  clientX: number;
  clientY: number;
  zoneId: number | undefined;
}

interface HeatmapRaster {
  displayAlpha: Uint8ClampedArray;
  contributorAlphaByQuestId: Map<number, Uint8ClampedArray>;
}

const HEATMAP_WIDTH = 588;
const HEATMAP_HEIGHT = 588;
const HOVER_DISMISS_DELAY_MS = 300;

const drawHeatmapPoint = (
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
) => {
  const gradient = ctx.createRadialGradient(x, y, 0, x, y, HEATMAP_RADIUS);
  gradient.addColorStop(0, `rgba(155, 0, 0, ${HEATMAP_INTENSITY})`);
  gradient.addColorStop(1, "rgba(155, 0, 0, 0)");
  ctx.fillStyle = gradient;
  ctx.beginPath();
  ctx.arc(x, y, HEATMAP_RADIUS, 0, Math.PI * 2);
  ctx.fill();
};

const extractAlpha = (imageData: ImageData): Uint8ClampedArray => {
  const alpha = new Uint8ClampedArray(HEATMAP_WIDTH * HEATMAP_HEIGHT);
  for (let source = 3, target = 0; target < alpha.length; source += 4) {
    alpha[target++] = imageData.data[source];
  }
  return alpha;
};

const MapHeatmap: React.FC<MapHeatmapProps> = ({
  currentMap,
  markers,
  quests,
}) => {
  const heatmapCanvas = useRef<HTMLCanvasElement>(null);
  const tooltipRef = useRef<HTMLDivElement>(null);
  // Reuse backing canvases when live marker updates redraw the same quests.
  // Hover reads their compact alpha snapshots rather than synchronously reading
  // every 588px canvas on every pointer event.
  const contributorCanvasesRef = useRef<Map<number, HTMLCanvasElement>>(
    new Map(),
  );
  const rasterRef = useRef<HeatmapRaster | null>(null);
  const hoverDismissTimeoutRef = useRef<
    ReturnType<typeof setTimeout> | undefined
  >(undefined);

  const zoneMarkers = useMemo(
    () => markers.filter((marker) => marker.zoneId === currentMap?.ZoneID),
    [markers, currentMap?.ZoneID],
  );
  const markerPoints = useMemo(
    () =>
      zoneMarkers.flatMap((marker) => {
        const point = getMapMarkerDrawCoords(marker, currentMap);
        return Number.isFinite(point.x) && Number.isFinite(point.y)
          ? [{ marker, ...point }]
          : [];
      }),
    [currentMap, zoneMarkers],
  );

  // Keep a map point, not a snapshot of quest text, so live quest and marker
  // updates immediately refresh (or dismiss) an already-visible tooltip.
  const [heatmapHover, setHeatmapHover] = useState<HeatmapHover | null>(null);
  const [heatmapRasterVersion, setHeatmapRasterVersion] = useState(0);
  const [tooltipPosition, setTooltipPosition] = useState({ left: 0, top: 0 });

  const getContributingQuestIds = (x: number, y: number) => {
    const raster = rasterRef.current;
    const alphaByQuestId = new Map<number, number>();
    if (!raster) return new Set<number>();

    const pixel = y * HEATMAP_WIDTH + x;
    for (const [questId, alpha] of raster.contributorAlphaByQuestId) {
      alphaByQuestId.set(questId, alpha[pixel] ?? 0);
    }
    return getQuestIdsWithVisibleHeatmapAlpha(alphaByQuestId);
  };

  const tooltipEntries = useMemo(
    () =>
      heatmapHover
        ? getQuestHeatmapTooltipEntries(
            markerPoints,
            { x: heatmapHover.canvasX, y: heatmapHover.canvasY },
            quests,
            getContributingQuestIds(
              Math.floor(heatmapHover.canvasX),
              Math.floor(heatmapHover.canvasY),
            ),
          )
        : [],
    [heatmapHover, heatmapRasterVersion, markerPoints, quests],
  );

  const clearHoverDismissTimeout = () => {
    if (hoverDismissTimeoutRef.current) {
      clearTimeout(hoverDismissTimeoutRef.current);
      hoverDismissTimeoutRef.current = undefined;
    }
  };

  const scheduleHoverDismissal = () => {
    clearHoverDismissTimeout();
    // The body portal is offset from the map, so retain the hover long enough
    // to cross that gap and interact with a long, scrollable tooltip.
    hoverDismissTimeoutRef.current = setTimeout(
      () => setHeatmapHover(null),
      HOVER_DISMISS_DELAY_MS,
    );
  };

  useEffect(() => () => clearHoverDismissTimeout(), []);

  useEffect(() => {
    if (
      heatmapHover &&
      (heatmapHover.zoneId !== currentMap?.ZoneID ||
        tooltipEntries.length === 0)
    ) {
      setHeatmapHover(null);
    }
  }, [currentMap?.ZoneID, heatmapHover, tooltipEntries.length]);

  // Position only when the tooltip is opened (or its content changes enough to
  // affect clamping). The frozen anchor prevents it from chasing the pointer
  // while the player moves toward the portal.
  useLayoutEffect(() => {
    if (!heatmapHover || !tooltipRef.current) return;

    const padding = 8;
    const offset = 10;
    const bounds = tooltipRef.current.getBoundingClientRect();
    const maxLeft = Math.max(
      padding,
      window.innerWidth - bounds.width - padding,
    );
    const maxTop = Math.max(
      padding,
      window.innerHeight - bounds.height - padding,
    );
    const left = Math.min(
      Math.max(padding, heatmapHover.clientX + offset),
      maxLeft,
    );
    const top = Math.min(
      Math.max(padding, heatmapHover.clientY + offset),
      maxTop,
    );

    setTooltipPosition((previous) =>
      previous.left === left && previous.top === top ? previous : { left, top },
    );
  }, [heatmapHover?.clientX, heatmapHover?.clientY, tooltipEntries.length]);

  const sampleHeatmapPointer = (clientX: number, clientY: number) => {
    clearHoverDismissTimeout();
    const canvas = heatmapCanvas.current;
    const raster = rasterRef.current;
    if (!canvas || !raster) return;

    const point = getHeatmapCanvasPoint(
      clientX,
      clientY,
      canvas.getBoundingClientRect(),
      canvas.width,
      canvas.height,
    );
    if (!point) {
      setHeatmapHover(null);
      return;
    }

    const canvasX = Math.floor(point.x);
    const canvasY = Math.floor(point.y);
    const alpha = raster.displayAlpha[canvasY * HEATMAP_WIDTH + canvasX] ?? 0;
    if (alpha <= HEATMAP_ALPHA_THRESHOLD) {
      setHeatmapHover(null);
      return;
    }

    setHeatmapHover((previous) => ({
      canvasX: point.x,
      canvasY: point.y,
      // Do not move an open portal. A changed zone is a new hover.
      clientX:
        previous && previous.zoneId === currentMap?.ZoneID
          ? previous.clientX
          : clientX,
      clientY:
        previous && previous.zoneId === currentMap?.ZoneID
          ? previous.clientY
          : clientY,
      zoneId: currentMap?.ZoneID,
    }));
  };

  // FogOfWar's positioned SVG polygons are intentionally interactive and can
  // sit above this canvas. Listen on their shared transformed map container so
  // both polygon hover and heatmap sampling receive the same pointer movement.
  useEffect(() => {
    const interactionSurface = heatmapCanvas.current?.parentElement;
    if (!interactionSurface) return;

    const onMouseMove = (event: MouseEvent) =>
      sampleHeatmapPointer(event.clientX, event.clientY);
    interactionSurface.addEventListener("mousemove", onMouseMove);
    interactionSurface.addEventListener("mouseenter", clearHoverDismissTimeout);
    interactionSurface.addEventListener("mouseleave", scheduleHoverDismissal);
    return () => {
      interactionSurface.removeEventListener("mousemove", onMouseMove);
      interactionSurface.removeEventListener(
        "mouseenter",
        clearHoverDismissTimeout,
      );
      interactionSurface.removeEventListener(
        "mouseleave",
        scheduleHoverDismissal,
      );
    };
  }, [currentMap?.ZoneID, markerPoints, heatmapRasterVersion]);

  useEffect(() => {
    const canvas = heatmapCanvas.current;
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    ctx.clearRect(0, 0, canvas.width, canvas.height);
    const activeQuestIds = new Set(
      markerPoints.flatMap((point) =>
        point.marker.questId == null ? [] : [point.marker.questId],
      ),
    );
    for (const [questId, contributorCanvas] of contributorCanvasesRef.current) {
      if (!activeQuestIds.has(questId)) {
        contributorCanvasesRef.current.delete(questId);
        continue;
      }
      contributorCanvas
        .getContext("2d")
        ?.clearRect(0, 0, HEATMAP_WIDTH, HEATMAP_HEIGHT);
    }

    for (const point of markerPoints) {
      drawHeatmapPoint(ctx, point.x, point.y);

      const questId = point.marker.questId;
      if (questId == null) continue;

      let contributorCanvas = contributorCanvasesRef.current.get(questId);
      if (!contributorCanvas) {
        contributorCanvas = document.createElement("canvas");
        contributorCanvas.width = HEATMAP_WIDTH;
        contributorCanvas.height = HEATMAP_HEIGHT;
        contributorCanvasesRef.current.set(questId, contributorCanvas);
      }
      const contributorContext = contributorCanvas.getContext("2d");
      if (contributorContext) {
        drawHeatmapPoint(contributorContext, point.x, point.y);
      }
    }

    const contributorAlphaByQuestId = new Map<number, Uint8ClampedArray>();
    for (const [questId, contributorCanvas] of contributorCanvasesRef.current) {
      const contributorContext = contributorCanvas.getContext("2d");
      if (contributorContext) {
        contributorAlphaByQuestId.set(
          questId,
          extractAlpha(
            contributorContext.getImageData(
              0,
              0,
              HEATMAP_WIDTH,
              HEATMAP_HEIGHT,
            ),
          ),
        );
      }
    }
    rasterRef.current = {
      displayAlpha: extractAlpha(
        ctx.getImageData(0, 0, HEATMAP_WIDTH, HEATMAP_HEIGHT),
      ),
      contributorAlphaByQuestId,
    };
    setHeatmapRasterVersion((version) => version + 1);
  }, [markerPoints]);

  const tooltip =
    heatmapHover && tooltipEntries.length > 0 && typeof document !== "undefined"
      ? createPortal(
          <div
            ref={tooltipRef}
            data-testid="quest-heatmap-tooltip"
            onMouseEnter={clearHoverDismissTimeout}
            onMouseLeave={scheduleHoverDismissal}
            style={{
              position: "fixed",
              left: tooltipPosition.left,
              top: tooltipPosition.top,
              zIndex: 99999,
            }}
            className={`${BT_TOOLTIP_SURFACE_CLASS} w-max max-w-[calc(100vw-16px)] max-h-[calc(100vh-16px)] overflow-y-auto overscroll-contain font-mono text-xs`}
          >
            <div className="mb-1 text-[10px] uppercase tracking-[0.12em] text-red-300">
              Quest objectives
            </div>
            <ul className="space-y-1">
              {tooltipEntries.map((quest) => (
                <li
                  key={quest.questId}
                  className="flex items-baseline gap-4 border-t border-neutral-800 pt-1 first:border-t-0 first:pt-0"
                >
                  <span className="min-w-0 flex-1 whitespace-normal break-words">
                    {quest.title}
                  </span>
                  <span className="shrink-0 text-neutral-400">
                    {quest.progress}
                  </span>
                </li>
              ))}
            </ul>
          </div>,
          document.body,
        )
      : null;

  return (
    <>
      <canvas
        ref={heatmapCanvas}
        width={HEATMAP_WIDTH}
        height={HEATMAP_HEIGHT}
        className="heatmap-canvas"
      />
      {tooltip}
    </>
  );
};

export default MapHeatmap;
