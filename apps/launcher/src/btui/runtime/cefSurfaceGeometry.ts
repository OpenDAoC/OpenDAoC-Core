import { isCefInGame } from "../../http/http";

/**
 * Where this CEF surface is being drawn on the game screen, and how big that
 * screen is. All values are game pixels.
 *
 * A CEF surface is not a window: the page only ever sees its own client
 * coordinates, and nothing in the DOM can say where the frame it is painted
 * into sits. The host pushes this in whenever it changes - the player drags the
 * window, resizes it, or the game changes resolution - so anything that has to
 * be placed against the whole screen can convert a client rectangle into a
 * screen one.
 */
export interface CefSurfaceGeometry {
  x: number;
  y: number;
  width: number;
  height: number;
  viewportWidth: number;
  viewportHeight: number;
}

export const SURFACE_GEOMETRY_EVENT = "btui-surface-geometry";

const isGeometry = (value: unknown): value is CefSurfaceGeometry =>
  typeof value === "object" &&
  value !== null &&
  ["x", "y", "width", "height", "viewportWidth", "viewportHeight"].every(
    (key) => typeof (value as Record<string, unknown>)[key] === "number",
  );

// The host also leaves the latest value on the window, so a page that starts
// after the last push - the tooltip overlay is created on demand, well after
// the window that asked for it settled - is not blind until something moves.
const readInitialGeometry = (): CefSurfaceGeometry | null => {
  if (typeof window === "undefined") return null;
  const pushed = (window as { __btuiSurfaceGeometry?: unknown })
    .__btuiSurfaceGeometry;
  return isGeometry(pushed) ? pushed : null;
};

let current: CefSurfaceGeometry | null = readInitialGeometry();
const listeners = new Set<(geometry: CefSurfaceGeometry) => void>();

if (typeof window !== "undefined" && isCefInGame) {
  window.addEventListener(SURFACE_GEOMETRY_EVENT, (event) => {
    const detail = (event as CustomEvent<unknown>).detail;
    if (!isGeometry(detail)) return;
    current = detail;
    for (const listener of listeners) listener(detail);
  });
}

/** The last geometry the host published, or null before it has published any. */
export const getCefSurfaceGeometry = (): CefSurfaceGeometry | null => current;

export function subscribeCefSurfaceGeometry(
  listener: (geometry: CefSurfaceGeometry) => void,
): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/**
 * How to turn this page's client coordinates into game screen ones.
 *
 * The page lays out in CSS pixels while the surface is composited into the game
 * at its own physical size, so a client rectangle is scaled into game pixels
 * before this surface's origin is added to it. Null before the host has said
 * where the surface is, which is the point at which nothing can be placed
 * against the screen yet.
 */
export interface GameScreenProjection {
  originX: number;
  originY: number;
  scaleX: number;
  scaleY: number;
}

export function getGameScreenProjection(): GameScreenProjection | null {
  const geometry = current;
  if (!geometry) return null;

  return {
    originX: geometry.x,
    originY: geometry.y,
    scaleX: window.innerWidth > 0 ? geometry.width / window.innerWidth : 1,
    scaleY: window.innerHeight > 0 ? geometry.height / window.innerHeight : 1,
  };
}

/** A point in this page's client coordinates, on the game screen. */
export function toGameScreenPoint(
  clientX: number,
  clientY: number,
): { x: number; y: number } | null {
  const projection = getGameScreenProjection();
  if (!projection) return null;

  return {
    x: Math.round(projection.originX + clientX * projection.scaleX),
    y: Math.round(projection.originY + clientY * projection.scaleY),
  };
}
