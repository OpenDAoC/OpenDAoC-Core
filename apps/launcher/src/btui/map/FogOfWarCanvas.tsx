import { useEffect, useRef } from "react";
import { FogPoint } from "./useFogOfWar";
import { MapZone } from "../../models/MapZone";

const MAP_PX = 588;
const ZONE_UNITS = 65536;
/** Reveal radius in pixels on the 588px canvas. ~40px ≈ 4400 zone units. */
const REVEAL_R = 40;
/** Portion of the radius that is fully revealed before fading out. */
const SOLID_STOP = 0.6;

function toPx(
  x: number,
  y: number,
  map: MapZone | undefined,
): { x: number; y: number } | null {
  let px: number, py: number;
  if (
    map?.MapFixStartX != null &&
    map?.MapFixWidth &&
    map?.MapFixStartY != null
  ) {
    px = MAP_PX * ((x - map.MapFixStartX) / map.MapFixWidth);
    py = MAP_PX * ((y - map.MapFixStartY) / map.MapFixWidth);
  } else {
    px = MAP_PX * (x / ZONE_UNITS);
    py = MAP_PX * (y / ZONE_UNITS);
  }
  if (!isFinite(px) || !isFinite(py)) return null;
  return { x: px, y: py };
}

function drawReveal(
  ctx: CanvasRenderingContext2D,
  px: number,
  py: number,
): void {
  const grad = ctx.createRadialGradient(px, py, 0, px, py, REVEAL_R);
  grad.addColorStop(0, "rgba(0,0,0,1)");
  grad.addColorStop(SOLID_STOP, "rgba(0,0,0,1)");
  grad.addColorStop(1, "rgba(0,0,0,0)");
  ctx.fillStyle = grad;
  ctx.beginPath();
  ctx.arc(px, py, REVEAL_R, 0, Math.PI * 2);
  ctx.fill();
}

interface FogOfWarCanvasProps {
  currentMap: MapZone | undefined;
  visitedPoints: FogPoint[];
}

const FogOfWarCanvas: React.FC<FogOfWarCanvasProps> = ({
  currentMap,
  visitedPoints,
}) => {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const drawnCount = useRef(0);
  const drawnZoneId = useRef<number | undefined>(undefined);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas || !currentMap) return;
    const ctx = canvas.getContext("2d")!;

    const zoneChanged = drawnZoneId.current !== currentMap.ZoneID;
    drawnZoneId.current = currentMap.ZoneID;

    if (zoneChanged || drawnCount.current > visitedPoints.length) {
      // Full redraw — zone switched or points were trimmed
      ctx.globalCompositeOperation = "source-over";
      ctx.fillStyle = "black";
      ctx.fillRect(0, 0, MAP_PX, MAP_PX);

      ctx.globalCompositeOperation = "destination-out";
      for (const pt of visitedPoints) {
        const px = toPx(pt.x, pt.y, currentMap);
        if (px) drawReveal(ctx, px.x, px.y);
      }
      drawnCount.current = visitedPoints.length;
    } else if (drawnCount.current < visitedPoints.length) {
      // Incremental — only paint the new points
      ctx.globalCompositeOperation = "destination-out";
      for (let i = drawnCount.current; i < visitedPoints.length; i++) {
        const px = toPx(visitedPoints[i].x, visitedPoints[i].y, currentMap);
        if (px) drawReveal(ctx, px.x, px.y);
      }
      drawnCount.current = visitedPoints.length;
    }

    ctx.globalCompositeOperation = "source-over";
  }, [visitedPoints, currentMap]);

  return (
    <canvas
      ref={canvasRef}
      width={MAP_PX}
      height={MAP_PX}
      style={{
        position: "absolute",
        top: 0,
        left: 0,
        pointerEvents: "none",
        zIndex: 10,
      }}
    />
  );
};

export default FogOfWarCanvas;
