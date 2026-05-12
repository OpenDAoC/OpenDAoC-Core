import { useEffect, useRef, useState } from "react";
import { MapMarker, Quest } from "../../models/Quest";
import { MapMarkerType } from "../components/MapMarker";
import { MapZone } from "../../models/MapZone";

interface MapHeatmapProps {
  quests: Quest[] | undefined;
  currentMap: MapZone | undefined;
  selectedQuest: Quest | undefined;
  questMapMarkers: MapMarker[];
}

const MapHeatmap: React.FC<MapHeatmapProps> = ({
  quests,
  currentMap,
  selectedQuest,
  questMapMarkers,
}) => {
  const heatmapCanvas = useRef<HTMLCanvasElement>(null);
  const heatmapWidth = 588;
  const heatmapHeight = 588;

  const [heatmapTooltip, setHeatmapTooltip] = useState<{
    x: number;
    y: number;
    text: string;
    conColor: string;
  } | null>(null);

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

    if (alpha > 10) {
      const markers: MapMarker[] =
        questMapMarkers && questMapMarkers.length > 0
          ? questMapMarkers.filter((a) => a.zoneId === currentMap?.ZoneID)
          : (quests?.flatMap((a) => a.markers) || []).filter(
              (a) =>
                a.zoneId === currentMap?.ZoneID &&
                a.type === MapMarkerType.QuestStepGoal &&
                a.id === `quest_step_goal_${selectedQuest?.currentStepId}`,
            );

      let closestMarker: MapMarker | undefined = undefined;
      let minDistance = Infinity;

      markers.forEach((marker) => {
        const markerX =
          heatmapWidth *
          (marker.x /
            (marker.zoneWidth && marker.zoneWidth > 0
              ? marker.zoneWidth
              : 65536));
        const markerY =
          heatmapHeight *
          (marker.y /
            (marker.zoneHeight && marker.zoneHeight > 0
              ? marker.zoneHeight
              : 65536));
        const distance = Math.sqrt(
          Math.pow(x - markerX, 2) + Math.pow(y - markerY, 2),
        );

        if (distance < minDistance) {
          minDistance = distance;
          closestMarker = marker;
        }
      });

      let markerName = "Quest Location";
      if (closestMarker) {
        markerName = (closestMarker as any).name || "Quest Location";
      }

      setHeatmapTooltip({
        x: e.clientX,
        y: e.clientY,
        text: markerName,
        conColor:
          (closestMarker as any).metadata?.color.toLowerCase() || "daoc-gray",
      });
    } else {
      setHeatmapTooltip(null);
    }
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

    let markers: MapMarker[] = [];
    if (questMapMarkers && questMapMarkers.length > 0) {
      markers = questMapMarkers.filter((a) => a.zoneId === currentMap?.ZoneID);
    } else {
      markers = quests?.flatMap((a) => a.markers) || [];
      markers = markers.filter(
        (a) =>
          a.zoneId === currentMap?.ZoneID &&
          a.type === MapMarkerType.QuestStepGoal &&
          a.id === `quest_step_goal_${selectedQuest?.currentStepId}`,
      );
    }

    const points = markers.map((marker) => {
      return {
        x:
          heatmapWidth *
          (marker.x /
            (marker.zoneWidth && marker.zoneWidth > 0
              ? marker.zoneWidth
              : 65536)),
        y:
          heatmapHeight *
          (marker.y /
            (marker.zoneHeight && marker.zoneHeight > 0
              ? marker.zoneHeight
              : 65536)),
        value: 1,
      };
    });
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
  }, [quests, currentMap, selectedQuest, questMapMarkers]);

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
          className={`px-2 py-1 bg-black border border-yellow-500 text-white text-sm rounded shadow-lg daoc-${heatmapTooltip.conColor}`}
        >
          {heatmapTooltip.text}
        </div>
      )}
    </>
  );
};

export default MapHeatmap;
