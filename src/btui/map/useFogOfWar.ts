import { useEffect, useRef, useState } from "react";

export interface FogPoint {
  x: number;
  y: number;
}

const STORAGE_PREFIX = "fog_v1_zone_";
/** Minimum distance (zone units) the player must move before we store a new point. */
const MIN_DIST_SQ = 500 * 500;
/** Max stored points per zone before we start dropping the oldest. */
const MAX_POINTS = 3000;

/**
 * Compact encoding: store as a flat comma-separated "x1,y1,x2,y2,..." string
 * of 16-bit integers (0-65535). ~6 bytes per point vs ~22 bytes for JSON objects.
 * 3000 points = ~18KB per zone vs ~66KB for JSON.
 */
function loadPoints(zoneId: number): FogPoint[] {
  try {
    const raw = localStorage.getItem(`${STORAGE_PREFIX}${zoneId}`);
    if (!raw) return [];
    const nums = raw.split(",");
    const pts: FogPoint[] = [];
    for (let i = 0; i + 1 < nums.length; i += 2) {
      pts.push({ x: parseInt(nums[i], 10), y: parseInt(nums[i + 1], 10) });
    }
    return pts;
  } catch {
    return [];
  }
}

function savePoints(zoneId: number, pts: FogPoint[]): void {
  try {
    const raw = pts.map((p) => `${p.x},${p.y}`).join(",");
    localStorage.setItem(`${STORAGE_PREFIX}${zoneId}`, raw);
  } catch {
    // Storage quota — silently ignore
  }
}

export function useFogOfWar(
  zoneId: number | undefined,
  playerX: number | undefined,
  playerY: number | undefined,
): { visitedPoints: FogPoint[] } {
  const [visitedPoints, setVisitedPoints] = useState<FogPoint[]>([]);
  const lastPt = useRef<FogPoint | null>(null);

  // Reload stored points when zone changes
  useEffect(() => {
    if (zoneId == null) return;
    const pts = loadPoints(zoneId);
    setVisitedPoints(pts);
    lastPt.current = pts[pts.length - 1] ?? null;
  }, [zoneId]);

  // Track player movement and reveal new area when far enough from last stored point
  useEffect(() => {
    if (zoneId == null || playerX == null || playerY == null) return;
    if (!isFinite(playerX) || !isFinite(playerY)) return;

    const last = lastPt.current;
    if (last) {
      const dx = playerX - last.x;
      const dy = playerY - last.y;
      if (dx * dx + dy * dy < MIN_DIST_SQ) return;
    }

    const newPt: FogPoint = { x: playerX, y: playerY };
    lastPt.current = newPt;

    setVisitedPoints((prev) => {
      const next =
        prev.length >= MAX_POINTS
          ? [...prev.slice(1), newPt]
          : [...prev, newPt];
      savePoints(zoneId, next);
      return next;
    });
  }, [zoneId, playerX, playerY]);

  return { visitedPoints };
}
