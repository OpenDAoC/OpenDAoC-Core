import { useEffect, useMemo, useRef, useState, type MouseEvent } from "react";

import { isTauri } from "../../http/http";
import { invoke } from "../../runtime";
import { signalRService } from "../../services/signalRService";
import { WindowType } from "../../util";
import { requestDynamicMapUpdate } from "../api/player";
import BTUIWindow from "../components/BTUIWindow";
import { useCharacterChange } from "../hooks/useCharacterChange";
import {
  HIT_AREA_ATTRIBUTE,
  useClickThroughHitAreas,
} from "../hooks/useClickThroughHitAreas";
import CompassMarker from "./CompassMarker";
import CompassSettingsPanel from "./CompassSettingsPanel";
import {
  COMPASS_ICON_SIZE,
  formatCompassDistance,
  layoutCompassMarkers,
} from "./compassLayout";
import { buildCompassTicks } from "./compassMath";
import { useCompassSettings } from "./compassSettings";
import { useCompassMarkers } from "./useCompassMarkers";
import "../shared.css";

/**
 * The names the compass announces itself under, so the server keeps pushing map
 * objects while it is open even when BTMap itself is closed.
 *
 * "Map" is there because that is the name the server already gates the map
 * object stream on, and the compass plots the same markers; a server that has
 * not heard of the compass still feeds it. Announcing a name a second window
 * may also hold is safe because `setWindowOpen` counts holders rather than
 * flipping a flag, so closing the compass cannot close BTMap's feed.
 */
export const COMPASS_WINDOW_NAMES = ["EzCompass", "Map"] as const;

/** Lane heights, in px before the window scale is applied. */
const RIBBON_HEIGHT = 18;
const MARKER_LANE_HEIGHT = COMPASS_ICON_SIZE + 4;
const DISTANCE_LANE_HEIGHT = 11;
const NAME_LANE_HEIGHT = 12;

const SETTINGS_PANEL_HEIGHT = 320;
const SETTINGS_PANEL_MIN_WIDTH = 430;

const MINOR_TICK_STEP_DEGREES = 15;

