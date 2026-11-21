import { getMapFog } from "../api/player";

/**
 * BT Map fog of war grid. Mirrors GameServer/blackthorn/mapfog/MapFogGrid.cs: keep the two identical.
 *
 * A zone is a fixed 128 x 128 grid of cells, one bit each. Cell index = cellY * GRID + cellX,
 * byte = index >> 3, bit = index & 7 (least significant first). A reveal marks every cell whose centre
 * lies within the reveal radius of the centre of the cell the player stands in, so the launcher can
 * predict the server's reveal exactly from the player position alone.
 */
export const FOG_GRID = 128;
export const FOG_BYTES = (FOG_GRID * FOG_GRID) / 8;
export const DEFAULT_REVEAL_RADIUS = 4000;

export interface MapFogState {
  zoneId: number;
  zoneWidth: number;
  zoneHeight: number;
  revealRadius: number;
  /** False when the server keeps no fog for this player (the zone shows fully revealed). */
  enabled: boolean;
  cells: Uint8Array;
}

export function decodeFogCells(base64: string | undefined): Uint8Array {
  const cells = new Uint8Array(FOG_BYTES);
  if (!base64) return cells;
  try {
    const raw = atob(base64);
    const n = Math.min(raw.length, FOG_BYTES);
    for (let i = 0; i < n; i++) cells[i] = raw.charCodeAt(i);
  } catch {
    // Corrupt payload: treat as fully fogged.
  }
  return cells;
}

export function isCellRevealed(cells: Uint8Array, index: number): boolean {
  return (cells[index >> 3] & (1 << (index & 7))) !== 0;
}

export function fogCellIndex(
  zoneX: number,
  zoneY: number,
  zoneWidth: number,
  zoneHeight: number,
): number {
  if (
    zoneWidth <= 0 ||
    zoneHeight <= 0 ||
    zoneX < 0 ||
    zoneY < 0 ||
    zoneX >= zoneWidth ||
    zoneY >= zoneHeight
  )
    return -1;
  const cx = Math.floor((Math.floor(zoneX) * FOG_GRID) / zoneWidth);
  const cy = Math.floor((Math.floor(zoneY) * FOG_GRID) / zoneHeight);
  return cy * FOG_GRID + cx;
}

interface RevealDisc {
  rows: number;
  halfWidths: number[];
}

const discCache = new Map<string, RevealDisc>();

function getDisc(zoneWidth: number, zoneHeight: number, radius: number) {
  const key = `${zoneWidth}x${zoneHeight}r${radius}`;
  let disc = discCache.get(key);
  if (disc) return disc;
  const cellW = Math.max(1, zoneWidth) / FOG_GRID;
  const cellH = Math.max(1, zoneHeight) / FOG_GRID;
  const r2 = radius * radius;
  const rows = Math.floor(radius / cellH);
  const halfWidths: number[] = [];
  for (let dy = -rows; dy <= rows; dy++) {
    const y = dy * cellH;
    const rest = r2 - y * y;
    halfWidths.push(rest < 0 ? -1 : Math.floor(Math.sqrt(rest) / cellW + 1e-9));
  }
  disc = { rows, halfWidths };
  discCache.set(key, disc);
  return disc;
}

/** Reveals the disc around a cell in place. Returns true when a cell was newly revealed. */
export function stampFog(
  cells: Uint8Array,
  cellIndex: number,
  zoneWidth: number,
  zoneHeight: number,
  radius: number,
): boolean {
  if (cellIndex < 0) return false;
  const disc = getDisc(zoneWidth, zoneHeight, radius);
  const cx = cellIndex % FOG_GRID;
  const cy = Math.floor(cellIndex / FOG_GRID);
  let changed = false;
  for (let dy = -disc.rows; dy <= disc.rows; dy++) {
    const y = cy + dy;
    const half = disc.halfWidths[dy + disc.rows];
    if (half < 0 || y < 0 || y >= FOG_GRID) continue;
    const x0 = Math.max(0, cx - half);
    const x1 = Math.min(FOG_GRID - 1, cx + half);
    for (let x = x0; x <= x1; x++) {
      const i = y * FOG_GRID + x;
      const bit = 1 << (i & 7);
      if ((cells[i >> 3] & bit) === 0) {
        cells[i >> 3] |= bit;
        changed = true;
      }
    }
  }
  return changed;
}

export function mergeFogCells(target: Uint8Array, source: Uint8Array): void {
  const n = Math.min(target.length, source.length);
  for (let i = 0; i < n; i++) target[i] |= source[i];
}

export function countRevealedCells(cells: Uint8Array): number {
  let count = 0;
  for (let i = 0; i < cells.length; i++) {
    let b = cells[i];
    while (b) {
      b &= b - 1;
      count++;
    }
  }
  return count;
}

export async function fetchMapFog(
  zoneId: number,
): Promise<MapFogState | "dungeon" | null> {
  const data = await getMapFog(zoneId);
  if (!data?.success) return null;
  if (data.dungeon) return "dungeon";
  return {
    zoneId,
    zoneWidth: data.zoneWidth || 65536,
    zoneHeight: data.zoneHeight || 65536,
    revealRadius: data.revealRadius || DEFAULT_REVEAL_RADIUS,
    enabled: data.enabled !== false,
    cells: decodeFogCells(data.cells),
  };
}
