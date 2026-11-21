import { memo, useEffect, useRef } from "react";
import { FOG_GRID, isCellRevealed } from "./mapFog";

/**
 * Draws the BT Map fog of war from the 128 x 128 reveal grid.
 *
 * Unexplored land looks as it did with the old polygon fog: flat black at 80% with a soft blurred
 * edge (the old SVG used blur(14px) on the 588 px map). The grid is blurred into a low resolution
 * mask, so the cells never show, and newly revealed land fades in.
 *
 * The fog is drawn once per grid change, never per frame: BTUI may composite in software over the
 * game. A reveal fades in by snapshotting the previous picture into a second canvas and fading
 * that out with a CSS opacity transition.
 */

const MAP_PX = 588;
const MASK_PX = 256;
/** blur(14px) on the 588 px map, in mask pixels. */
const EDGE_BLUR_PX = (14 * MASK_PX) / MAP_PX;
const FOG_ALPHA = 0.8;
const REVEAL_FADE_MS = 800;

export interface FogRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

interface MapFogLayerProps {
  /** Reveal bits, or null while loading (shows full fog). */
  cells: Uint8Array | null;
  /** Bumped whenever cells change in place. */
  version: number;
  /** Where the zone's grid lies on the 588 px map. */
  rect: FogRect;
}

interface FogWork {
  grid: HTMLCanvasElement;
  low: HTMLCanvasElement;
  mask: HTMLCanvasElement;
  maskImg: ImageData | null;
  drawn: boolean;
}

function makeCanvas(w: number, h = w): HTMLCanvasElement {
  const c = document.createElement("canvas");
  c.width = w;
  c.height = h;
  return c;
}

/** Writes the fog alpha (black, 80% where unexplored) for a reveal grid into the mask image. */
function writeFogMask(
  cells: Uint8Array | null,
  work: FogWork,
  maskImg: ImageData,
): void {
  const m = maskImg.data;
  const full = Math.round(FOG_ALPHA * 255);
  const fillFull = () => {
    for (let i = 3; i < m.length; i += 4) m[i] = full;
  };
  if (!cells) return fillFull();

  const gctx = work.grid.getContext("2d");
  const lctx = work.low.getContext("2d", { willReadFrequently: true });
  if (!gctx || !lctx) return fillFull();

  const gimg = gctx.createImageData(FOG_GRID, FOG_GRID);
  let any = false;
  for (let i = 0; i < FOG_GRID * FOG_GRID; i++) {
    if (isCellRevealed(cells, i)) {
      gimg.data[i * 4 + 3] = 255;
      any = true;
    }
  }
  if (!any) return fillFull();
  gctx.putImageData(gimg, 0, 0);

  lctx.clearRect(0, 0, MASK_PX, MASK_PX);
  lctx.filter = `blur(${EDGE_BLUR_PX}px)`;
  lctx.imageSmoothingEnabled = true;
  lctx.imageSmoothingQuality = "high";
  lctx.drawImage(work.grid, 0, 0, MASK_PX, MASK_PX);
  lctx.filter = "none";
  const revealed = lctx.getImageData(0, 0, MASK_PX, MASK_PX).data;
  for (let i = 3; i < m.length; i += 4)
    m[i] = Math.round((1 - revealed[i] / 255) * full);
}

const canvasStyle: React.CSSProperties = {
  position: "absolute",
  top: 0,
  left: 0,
  width: MAP_PX,
  height: MAP_PX,
  pointerEvents: "none",
  zIndex: 80,
};

const MapFogLayer: React.FC<MapFogLayerProps> = ({ cells, version, rect }) => {
  const frontRef = useRef<HTMLCanvasElement>(null);
  const fadeRef = useRef<HTMLCanvasElement>(null);
  const workRef = useRef<FogWork | null>(null);

  useEffect(() => {
    const front = frontRef.current;
    const fade = fadeRef.current;
    if (!front || !fade) return;
    const ctx = front.getContext("2d");
    const fctx = fade.getContext("2d");
    if (!ctx || !fctx) return;

    const w = (workRef.current ??= {
      grid: makeCanvas(FOG_GRID),
      low: makeCanvas(MASK_PX),
      mask: makeCanvas(MASK_PX),
      maskImg: null,
      drawn: false,
    });
    const mctx = w.mask.getContext("2d");
    if (!mctx) return;

    const dpr = Math.min(2, Math.max(1, window.devicePixelRatio || 1));
    const size = Math.round(MAP_PX * dpr);
    for (const c of [front, fade]) {
      if (c.width !== size) {
        c.width = size;
        c.height = size;
        w.drawn = false;
      }
    }

    // Keep the old picture on top so the new one can show through as it fades out.
    if (w.drawn) {
      fctx.setTransform(1, 0, 0, 1, 0, 0);
      fctx.globalCompositeOperation = "copy";
      fctx.drawImage(front, 0, 0);
      fade.style.transition = "none";
      fade.style.visibility = "visible";
      fade.style.opacity = "1";
    }

    // Black rgb, fog amount in alpha.
    w.maskImg ??= mctx.createImageData(MASK_PX, MASK_PX);
    writeFogMask(cells, w, w.maskImg);
    mctx.putImageData(w.maskImg, 0, 0);

    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, size, size);
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = "high";
    ctx.drawImage(w.mask, rect.x, rect.y, rect.w, rect.h);

    if (w.drawn) {
      void fade.offsetWidth; // start the transition from opacity 1
      fade.style.transition = `opacity ${REVEAL_FADE_MS}ms ease-out`;
      fade.style.opacity = "0";
    }
    w.drawn = true;
  }, [cells, version, rect.x, rect.y, rect.w, rect.h]);

  return (
    <>
      <canvas ref={frontRef} data-testid="map-fog-layer" style={canvasStyle} />
      <canvas
        ref={fadeRef}
        aria-hidden
        style={{ ...canvasStyle, opacity: 0, visibility: "hidden" }}
        onTransitionEnd={(event) => {
          // A faded-out layer still costs compositing; drop it until the next reveal.
          if (event.currentTarget.style.opacity === "0")
            event.currentTarget.style.visibility = "hidden";
        }}
      />
    </>
  );
};

export default memo(MapFogLayer);
