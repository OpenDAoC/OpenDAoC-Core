import { useEffect, useRef, useState } from "react";
import {
  TERRITORY_HOVER_EVENT,
  TERRITORY_HOVER_MOVE_EVENT,
} from "./FogOfWarOverlay";

interface Count {
  current: number;
  max: number;
}

interface Detail {
  kind: "territory";
  name: string;
  charted: boolean;
  places: Count | null;
  nameds: Count | null;
  composition: {
    total: number;
    dominantLabel: string;
    dominantColor: string;
    segments: { label: string; color: string; percent: number }[];
  };
}

const OFFSET = 16;
const WIDTH = 230;

/**
 * The card for the territory under the cursor: its name, whether it is charted,
 * places and nameds found in it, and its monster threat. It floats beside the
 * cursor (never over the side panel) and moves without re-rendering the window.
 */
export default function TerritoryHoverCard() {
  const [detail, setDetail] = useState<Detail | null>(null);
  const ref = useRef<HTMLDivElement>(null);
  const at = useRef({ x: 0, y: 0 });

  // The map window may be CSS-scaled, which makes it the containing block of a
  // "fixed" element: measure where (0, 0) lands and how big a pixel is, once
  // per card, and place the card in screen pixels from there.
  const frame = useRef<{ ox: number; oy: number; scale: number } | null>(null);
  const place = () => {
    const card = ref.current;
    if (!card) return;
    if (!frame.current) {
      card.style.transform = "translate(0px, 0px)";
      const r = card.getBoundingClientRect();
      frame.current = { ox: r.left, oy: r.top, scale: r.width / WIDTH || 1 };
    }
    const { ox, oy, scale } = frame.current;
    const { x, y } = at.current;
    const width = WIDTH * scale;
    const height = card.getBoundingClientRect().height || 120 * scale;
    let left = x + OFFSET;
    let top = y + OFFSET;
    if (left + width > window.innerWidth - 4) left = x - OFFSET - width;
    if (top + height > window.innerHeight - 4) top = y - OFFSET - height;
    left = Math.max(4, left);
    top = Math.max(4, top);
    card.style.transform = `translate(${(left - ox) / scale}px, ${(top - oy) / scale}px)`;
  };

  useEffect(() => {
    const onHover = (e: Event) => setDetail((e as CustomEvent).detail ?? null);
    const onMove = (e: Event) => {
      at.current = (e as CustomEvent).detail;
      place();
    };
    window.addEventListener(TERRITORY_HOVER_EVENT, onHover);
    window.addEventListener(TERRITORY_HOVER_MOVE_EVENT, onMove);
    return () => {
      window.removeEventListener(TERRITORY_HOVER_EVENT, onHover);
      window.removeEventListener(TERRITORY_HOVER_MOVE_EVENT, onMove);
    };
  }, []);

  useEffect(() => {
    frame.current = null;
    place();
  }, [detail]);

  if (!detail) return null;
  const { composition } = detail;
  return (
    <div
      ref={ref}
      data-territory-card=""
      className="pointer-events-none fixed left-0 top-0 z-[10001] text-left border border-neutral-700/70 bg-black/95 px-[10px] py-[8px] text-[13px] leading-[16px] text-neutral-300 shadow-[0_8px_18px_rgba(0,0,0,0.55)]"
      style={{ width: WIDTH }}
    >
      <div className="ysabeauBold truncate text-[14px] text-btgold">
        {detail.name}
      </div>
      <div
        className={`mb-[6px] text-[12px] ${detail.charted ? "text-neutral-400" : "text-neutral-500"}`}
      >
        {detail.charted ? "Charted" : "Not charted yet"}
      </div>
      {!!(detail.places?.max || detail.nameds?.max) && (
        <div className="mb-[6px] grid grid-cols-2 gap-[6px]">
          {!!detail.places?.max && (
            <div className="border border-neutral-800 bg-neutral-950/80 px-[6px] py-[3px]">
              <div className="text-[11px] uppercase text-neutral-500">
                Places
              </div>
              <div className="ysabeauBold text-violet-200">
                {detail.places.current} / {detail.places.max}
              </div>
            </div>
          )}
          {!!detail.nameds?.max && (
            <div className="border border-neutral-800 bg-neutral-950/80 px-[6px] py-[3px]">
              <div className="text-[11px] uppercase text-neutral-500">
                Nameds
              </div>
              <div className="ysabeauBold text-red-200">
                {detail.nameds.current} / {detail.nameds.max}
              </div>
            </div>
          )}
        </div>
      )}
      <div className="mb-[3px] text-[11px] uppercase text-neutral-500">
        Monster threat
      </div>
      <div className="mb-[3px] flex h-[7px] overflow-hidden border border-neutral-800">
        {composition.total > 0 ? (
          composition.segments
            .filter((s) => s.percent > 0)
            .map((s) => (
              <div
                key={s.label}
                style={{ width: `${s.percent}%`, background: s.color }}
              />
            ))
        ) : (
          <div className="w-full bg-neutral-800" />
        )}
      </div>
      <div
        className="ysabeauBold text-[12px]"
        style={{ color: composition.dominantColor }}
      >
        {composition.total > 0 ? composition.dominantLabel : "No monsters"}
      </div>
    </div>
  );
}
