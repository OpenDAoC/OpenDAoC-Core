import { useCallback, useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";

import { useAnchoredPopup } from "./anchoredPopup";

const POPUP_WIDTH = 196;
const POPUP_MAX_HEIGHT = 260;
const MIN_DROP_SPACE = 200;
const SV_HEIGHT = 96;

/** A starting point for the colors this game's text is usually tinted with. */
const PRESETS = [
  "#ffffff",
  "#d4d4d4",
  "#8c8c8c",
  "#000000",
  "#ff4d4d",
  "#ff9a3c",
  "#ffe14d",
  "#7ddc5a",
  "#4dd2ff",
  "#4d7dff",
  "#b06bff",
  "#ff6bc4",
];

interface Hsv {
  h: number;
  s: number;
  v: number;
}

function clamp01(value: number): number {
  return Math.min(1, Math.max(0, value));
}

export function normalizeHex(value: string): string {
  const text = value.trim().replace(/^#/, "");
  const expanded =
    text.length === 3
      ? text
          .split("")
          .map((char) => char + char)
          .join("")
      : text;
  return /^[0-9a-fA-F]{6}$/.test(expanded) ? `#${expanded.toLowerCase()}` : "";
}

function hexToHsv(hex: string): Hsv {
  const normalized = normalizeHex(hex) || "#000000";
  const r = parseInt(normalized.slice(1, 3), 16) / 255;
  const g = parseInt(normalized.slice(3, 5), 16) / 255;
  const b = parseInt(normalized.slice(5, 7), 16) / 255;
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const delta = max - min;

  let h = 0;
  if (delta > 0) {
    if (max === r) h = ((g - b) / delta) % 6;
    else if (max === g) h = (b - r) / delta + 2;
    else h = (r - g) / delta + 4;
    h *= 60;
    if (h < 0) h += 360;
  }

  return { h, s: max === 0 ? 0 : delta / max, v: max };
}

function hsvToHex({ h, s, v }: Hsv): string {
  const c = v * s;
  const x = c * (1 - Math.abs(((h / 60) % 2) - 1));
  const m = v - c;
  const sector = Math.floor(h / 60) % 6;
  const [r, g, b] = [
    [c, x, 0],
    [x, c, 0],
    [0, c, x],
    [0, x, c],
    [x, 0, c],
    [c, 0, x],
  ][sector];
  const channel = (value: number) =>
    Math.round((value + m) * 255)
      .toString(16)
      .padStart(2, "0");
  return `#${channel(r)}${channel(g)}${channel(b)}`;
}

/** Follows the pointer until it is released, wherever it goes. */
function useDrag(onMove: (event: MouseEvent) => void) {
  const handler = useRef(onMove);
  handler.current = onMove;

  return useCallback((event: React.MouseEvent) => {
    event.preventDefault();
    handler.current(event.nativeEvent);
    const move = (moveEvent: MouseEvent) => handler.current(moveEvent);
    const up = () => {
      window.removeEventListener("mousemove", move);
      window.removeEventListener("mouseup", up);
    };
    window.addEventListener("mousemove", move);
    window.addEventListener("mouseup", up);
  }, []);
}

export interface SettingsColorFieldProps {
  value: string;
  ariaLabel: string;
  onChange: (next: string) => void;
  className?: string;
  swatchClassName: string;
  popupClassName: string;
  hexInputClassName: string;
}

/**
 * A color picker drawn in the page.
 *
 * `<input type="color">` opens the platform's color dialog, which in game has
 * nowhere to appear: the page is rendered offscreen by CEF into the game's back
 * buffer and there is no real browser window behind it, so clicking the swatch
 * simply did nothing. This is the same fix the drop-downs needed.
 */
export function SettingsColorField({
  value,
  ariaLabel,
  onChange,
  className,
  swatchClassName,
  popupClassName,
  hexInputClassName,
}: SettingsColorFieldProps) {
  const [open, setOpen] = useState(false);
  const [hexDraft, setHexDraft] = useState(value);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const popupRef = useRef<HTMLDivElement>(null);
  const svRef = useRef<HTMLDivElement>(null);
  const hueRef = useRef<HTMLDivElement>(null);
  const close = useCallback(() => setOpen(false), []);

  const popupStyle = useAnchoredPopup({
    open,
    onClose: close,
    triggerRef,
    popupRef,
    width: POPUP_WIDTH,
    maxHeight: POPUP_MAX_HEIGHT,
    minDropSpace: MIN_DROP_SPACE,
  });

  const hsv = hexToHsv(value);
  // Dragging into the black or grey edges of the square would otherwise throw
  // away the hue the player picked, since those colors no longer carry one.
  const [hue, setHue] = useState(hsv.h);
  const activeHue = hsv.s > 0 && hsv.v > 0 ? hsv.h : hue;

  useEffect(() => setHexDraft(value), [value, open]);

  const emit = (next: Hsv) => {
    setHue(next.h);
    onChange(hsvToHex(next));
  };

  const onSvDrag = useDrag((event) => {
    const rect = svRef.current?.getBoundingClientRect();
    if (!rect) return;
    emit({
      h: activeHue,
      s: clamp01((event.clientX - rect.left) / rect.width),
      v: 1 - clamp01((event.clientY - rect.top) / rect.height),
    });
  });

  const onHueDrag = useDrag((event) => {
    const rect = hueRef.current?.getBoundingClientRect();
    if (!rect) return;
    emit({
      h: clamp01((event.clientX - rect.left) / rect.width) * 360,
      s: hsv.s > 0 ? hsv.s : 1,
      v: hsv.v > 0 ? hsv.v : 1,
    });
  });

  const commitHex = (text: string) => {
    const normalized = normalizeHex(text);
    if (!normalized) {
      setHexDraft(value);
      return;
    }
    setHue(hexToHsv(normalized).h);
    onChange(normalized);
  };

  return (
    <div className={`min-w-0 ${className ?? ""}`}>
      <button
        ref={triggerRef}
        type="button"
        className={swatchClassName}
        aria-label={ariaLabel}
        aria-expanded={open}
        style={{ backgroundColor: normalizeHex(value) || "#000000" }}
        onClick={() => setOpen((current) => !current)}
      />
      {open &&
        createPortal(
          <div
            ref={popupRef}
            role="dialog"
            aria-label={ariaLabel}
            className={popupClassName}
            style={popupStyle}
          >
            <div
              ref={svRef}
              className="relative w-full cursor-crosshair"
              style={{
                height: `${SV_HEIGHT}px`,
                background: `linear-gradient(to top, #000, transparent), linear-gradient(to right, #fff, hsl(${activeHue} 100% 50%))`,
              }}
              onMouseDown={onSvDrag}
            >
              <div
                className="pointer-events-none absolute h-[9px] w-[9px] -translate-x-1/2 -translate-y-1/2 rounded-full border border-black shadow-[0_0_0_1px_rgba(255,255,255,0.9)]"
                style={{
                  left: `${hsv.s * 100}%`,
                  top: `${(1 - hsv.v) * 100}%`,
                }}
              />
            </div>
            <div
              ref={hueRef}
              className="relative mt-[6px] h-[10px] w-full cursor-pointer"
              style={{
                background:
                  "linear-gradient(to right, #f00, #ff0, #0f0, #0ff, #00f, #f0f, #f00)",
              }}
              onMouseDown={onHueDrag}
            >
              <div
                className="pointer-events-none absolute top-0 h-full w-[3px] -translate-x-1/2 border border-black shadow-[0_0_0_1px_rgba(255,255,255,0.9)]"
                style={{ left: `${(activeHue / 360) * 100}%` }}
              />
            </div>
            <div className="mt-[6px] grid grid-cols-6 gap-[3px]">
              {PRESETS.map((preset) => (
                <button
                  key={preset}
                  type="button"
                  aria-label={preset}
                  className="h-[16px] w-full border border-black/70"
                  style={{ backgroundColor: preset }}
                  onClick={() => {
                    setHue(hexToHsv(preset).h);
                    onChange(preset);
                  }}
                />
              ))}
            </div>
            <input
              type="text"
              spellCheck={false}
              className={`mt-[6px] ${hexInputClassName}`}
              aria-label={`${ariaLabel} hex value`}
              value={hexDraft}
              onChange={(event) => setHexDraft(event.target.value)}
              onBlur={(event) => commitHex(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === "Enter") commitHex(hexDraft);
                if (event.key === "Escape") close();
              }}
            />
          </div>,
          document.body,
        )}
    </div>
  );
}
