import { useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { MapMarker, Quest } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import { BT_TOOLTIP_SURFACE_CLASS } from "../design-system";
import { getMapMarkerDrawCoords } from "./mapCoordinates";
import {
  getHeatmapCanvasPoint,
  getQuestHeatmapTooltipEntries,
  HEATMAP_ALPHA_THRESHOLD,
  HEATMAP_BLUR_RADIUS,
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

const MapHeatmap: React.FC<MapHeatmapProps> = ({
  currentMap,
  markers,
  quests,
}) => {
  const heatmapCanvas = useRef<HTMLCanvasElement>(null);
  const tooltipRef = useRef<HTMLDivElement>(null);
  const heatmapWidth = 588;
  const heatmapHeight = 588;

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
  const [tooltipPosition, setTooltipPosition] = useState({ left: 0, top: 0 });
  const tooltipEntries = useMemo(
    () =>
      heatmapHover
        ? getQuestHeatmapTooltipEntries(
            markerPoints,
            { x: heatmapHover.canvasX, y: heatmapHover.canvasY },
            quests,
          )
        : [],
    [heatmapHover, markerPoints, quests],
  );

  useEffect(() => {
    if (
      heatmapHover &&
      (heatmapHover.zoneId !== currentMap?.ZoneID ||
        tooltipEntries.length === 0)
    ) {
      setHeatmapHover(null);
    }
  }, [currentMap?.ZoneID, heatmapHover, tooltipEntries.length]);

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
  }, [heatmapHover, tooltipEntries]);

  const handleHeatmapMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const canvas = heatmapCanvas.current;
    if (!canvas) return;

    const point = getHeatmapCanvasPoint(
      e.clientX,
      e.clientY,
      canvas.getBoundingClientRect(),
      canvas.width,
      canvas.height,
    );
    if (!point) {
      setHeatmapHover(null);
      return;
    }

    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const pixelData = ctx.getImageData(
      Math.floor(point.x),
      Math.floor(point.y),
      1,
      1,
    ).data;
    if (pixelData[3] <= HEATMAP_ALPHA_THRESHOLD) {
      setHeatmapHover(null);
      return;
    }

    setHeatmapHover({
      canvasX: point.x,
      canvasY: point.y,
      clientX: e.clientX,
      clientY: e.clientY,
      zoneId: currentMap?.ZoneID,
    });
  };

  const stackBlur = (
    ctx: any,
    x: number,
    y: number,
    width: number,
    height: number,
    radius: number,
  ) => {
    if (radius < 1) return;

    const imageData = ctx.getImageData(x, y, width, height);
    const data = imageData.data;

    const div = 2 * radius + 1;
    const radiusPlus1 = radius + 1;

    // Alpha must be blurred along with colour: alpha defines the visible heat
    // footprint and is also what pointer hit testing reads below.
    for (let i = 0; i < 4; i++) {
      // Apply horizontal blur
      for (let y = 0; y < height; y++) {
        let sum = 0;
        const rowOffset = y * width * 4;

        for (let j = -radius; j <= radius; j++) {
          const xPos = Math.min(width - 1, Math.max(0, j));
          sum += data[rowOffset + xPos * 4 + i];
        }

        for (let x = 0; x < width; x++) {
          const currentPos = rowOffset + x * 4 + i;
          data[currentPos] = sum / div;

          const removePos = Math.max(0, x - radiusPlus1) * 4 + rowOffset + i;
          sum -= data[removePos];

          const addPos = Math.min(width - 1, x + radius) * 4 + rowOffset + i;
          sum += data[addPos];
        }
      }

      // Apply vertical blur
      for (let x = 0; x < width; x++) {
        let sum = 0;

        for (let j = -radius; j <= radius; j++) {
          const yPos = Math.min(height - 1, Math.max(0, j));
          sum += data[(yPos * width + x) * 4 + i];
        }

        for (let y = 0; y < height; y++) {
          const currentPos = (y * width + x) * 4 + i;
          data[currentPos] = sum / div;

          const removePos = (Math.max(0, y - radiusPlus1) * width + x) * 4 + i;
          sum -= data[removePos];

          const addPos = (Math.min(height - 1, y + radius) * width + x) * 4 + i;
          sum += data[addPos];
        }
      }
    }

    ctx.putImageData(imageData, x, y);
  };

  const drawHeatmap = () => {
    const canvas = heatmapCanvas.current;
    if (!canvas) {
      console.error("[MapHeatmap] No heatmap canvas found");
      return;
    }
    const ctx = canvas.getContext("2d");
    if (!ctx) {
      console.error("[MapHeatmap] No heatmap ctx found");
      return;
    }

    ctx.clearRect(0, 0, canvas.width, canvas.height);

    const intensity = 0.5;

    const offCanvas = document.createElement("canvas");
    offCanvas.width = heatmapWidth;
    offCanvas.height = heatmapHeight;
    const offCtx = offCanvas.getContext("2d");
    if (!offCtx) {
      console.error("[MapHeatmap] No offscreen ctx found");
      return;
    }

    for (const point of markerPoints) {
      const pointIntensity = intensity;
      const gradient = offCtx.createRadialGradient(
        point.x,
        point.y,
        0,
        point.x,
        point.y,
        HEATMAP_RADIUS,
      );

      gradient.addColorStop(0, `rgba(255, 0, 0, ${pointIntensity})`);
      gradient.addColorStop(1, "rgba(255, 0, 0, 0)");

      offCtx.fillStyle = gradient;
      offCtx.beginPath();
      offCtx.arc(point.x, point.y, HEATMAP_RADIUS, 0, Math.PI * 2);
      offCtx.fill();
    }

    if (HEATMAP_BLUR_RADIUS > 0) {
      stackBlur(offCtx, 0, 0, heatmapWidth, heatmapHeight, HEATMAP_BLUR_RADIUS);
    }

    const imageData = offCtx.getImageData(0, 0, heatmapWidth, heatmapHeight);
    const data = imageData.data;

    for (let i = 0; i < data.length; i += 4) {
      const alpha = data[i + 3];
      if (alpha > 0) {
        const intensity = alpha / 255;
        data[i] = 155;
        data[i + 1] = 0;
        data[i + 2] = 0;
        data[i + 3] = Math.floor(255 * intensity);
      }
    }

    offCtx.putImageData(imageData, 0, 0);
    ctx.drawImage(offCanvas, 0, 0);
  };

  useEffect(() => {
    drawHeatmap();
  }, [currentMap, markerPoints]);

  const tooltip =
    heatmapHover && tooltipEntries.length > 0 && typeof document !== "undefined"
      ? createPortal(
          <div
            ref={tooltipRef}
            style={{
              position: "fixed",
              left: tooltipPosition.left,
              top: tooltipPosition.top,
              zIndex: 99999,
              pointerEvents: "none",
            }}
            className={`${BT_TOOLTIP_SURFACE_CLASS} w-max max-w-[calc(100vw-16px)] max-h-[calc(100vh-16px)] overflow-y-auto font-mono text-xs`}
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
        style={{ zIndex: 20 }}
        width="588"
        height="588"
        className="heatmap-canvas"
        onMouseMove={handleHeatmapMouseMove}
        onMouseLeave={() => setHeatmapHover(null)}
      />
      {tooltip}
    </>
  );
};

export default MapHeatmap;
