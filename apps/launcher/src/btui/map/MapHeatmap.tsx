import {
  type SyntheticEvent,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { createPortal } from "react-dom";
import { MapMarker, Quest } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import { BT_TOOLTIP_SURFACE_CLASS } from "../design-system";
import { getMapMarkerDrawCoords } from "./mapCoordinates";
import {
  getHeatmapCanvasPoint,
  getQuestHeatmapTooltipEntries,
  getVisibleHeatmapContributorQuestIds,
  HEATMAP_INTENSITY,
  HEATMAP_RADIUS,
} from "./questHeatmapTooltip";

interface MapHeatmapProps {
  currentMap: MapZone | undefined;
  markers: MapMarker[];
  quests: Quest[];
  // A list-row preview is rendered without altering the enabled quest ids.
  highlightedQuestId?: number;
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
const HEATMAP_RED = "155, 0, 0";
// Keep the temporary list preview visibly separate from the persistent red
// heatmap, including where the two clouds overlap.
const HEATMAP_HOVER_BLUE = "104, 196, 220";

// A body portal remains a child of this component in React's event tree. Keep
// its interaction events from reaching the map while preserving native defaults
// such as scrolling the tooltip itself.
const stopTooltipEventPropagation = (event: SyntheticEvent) => {
  event.stopPropagation();
};

const drawHeatmapPoint = (
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  intensity = HEATMAP_INTENSITY,
  color = HEATMAP_RED,
) => {
  const gradient = ctx.createRadialGradient(x, y, 0, x, y, HEATMAP_RADIUS);
  gradient.addColorStop(0, `rgba(${color}, ${intensity})`);
  gradient.addColorStop(1, `rgba(${color}, 0)`);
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
  highlightedQuestId,
}) => {
  const heatmapCanvas = useRef<HTMLCanvasElement>(null);
  const tooltipRef = useRef<HTMLDivElement>(null);
  // Per-quest 588px canvases are substantially larger than their alpha masks.
  // Draw each quest through this one reusable scratch surface, retain only its
  // compact alpha snapshot, and keep hover reads entirely in memory.
  const contributorScratchRef = useRef<{
    canvas: HTMLCanvasElement;
    context: CanvasRenderingContext2D;
  } | null>(null);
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
    return getVisibleHeatmapContributorQuestIds(
      raster.displayAlpha[pixel] ?? 0,
      alphaByQuestId,
    );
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

  const tooltipContentSignature = tooltipEntries
    .map(
      (entry) =>
        `${entry.questId}\u0000${entry.title}\u0000${entry.description ?? ""}\u0000${entry.progress}`,
    )
    .join("\u0001");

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

  // Position only when the tooltip is opened (or its complete text content
  // changes enough to affect clamping). The frozen anchor prevents it from
  // chasing the pointer while the player moves toward the portal.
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
  }, [heatmapHover?.clientX, heatmapHover?.clientY, tooltipContentSignature]);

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
    // This exact contributor sample also controls tooltip rendering below, so
    // a visible composite cannot open an empty tooltip (or lose weak overlaps).
    if (getContributingQuestIds(canvasX, canvasY).size === 0) {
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
    const markerPointsByQuestId = new Map<number, typeof markerPoints>();
    // Keep normal rendering byte-for-byte equivalent when there is no preview.
    // During preview, draw the focused cloud last and stronger so overlapping
    // enabled objectives stay available but no longer compete for attention.
    const displayPoints = highlightedQuestId
      ? [
          ...markerPoints.filter(
            (point) => point.marker.questId !== highlightedQuestId,
          ),
          ...markerPoints.filter(
            (point) => point.marker.questId === highlightedQuestId,
          ),
        ]
      : markerPoints;
    for (const point of displayPoints) {
      const isHighlighted = point.marker.questId === highlightedQuestId;
      drawHeatmapPoint(
        ctx,
        point.x,
        point.y,
        highlightedQuestId ? (isHighlighted ? 0.72 : 0.28) : HEATMAP_INTENSITY,
        isHighlighted ? HEATMAP_HOVER_BLUE : HEATMAP_RED,
      );

      const questId = point.marker.questId;
      if (questId == null) continue;
      const points = markerPointsByQuestId.get(questId) ?? [];
      points.push(point);
      markerPointsByQuestId.set(questId, points);
    }

    if (!contributorScratchRef.current) {
      const contributorCanvas = document.createElement("canvas");
      contributorCanvas.width = HEATMAP_WIDTH;
      contributorCanvas.height = HEATMAP_HEIGHT;
      const contributorContext = contributorCanvas.getContext("2d");
      if (contributorContext) {
        contributorScratchRef.current = {
          canvas: contributorCanvas,
          context: contributorContext,
        };
      }
    }

    const contributorAlphaByQuestId = new Map<number, Uint8ClampedArray>();
    const scratch = contributorScratchRef.current;
    if (scratch) {
      for (const [questId, points] of markerPointsByQuestId) {
        scratch.context.clearRect(0, 0, HEATMAP_WIDTH, HEATMAP_HEIGHT);
        for (const point of points) {
          const isHighlighted = questId === highlightedQuestId;
          drawHeatmapPoint(
            scratch.context,
            point.x,
            point.y,
            highlightedQuestId
              ? isHighlighted
                ? 0.72
                : 0.28
              : HEATMAP_INTENSITY,
            isHighlighted ? HEATMAP_HOVER_BLUE : HEATMAP_RED,
          );
        }
        contributorAlphaByQuestId.set(
          questId,
          extractAlpha(
            scratch.context.getImageData(0, 0, HEATMAP_WIDTH, HEATMAP_HEIGHT),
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
  }, [highlightedQuestId, markerPoints]);

  const tooltip =
    heatmapHover && tooltipEntries.length > 0 && typeof document !== "undefined"
      ? createPortal(
          <div
            ref={tooltipRef}
            data-testid="quest-heatmap-tooltip"
            onMouseEnter={clearHoverDismissTimeout}
            onMouseLeave={scheduleHoverDismissal}
            onWheel={stopTooltipEventPropagation}
            onMouseDown={stopTooltipEventPropagation}
            onPointerDown={stopTooltipEventPropagation}
            onClick={stopTooltipEventPropagation}
            onContextMenu={stopTooltipEventPropagation}
            style={{
              position: "fixed",
              left: tooltipPosition.left,
              top: tooltipPosition.top,
              zIndex: 99999,
            }}
            className={`${BT_TOOLTIP_SURFACE_CLASS} ysabeau w-max max-w-[calc(100vw-16px)] max-h-[calc(100vh-16px)] overflow-y-auto overscroll-contain`}
          >
            <div className="mb-1 text-[10px] uppercase leading-none tracking-[0.14em] text-neutral-500">
              Quest objectives
            </div>
            <ul className="space-y-1">
              {tooltipEntries.map((quest) => (
                <li
                  key={quest.questId}
                  className="flex items-start gap-4 border-t border-neutral-800 pt-1 first:border-t-0 first:pt-0"
                >
                  <div className="min-w-0 flex-1">
                    <div className="whitespace-normal break-words">
                      {quest.title}
                    </div>
                    {quest.description && (
                      <div className="mt-0.5 whitespace-normal break-words text-[12px] leading-[15px] text-neutral-400">
                        {quest.description}
                      </div>
                    )}
                  </div>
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
        data-highlighted-quest-id={highlightedQuestId}
      />
      {tooltip}
    </>
  );
};

export default MapHeatmap;
