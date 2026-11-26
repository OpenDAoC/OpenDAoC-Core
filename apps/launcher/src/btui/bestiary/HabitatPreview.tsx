import { useEffect, useMemo, useRef } from "react";
import type { BestiaryHabitat } from "../api/bestiary";
import zoneData from "../../data/zone_data.json";
import type { MapZone } from "../../models/MapZone";
import { useZoneMapImage } from "../map/useZoneMapImage";
import { ZONE_MAP_PX, gameToPixel } from "../map/zoneProjection";

/** Zone units per habitat cell (ZoneBestiary.HabitatCell on the server). */
const HABITAT_CELL = 4096;
const ZONES = zoneData as MapZone[];

/**
 * A small zone map with where the creature lives drawn over it, in the warm
 * amber-to-red density BTMap uses for its bestiary heatmap.
 */
export default function HabitatPreview({
  zoneId,
  zoneWidth,
  zoneHeight,
  habitats,
  size,
}: {
  zoneId: number;
  zoneWidth: number;
  zoneHeight: number;
  habitats: BestiaryHabitat[];
  size: number;
}) {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const imageUrl = useZoneMapImage(zoneId);
  const map = useMemo(() => ZONES.find((z) => z.ZoneID === zoneId), [zoneId]);

  useEffect(() => {
    const ctx = canvasRef.current?.getContext("2d", {
      willReadFrequently: true,
    });
    if (!ctx) return;
    ctx.clearRect(0, 0, size, size);
    if (!habitats.length) return;
    const scale = size / ZONE_MAP_PX;
    const project = (x: number, y: number) => {
      const at = gameToPixel(x, y, map, zoneWidth, zoneHeight);
      return { x: at.x * scale, y: at.y * scale };
    };
    const origin = project(0, 0);
    const step = project(HABITAT_CELL, 0);
    const radius = Math.max(6, Math.abs(step.x - origin.x) * 0.95);
    const most = Math.max(...habitats.map((spot) => spot.count || 1));
    for (const spot of habitats) {
      const at = project(spot.x, spot.y);
      const weight = 0.3 + 0.6 * Math.sqrt((spot.count || 1) / most);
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
    const image = ctx.getImageData(0, 0, size, size);
    const data = image.data;
    for (let i = 0; i < data.length; i += 4) {
      const density = data[i + 3] / 255;
      if (!density) continue;
      data[i] = 255 - Math.round(60 * density);
      data[i + 1] = Math.round(214 - 184 * density);
      data[i + 2] = Math.round(90 - 70 * density);
      data[i + 3] = Math.round(255 * Math.min(0.8, 0.18 + density * 0.8));
    }
    ctx.putImageData(image, 0, 0);
  }, [habitats, map, size, zoneHeight, zoneWidth]);

  return (
    <div
      className="relative shrink-0 overflow-hidden bt-border-strong bg-[#141414]"
      style={{ width: size, height: size }}
      data-testid="habitat-preview"
    >
      {imageUrl && (
        <img
          alt=""
          src={imageUrl}
          className="absolute inset-0 h-full w-full object-cover opacity-80"
          draggable={false}
        />
      )}
      <canvas
        ref={canvasRef}
        width={size}
        height={size}
        className="absolute inset-0"
        data-bestiary-preview-heat=""
      />
    </div>
  );
}
