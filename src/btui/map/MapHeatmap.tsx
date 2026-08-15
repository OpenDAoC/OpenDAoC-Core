import { useEffect, useMemo, useRef, useState } from "react";
import { MapMarker, Quest } from "../../models/Quest";
import { MapZone } from "../../models/MapZone";
import { getMapMarkerDrawCoords } from "./mapCoordinates";
import {
  getQuestHeatmapTooltipEntries,
  QuestHeatmapTooltipEntry,
} from "./questHeatmapTooltip";

interface MapHeatmapProps {
  currentMap: MapZone | undefined;
  markers: MapMarker[];
  quests: Quest[];
}

const MapHeatmap: React.FC<MapHeatmapProps> = ({
  currentMap,
  markers,
  quests,
}) => {
  const heatmapCanvas = useRef<HTMLCanvasElement>(null);
  const heatmapWidth = 588;
  const heatmapHeight = 588;

  const zoneMarkers = useMemo(
    () => markers.filter((marker) => marker.zoneId === currentMap?.ZoneID),
    [markers, currentMap?.ZoneID],
  );

  const [heatmapTooltip, setHeatmapTooltip] = useState<{
    x: number;
    y: number;
    quests: QuestHeatmapTooltipEntry[];
  } | null>(null);

  const getMarkerPoint = (marker: MapMarker) =>
    getMapMarkerDrawCoords(marker, currentMap);

  const handleHeatmapMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const canvas = heatmapCanvas.current;
    if (!canvas) return;

    const rect = canvas.getBoundingClientRect();
    const x = e.clientX - rect.left;
    const y = e.clientY - rect.top;

    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const pixelData = ctx.getImageData(x, y, 1, 1).data;
    const alpha = pixelData[3];

    if (alpha <= 10) {
      setHeatmapTooltip(null);
      return;
    }

    let closestMarker: MapMarker | undefined;
    let minDistance = Infinity;
    const markerPoints = zoneMarkers.flatMap((marker) => {
      const point = getMarkerPoint(marker);
      if (!Number.isFinite(point.x) || !Number.isFinite(point.y)) {
        return [];
      }

      const distance = Math.hypot(x - point.x, y - point.y);
      if (distance < minDistance) {
        minDistance = distance;
        closestMarker = marker;
      }

      return [{ marker, ...point }];
    });

    if (!closestMarker) {
      setHeatmapTooltip(null);
      return;
    }

    const tooltipQuests = getQuestHeatmapTooltipEntries(
      markerPoints,
      closestMarker,
      quests,
    );
    if (tooltipQuests.length === 0) {
      setHeatmapTooltip(null);
      return;
    }

    setHeatmapTooltip({
      x: e.clientX,
      y: e.clientY,
      quests: tooltipQuests,
    });
  };

  const handleHeatmapMouseLeave = () => {
    setHeatmapTooltip(null);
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

    for (let i = 0; i < 3; i++) {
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

    const points = zoneMarkers
      .map((marker) => {
        const { x, y } = getMarkerPoint(marker);
        return {
          x,
          y,
          value: 1,
        };
      })
      .filter((point) => Number.isFinite(point.x) && Number.isFinite(point.y));
    const intensity = 0.5;
    const radius = 25;
    const blur = 50;

    const offCanvas = document.createElement("canvas");
    offCanvas.width = heatmapWidth;
    offCanvas.height = heatmapHeight;
    const offCtx = offCanvas.getContext("2d");
    if (!offCtx) {
      console.error("[MapHeatmap] No offscreen ctx found");
      return;
    }

    for (let i = 0; i < points.length; i++) {
      const point = points[i];
      const centerX = point.x;
      const centerY = point.y;
      const pointIntensity = point.value * intensity;

      const gradient = offCtx.createRadialGradient(
        centerX,
        centerY,
        0,
        centerX,
        centerY,
        radius,
      );

      gradient.addColorStop(0, `rgba(255, 0, 0, ${pointIntensity})`);
      gradient.addColorStop(1, "rgba(255, 0, 0, 0)");

      offCtx.fillStyle = gradient;
      offCtx.beginPath();
      offCtx.arc(centerX, centerY, radius, 0, Math.PI * 2);
      offCtx.fill();
    }

    if (blur > 0) {
      stackBlur(offCtx, 0, 0, heatmapWidth, heatmapWidth, blur);
    }

    const imageData = offCtx.getImageData(0, 0, heatmapWidth, heatmapWidth);
    const data = imageData.data;

    for (let i = 0; i < data.length; i += 4) {
      const alpha = data[i + 3];
      if (alpha > 0) {
        const intensity = alpha / 255;

        const redValue = 155;
        const greenValue = 0;
        const blueValue = 0;
        const opacityValue = Math.floor(255 * intensity);

        data[i] = redValue;
        data[i + 1] = greenValue;
        data[i + 2] = blueValue;
        data[i + 3] = opacityValue;
      }
    }

    offCtx.putImageData(imageData, 0, 0);
    ctx.drawImage(offCanvas, 0, 0);
  };

  useEffect(() => {
    drawHeatmap();
  }, [currentMap, zoneMarkers]);

  return (
    <>
      <canvas
        ref={heatmapCanvas}
        style={{ zIndex: 20 }}
        width="588"
        height="588"
        className="heatmap-canvas"
        onMouseMove={handleHeatmapMouseMove}
        onMouseLeave={handleHeatmapMouseLeave}
      ></canvas>

      {heatmapTooltip && (
        <div
          style={{
            position: "fixed",
            left: heatmapTooltip.x + 10,
            top: heatmapTooltip.y + 10,
            zIndex: 9999,
            pointerEvents: "none",
          }}
          className="max-w-[280px] border border-neutral-600 bg-neutral-950/95 px-3 py-2 font-mono text-xs text-neutral-100 shadow-[0_4px_12px_rgba(0,0,0,0.8)]"
        >
          <div className="mb-1 text-[10px] uppercase tracking-[0.12em] text-red-300">
            Quest objectives
          </div>
          <ul className="space-y-1">
            {heatmapTooltip.quests.map((quest) => (
              <li
                key={quest.questId}
                className="flex items-baseline justify-between gap-4 border-t border-neutral-800 pt-1 first:border-t-0 first:pt-0"
              >
                <span className="min-w-0 truncate">{quest.title}</span>
                <span className="shrink-0 text-neutral-400">
                  {quest.progress}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </>
  );
};

export default MapHeatmap;
