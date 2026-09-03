import {
  WINDOW_ANCHOR_LABELS,
  WINDOW_ANCHOR_TOOLTIPS,
  WINDOW_CORNER_ANCHORS,
} from "../runtime/windowControl";
import { BTTooltip } from "../design-system";
import type { ReactElement } from "react";
import type { WindowAnchor } from "../../models/config";

/**
 * The controls that configure a BTUI window, shared by the two places they are
 * offered from: a window's own right-click menu, and the settings panel that
 * stands in for it when the window is too small to draw one.
 */
/**
 * A window's own opacity stops short of invisible on purpose: it is what the
 * window is left at, and a player who drags it to nothing has no way of finding
 * the window again to drag it back.
 */
export const MIN_WINDOW_OPACITY = 0.1;

/**
 * Fading while moving is allowed all the way to invisible. It is a state the
 * window comes straight back out of the moment the player stands still, so
 * there is nothing to lose it in.
 */
export const MIN_WINDOW_OPACITY_MOVING = 0;

export const MAX_WINDOW_OPACITY = 1;

/**
 * How much room the controls have to work with.
 *
 * "compact" is a window's own right-click menu, which is 154px wide and drawn
 * inside the window it configures — at any larger size "Bottom Right" no longer
 * fits its half of the anchor grid. "regular" is the settings panel, which is a
 * surface of its own and can be read at arm's length.
 */
export type WindowSettingsControlSize = "compact" | "regular";

const LABEL_CLASS: Record<WindowSettingsControlSize, string> = {
  compact: "text-[11px]",
  regular: "text-[13px]",
};

const BUTTON_TEXT_CLASS: Record<WindowSettingsControlSize, string> = {
  compact: "text-[10px]",
  regular: "text-[12px]",
};

export function WindowOpacitySlider({
  opacity,
  onChange,
  disabled = false,
  size = "compact",
}: {
  opacity: number;
  onChange: (opacity: number) => void;
  disabled?: boolean;
  size?: WindowSettingsControlSize;
}) {
  return (
    <div>
      <div
        className={`mb-1 flex items-center justify-between text-neutral-400 ${LABEL_CLASS[size]}`}
      >
        <span>Opacity</span>
        <span className="text-btgold">{Math.round(opacity * 100)}%</span>
      </div>
      <input
        aria-label="Window opacity"
        className="btui-roleplay-slider"
        type="range"
        min={MIN_WINDOW_OPACITY}
        max={MAX_WINDOW_OPACITY}
        step={0.05}
        value={opacity}
        disabled={disabled}
        onChange={(event) => onChange(Number(event.currentTarget.value))}
      />
    </div>
  );
}

/**
 * Explains what an anchor button does, wrapping the button itself so nothing is
 * added to the grid it sits in.
 *
 * The tooltip is wider than the compact menu the buttons can be drawn in, so it
 * carries its own width rather than inheriting the surface's.
 */
function AnchorTooltip({
  anchor,
  children,
}: {
  anchor: WindowAnchor;
  children: ReactElement;
}) {
  return (
    <BTTooltip
      placement="top"
      tooltip={
        <span className="block max-w-[240px]">
          {WINDOW_ANCHOR_TOOLTIPS[anchor]}
        </span>
      }
    >
      {children}
    </BTTooltip>
  );
}

/** The four corners in a 2×2, over the horizontal centre and the off state —
 *  neither of which is a corner to put in the grid. */
export function WindowAnchorPicker({
  anchor,
  onChange,
  disabled = false,
  size = "compact",
}: {
  anchor: WindowAnchor;
  onChange: (anchor: WindowAnchor) => void;
  disabled?: boolean;
  size?: WindowSettingsControlSize;
}) {
  const buttonClass = (value: WindowAnchor) =>
    `h-[26px] border px-1 transition-colors disabled:border-neutral-800/70 disabled:text-neutral-600 ${BUTTON_TEXT_CLASS[size]} ${
      anchor === value
        ? "border-btgold/60 bg-[#4a4540]/40 text-white"
        : "border-neutral-700/70 text-neutral-300 hover:bg-[#4a4540]/20 hover:text-white"
    }`;

  return (
    <div>
      <div
        className={`mb-1 flex items-center justify-between text-neutral-400 ${LABEL_CLASS[size]}`}
      >
        <span>Anchor</span>
        <span className="text-btgold">{WINDOW_ANCHOR_LABELS[anchor]}</span>
      </div>
      <div className="grid grid-cols-2 gap-1">
        {WINDOW_CORNER_ANCHORS.map((corner) => (
          <AnchorTooltip key={corner} anchor={corner}>
            <button
              className={buttonClass(corner)}
              disabled={disabled}
              onClick={() => onChange(corner)}
            >
              {WINDOW_ANCHOR_LABELS[corner]}
            </button>
          </AnchorTooltip>
        ))}
      </div>
      <div className="mt-1 grid grid-cols-2 gap-1">
        <AnchorTooltip anchor="centerX">
          <button
            className={buttonClass("centerX")}
            disabled={disabled}
            onClick={() => onChange("centerX")}
          >
            {WINDOW_ANCHOR_LABELS.centerX}
          </button>
        </AnchorTooltip>
        <AnchorTooltip anchor="none">
          <button
            className={buttonClass("none")}
            disabled={disabled || anchor === "none"}
            onClick={() => onChange("none")}
          >
            No Anchor
          </button>
        </AnchorTooltip>
      </div>
    </div>
  );
}