export default function EzCompass() {
  const { settings, updateSettings, setMarkerVisible, resetSettings } =
    useCompassSettings();
  const { player, facingBearing, targets, source } = useCompassMarkers();
  const [showSettings, setShowSettings] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

  // The window is transparent apart from the ribbon, so only the ribbon (and
  // the settings panel, while it is open) takes the mouse.
  useClickThroughHitAreas(rootRef);

  // No frame art of its own, so the hairline Windows draws around the window
  // would be the only thing visible around the ribbon.
  useEffect(() => {
    if (!isTauri) return;
    void invoke("suppress_btui_window_border").catch((error) =>
      console.warn("[EzCompass] Failed to suppress window border", error),
    );
  }, []);

  // Map objects are pushed while a window that needs them says it is open. The
  // compass needs the same feed BTMap does, so it asks for it under its own
  // name and pulls a full snapshot rather than waiting for the next push.
  useEffect(() => {
    for (const windowName of COMPASS_WINDOW_NAMES) {
      void signalRService.setWindowOpen(windowName, true).catch((error) =>
        console.warn("[EzCompass] Failed to announce open compass", {
          windowName,
          error,
        }),
      );
    }
    void requestDynamicMapUpdate(true).catch((error) =>
      console.warn("[EzCompass] Failed to request map objects", error),
    );

    return () => {
      for (const windowName of COMPASS_WINDOW_NAMES) {
        void signalRService.setWindowOpen(windowName, false).catch((error) =>
          console.warn("[EzCompass] Failed to announce closed compass", {
            windowName,
            error,
          }),
        );
      }
    };
  }, []);

  // Showing a hidden window does not remount it, so a character switch has to
  // re-pull the markers the previous character's session left behind.
  useCharacterChange(() => {
    void requestDynamicMapUpdate(true).catch(() => {});
  });

  const barHeight =
    MARKER_LANE_HEIGHT +
    RIBBON_HEIGHT +
    (settings.showDistances ? DISTANCE_LANE_HEIGHT : 0) +
    (settings.showNames ? NAME_LANE_HEIGHT : 0);

  const base = {
    width: showSettings
      ? Math.max(settings.width, SETTINGS_PANEL_MIN_WIDTH)
      : settings.width,
    height: barHeight + (showSettings ? SETTINGS_PANEL_HEIGHT : 0),
  };
  // A native window sized exactly to its content, so every layout change has to
  // resize it too - BTUIWindow does that whenever these change.
  const windowSize = {
    Width: Math.round(base.width * settings.scale),
    Height: Math.round(base.height * settings.scale),
  };

  const ticks = useMemo(
    () =>
      settings.showCardinals
        ? buildCompassTicks(
            facingBearing,
            settings.fieldOfView,
            MINOR_TICK_STEP_DEGREES,
          )
        : [],
    [facingBearing, settings.fieldOfView, settings.showCardinals],
  );

  const placed = useMemo(
    () =>
      player
        ? layoutCompassMarkers(targets, facingBearing, settings, settings.width)
        : [],
    [facingBearing, player, settings, targets],
  );

  const nameTop = 0;
  const markerTop = settings.showNames ? NAME_LANE_HEIGHT : 0;
  const distanceTop = markerTop + MARKER_LANE_HEIGHT;
  const ribbonTop =
    distanceTop + (settings.showDistances ? DISTANCE_LANE_HEIGHT : 0);

  // Holding Shift is what makes the window solid enough to grab - the native
  // side stops treating it as click-through - so it is also how it is moved.
  //
  // Whether Shift is down is left to the native side to check rather than read
  // off the event: BTUI overlays leave keyboard focus with DAoC, which is what
  // makes `event.shiftKey` unreliable here. Propagation stops either way, so
  // BTUIWindow's own Shift handler cannot start a second drag off one press -
  // two modal move loops for one button and the window ends up not moving.
  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (!isTauri || event.button !== 0) return;

    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();
    try {
      await invoke("start_shift_drag");
    } catch (error) {
      console.warn("[EzCompass] Failed to start Shift-drag", error);
    }
  };

  const onBarContextMenu = (event: MouseEvent<HTMLDivElement>) => {
    event.preventDefault();
    event.stopPropagation();
    setShowSettings((open) => !open);
  };

  const renderBar = () => (
    <div
      {...{ [HIT_AREA_ATTRIBUTE]: "" }}
      className="relative select-none overflow-hidden"
      style={{
        width: `${settings.width}px`,
        height: `${barHeight}px`,
        background: settings.showBackground
          ? "linear-gradient(180deg, rgba(20,20,20,0.82) 0%, rgba(8,8,8,0.88) 100%)"
          : undefined,
        border: settings.showBackground
          ? "1px solid rgba(74,69,64,0.55)"
          : undefined,
        boxShadow: settings.showBackground
          ? "inset 0 1px 0 rgba(255,255,255,0.06), 0 2px 6px rgba(0,0,0,0.6)"
          : undefined,
      }}
      onMouseDownCapture={startShiftDrag}
      onContextMenu={onBarContextMenu}
      title="Shift-drag to move. Right-click for settings."
    >
      {/* Dead ahead. Everything on the ribbon is read against this line. */}
      <div
        className="pointer-events-none absolute"
        style={{
          left: `${settings.width / 2}px`,
          top: `${markerTop}px`,
          height: `${ribbonTop + RIBBON_HEIGHT - markerTop}px`,
          width: "1px",
          transform: "translateX(-50%)",
          background:
            "linear-gradient(180deg, rgba(226,232,240,0.05) 0%, rgba(226,232,240,0.55) 100%)",
        }}
      />

      {ticks.map((tick) => {
        const left = tick.fraction * settings.width;
        return (
          <div
            key={tick.key}
            className="pointer-events-none absolute"
            style={{ left: `${left}px`, top: `${ribbonTop}px` }}
          >
            <div
              style={{
                width: "1px",
                height: tick.major ? "6px" : "3px",
                background: tick.major
                  ? "rgba(226,232,240,0.8)"
                  : "rgba(148,163,184,0.5)",
                transform: "translateX(-50%)",
              }}
            />
            {tick.label && (
              <span
                className="ysabeauBold absolute left-0 top-[6px] -translate-x-1/2 whitespace-nowrap leading-none"
                style={{
                  fontSize: "11px",
                  color:
                    tick.label.length === 1
                      ? "rgba(246,238,210,0.95)"
                      : "rgba(148,163,184,0.85)",
                  textShadow: "0 1px 2px rgba(0,0,0,0.95)",
                }}
              >
                {tick.label}
              </span>
            )}
          </div>
        );
      })}

      {placed.map((entry) => (
        <div
          key={`${entry.target.marker.type}:${entry.target.marker.id}`}
          className="pointer-events-none absolute"
          style={{
            left: `${entry.x}px`,
            top: `${markerTop}px`,
            width: `${MARKER_LANE_HEIGHT}px`,
            transform: "translateX(-50%)",
          }}
        >
          <div className="flex justify-center">
            <CompassMarker
              marker={entry.target.marker}
              size={entry.size}
              opacity={entry.opacity}
              pinnedSide={entry.pinnedSide}
            />
          </div>
        </div>
      ))}

      {settings.showNames &&
        placed.map((entry) => (
          <span
            key={`name-${entry.target.marker.type}:${entry.target.marker.id}`}
            className="ysabeau pointer-events-none absolute -translate-x-1/2 truncate text-center leading-none"
            style={{
              left: `${entry.x}px`,
              top: `${nameTop + 1}px`,
              maxWidth: "96px",
              fontSize: "10px",
              color: "rgba(226,232,240,0.85)",
              opacity: entry.opacity,
              textShadow: "0 1px 2px rgba(0,0,0,0.95)",
            }}
          >
            {entry.target.marker.name}
          </span>
        ))}

      {settings.showDistances &&
        placed.map((entry) => (
          <span
            key={`distance-${entry.target.marker.type}:${entry.target.marker.id}`}
            className="ysabeau pointer-events-none absolute -translate-x-1/2 whitespace-nowrap leading-none"
            style={{
              left: `${entry.x}px`,
              top: `${distanceTop}px`,
              fontSize: "10px",
              color: "rgba(203,213,225,0.9)",
              opacity: entry.opacity,
              textShadow: "0 1px 2px rgba(0,0,0,0.95)",
            }}
          >
            {formatCompassDistance(entry.target.distance)}
          </span>
        ))}

      {!player && (
        <span
          className="ysabeau pointer-events-none absolute left-1/2 -translate-x-1/2 whitespace-nowrap leading-none text-neutral-500"
          style={{ top: `${markerTop + 8}px`, fontSize: "11px" }}
        >
          {/* Which half of the chain is missing, so a compass that stays empty
              says why: nothing is arriving here, and no other window has heard
              anything either. Opening BTMap is the one thing a player can do
              about it. */}
          No position yet — open BTMap
        </span>
      )}
      {player && source === "shared" && targets.length === 0 && (
        <span
          className="ysabeau pointer-events-none absolute left-1/2 -translate-x-1/2 whitespace-nowrap leading-none text-neutral-600"
          style={{ top: `${markerTop + 8}px`, fontSize: "10px" }}
        >
          Nothing in range
        </span>
      )}
    </div>
  );

  return (
    <BTUIWindow
      width={windowSize.Width}
      height={windowSize.Height}
      type={WindowType.EzCompass}
      // Every corner control BTUIWindow offers would land on the ribbon, which
      // starts at 0,0 and is only as tall as its icons. Shift-drag moves this
      // window and a right-click on the ribbon opens its settings instead.
      showDragHandle={false}
      showDefaultCloseButton={false}
      showResizeHandle={false}
      containerClassName="bg-transparent"
    >
      <div
        ref={rootRef}
        className="relative h-full w-full"
        style={{
          width: `${base.width}px`,
          height: `${base.height}px`,
          transform: `scale(${settings.scale})`,
          transformOrigin: "top left",
        }}
      >
        {renderBar()}
        {showSettings && (
          <div
            className="absolute left-0"
            style={{
              top: `${barHeight}px`,
              width: `${base.width}px`,
              height: `${SETTINGS_PANEL_HEIGHT}px`,
            }}
          >
            <CompassSettingsPanel
              settings={settings}
              onChange={updateSettings}
              onMarkerVisibleChange={setMarkerVisible}
              onReset={resetSettings}
              onClose={() => setShowSettings(false)}
            />
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}
