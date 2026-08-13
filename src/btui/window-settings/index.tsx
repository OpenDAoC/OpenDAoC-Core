import { useEffect, useState, type CSSProperties } from "react";

import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import { readWindowExtraData } from "../windowExtraData";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { useWindowSettings } from "../hooks/useWindowSettings";
import {
  hideCurrentBTUIWindow,
  requestBTUIWindowAction,
} from "../runtime/windowControl";
import {
  MAX_WINDOW_OPACITY,
  MIN_WINDOW_OPACITY,
  WindowAnchorPicker,
  WindowOpacitySlider,
} from "../components/windowSettingsControls";
import type { WindowSettingsTarget } from "../runtime/windowSettingsSurface";
import type { WindowAnchor } from "../../models/config";
import "../shared.css";

// Matches the manifest entry for `window-settings`, which is the size the
// surface is allocated at.
//
// The height is what the rows below actually measure, plus the frame's own 8px
// border on each side and a little slack — not a round number. A column that
// comes to more than this shrinks its items rather than scrolling, so being a
// few pixels short shows up as clipped text somewhere in the panel. It is also
// tall enough to hold this window's own right-click menu, since this is the one
// window that still draws that menu inline.
const SIZE = {
  Width: 260,
  Height: 408,
};

const EMPTY_WINDOW_OPACITY: Record<string, number> = {};
const EMPTY_WINDOW_ANCHORS: Record<string, WindowAnchor> = {};

const isTarget = (value: unknown): value is WindowSettingsTarget =>
  typeof value === "object" &&
  value !== null &&
  typeof (value as WindowSettingsTarget).windowKey === "string" &&
  (value as WindowSettingsTarget).windowKey.length > 0;

/**
 * The settings for whichever BTUI window summoned this panel.
 *
 * Opacity and the anchor are plain configuration keyed by the target's name, so
 * writing them here reaches the target through the shared store exactly as if it
 * had set them itself. Reload and Reset Size are not configuration — they are
 * things only that window can do to itself — so those are relayed as window
 * actions and carried out over there.
 */
export default function WindowSettingsWindow() {
  const [target, setTarget] = useState<WindowSettingsTarget | null>(() => {
    const stored = readWindowExtraData<unknown>();
    return isTarget(stored) ? stored : null;
  });

  // The panel is one surface shared by every window, so a right-click on a
  // different window re-points the one already open rather than opening another.
  useEffect(() => {
    const onExtraData = (event: Event) => {
      const detail = (event as CustomEvent<unknown>).detail;
      setTarget(isTarget(detail) ? detail : null);
    };
    window.addEventListener("btui-window-extra-data", onExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", onExtraData);
  }, []);

  const [savedWindowOpacity, updateWindowOpacity] = useWindowSettings(
    "windowOpacity",
    EMPTY_WINDOW_OPACITY,
  );
  const [savedWindowAnchors, updateWindowAnchors] = useWindowSettings(
    "windowAnchors",
    EMPTY_WINDOW_ANCHORS,
  );

  const windowKey = target?.windowKey ?? "";
  const opacity = savedWindowOpacity[windowKey] ?? 1;
  const anchor: WindowAnchor = savedWindowAnchors[windowKey] ?? "none";

  const changeOpacity = (next: number) => {
    if (!windowKey) return;
    updateWindowOpacity({
      [windowKey]: Math.max(
        MIN_WINDOW_OPACITY,
        Math.min(MAX_WINDOW_OPACITY, next),
      ),
    });
  };

  const changeAnchor = (next: WindowAnchor) => {
    if (!windowKey) return;
    updateWindowAnchors({ [windowKey]: next });
  };

  const rowButtonClass =
    "h-[26px] w-full border border-neutral-700/70 px-2 text-left text-[13px] text-neutral-300 transition-colors hover:bg-[#4a4540]/20 hover:text-white disabled:border-neutral-800/70 disabled:text-neutral-600";

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.WindowSettings}
      containerClassName=""
      showResizeHandle={false}
      showCornerIcons
    >
      <div
        className="ysabeau nine-slice-frame relative select-none text-white"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "8px",
          } as CSSProperties
        }
      >
        {/* The top padding clears the window's corner controls, and the gap is
            kept tight: the rows have to come to less than the window's height,
            because a flex column that overflows shrinks its items — which is
            what had the title clipping its own line. `shrink-0` keeps that from
            being how it fails again. The buttons take the slack instead, since
            `mt-auto` holds them at the bottom whatever is left over. */}
        <div className="flex h-full flex-col gap-1 px-3 pb-3 pt-[18px]">
          <div className="shrink-0 truncate px-6 text-center text-[14px] text-neutral-300">
            {target ? target.title : "No window selected"}
          </div>

          <WindowOpacitySlider
            opacity={opacity}
            onChange={changeOpacity}
            disabled={!target}
            size="regular"
          />

          <WindowAnchorPicker
            anchor={anchor}
            onChange={changeAnchor}
            disabled={!target}
            size="regular"
          />

          <div className="mt-auto flex flex-col gap-1">
            {target?.link && (
              <button
                className={rowButtonClass}
                onClick={() =>
                  void openWindow(
                    { WindowName: target.link!.windowName },
                    target.link!.extraData,
                  )
                }
              >
                {target.link.label}
              </button>
            )}
            <button
              className={rowButtonClass}
              disabled={!target || opacity === 1}
              onClick={() => changeOpacity(1)}
            >
              Reset Opacity
            </button>
            <button
              className={rowButtonClass}
              disabled={!target}
              onClick={() => requestBTUIWindowAction(windowKey, "resetSize")}
            >
              Reset Size
            </button>
            <button
              className={rowButtonClass}
              disabled={!target}
              onClick={() => requestBTUIWindowAction(windowKey, "reload")}
            >
              Reload Window
            </button>
            <button
              className={rowButtonClass}
              onClick={() => void hideCurrentBTUIWindow()}
            >
              Close
            </button>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
