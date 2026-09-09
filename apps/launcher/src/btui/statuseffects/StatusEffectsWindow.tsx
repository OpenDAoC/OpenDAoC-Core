import {
  useEffect,
  useMemo,
  useState,
  type CSSProperties,
  type MouseEvent,
} from "react";

import { getCurrentWebviewWindow, invoke } from "../../runtime";

import { isCefInGame, isTauri } from "../../http/http";
import { iconSprite } from "../../icons";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import { BORDER_COLOR, WindowType } from "../../util";
import { canCancelStatusEffect } from "../api/statusEffects";
import { subscribeAutoOpenVisibility } from "../autoOpenWindows";
import BTUIWindow from "../components/BTUIWindow";
import {
  centerCurrentBTUIWindowX,
  hideCurrentBTUIWindow,
  subscribeBTUIWindowAction,
} from "../runtime/windowControl";
import {
  openWindowSettingsSurface,
  type WindowSettingsLink,
} from "../runtime/windowSettingsSurface";
import OverlayTooltip from "../components/OverlayTooltip";
import { useIconVersion } from "../hooks/useIconVersion";
import { lookupEffectInfo } from "./effectInfo";
import {
  effectCell,
  EFFECTS_WINDOW_LABEL,
  useEffectsLayout,
  type StatusEffectsLayout,
} from "./effectsLayout";
import {
  expiringAnimationClass,
  isExpiringSoon,
  type ExpiringEffectAnimation,
} from "./expiringEffect";
import { seLog } from "./log";
import {
  secondsRemaining,
  useStatusEffects,
  type TrackedStatusEffect,
} from "./useStatusEffects";
import "../shared.css";

const CELL = 32;
const CELL_GAP = 2;

// The fallback right-click menu, which holds one item. Only reached where the
// settings panel cannot be opened — outside the game, where these windows are
// real OS windows rather than surfaces.
const MENU_WIDTH = 120;
const MENU_HEIGHT = 26;

// How the icons are laid out is configured in the in-game settings, and a
// right-click here used to be the way to reach them. The settings panel answers
// that right-click now, so it carries the way on rather than replacing it.
const EFFECTS_SETTINGS_LINK: WindowSettingsLink = {
  label: "Effects Settings",
  windowName: "InGameSettings",
  extraData: { category: "effects" },
};

// Laid over the sprite as a background layer of its own, which is why it is a
// gradient rather than a colour: a flat colour can only be the last layer.
const IMMUNITY_TINT =
  "linear-gradient(rgba(176, 36, 36, 0.45), rgba(176, 36, 36, 0.45))";

// A grid this many cells across and deep, at its natural size, before the
// window's scale is applied to it.
const gridSize = (columns: number, rows: number) => ({
  Width: columns * CELL + (columns - 1) * CELL_GAP,
  Height: rows * CELL + (rows - 1) * CELL_GAP,
});

/**
 * The cells the icons actually reach, which the legacy overlay is sized to.
 *
 * There every pixel of the window is an OS window that takes the mouse away
 * from the game, and it draws nothing but the icons themselves — so a window
 * laid out for sixteen columns while three effects are running would spend the
 * other thirteen swallowing clicks meant for whatever is behind it. Wrapping is
 * unchanged: a filled row is still `maxColumns` wide and a filled column still
 * `maxRows` deep, so the icons land in exactly the cells they always did.
 */
const occupiedExtent = (layout: StatusEffectsLayout, count: number) => {
  // Never smaller than a single cell. A zero-sized window is one the legacy
  // overlay path cannot size or show at all, and it would stay invisible even
  // once effects came back.
  const filled = Math.max(1, count);

  return layout.orientation === "vertical"
    ? {
        columns: Math.ceil(filled / layout.maxRows),
        rows: Math.min(filled, layout.maxRows),
      }
    : {
        columns: Math.min(filled, layout.maxColumns),
        rows: Math.ceil(filled / layout.maxColumns),
      };
};

// Past this the effect is long enough to count as simply "on", and the number
// says nothing the player is going to act on.
const COUNTDOWN_CEILING = 60 * 60;

// Under a minute reads as a plain second count, the way the game's own effect
// bar does. Longer than that it is whole minutes, rounded down: a minute that
// has not finished has not passed, so 19m59s reads as 19m and never as 20m.
const countdownLabel = (seconds: number) => {
  if (seconds > COUNTDOWN_CEILING) return null;
  return seconds >= 60 ? `${Math.floor(seconds / 60)}m` : `${seconds}`;
};

function EffectIcon({
  effect,
  seconds,
  iconVersion,
  expiringAnimation,
}: {
  effect: TrackedStatusEffect;
  seconds: number | null;
  iconVersion: "old" | "new";
  expiringAnimation?: ExpiringEffectAnimation;
}) {
  // Keyed off the ids rather than the effect, which is a fresh object every time
  // a push re-tracks it — several times a second while anything is counting.
  const info = useMemo(
    () => lookupEffectInfo(effect),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [effect.Tip, effect.Icon, effect.Name, effect.Imm],
  );

  // The server says which table `Icon` is a row in, so this is a lookup rather
  // than the guess it used to be. Nothing is tried a second way: a miss here
  // means no table answers for the id, and reading it as some other kind would
  // land on real but wrong artwork rather than on a blank.
  const sprite = iconSprite(effect.Kind, effect.Icon, CELL, iconVersion);

  // An immunity timer or a disabled effect is not something running on the
  // player, it is something they are protected from — so the artwork is washed
  // red rather than drawn as a live effect. Composed into the one background so
  // the tint animates with the sprite when the icon is about to run out.
  const background = effect.Imm
    ? [IMMUNITY_TINT, sprite?.background].filter(Boolean).join(", ")
    : sprite?.background;
  const borderColor = sprite ? BORDER_COLOR[sprite.borderId] : undefined;

  const countdown =
    seconds != null && seconds > 0 ? countdownLabel(seconds) : null;

  const icon = (
    <div
      className="relative h-full w-full"
      style={
        {
          // Held back from a live effect, but only a little: the red is what
          // says what it is, and a faded icon is harder to recognise.
          opacity: effect.Imm ? 0.8 : 1,
        } as CSSProperties
      }
    >
      {/* The sprite is its own layer so the animation that calls out an effect
          about to run out takes the artwork with it and leaves the countdown —
          the one thing worth reading at that point — sitting still. */}
      <div
        className={`absolute inset-0 ${
          isExpiringSoon(seconds)
            ? expiringAnimationClass(expiringAnimation)
            : ""
        }`}
        style={
          {
            background,
            boxShadow: borderColor
              ? `inset 0 0 0 1px ${borderColor}`
              : undefined,
          } as CSSProperties
        }
      />
      {/* Held a pixel in from the corner, with digits of one fixed width: on
          the last icon of a row the right edge is the window's own, and a
          countdown that grew or shrank there — glyph widths differ, and the
          outline reaches a pixel further still — was clipped against it and
          read as the window itself changing size. */}
      {countdown && (
        <span className="btui-effect-timer absolute bottom-[1px] right-[2px] text-[11px] font-bold leading-[12px] tabular-nums text-white">
          {countdown}
        </span>
      )}
    </div>
  );

  if (!info) return icon;

  // Placed below the icon: the windows are wide and shallow by default, so
  // there is far more room under them than beside them.
  return (
    <OverlayTooltip content={{ kind: "statusEffect", info }} placement="bottom">
      {icon}
    </OverlayTooltip>
  );
}

export default function StatusEffectsWindow({
  polarity,
}: {
  polarity: "positive" | "negative";
}) {
  const { effects, now, cancelEffect } = useStatusEffects(polarity);
  const { iconVersion } = useIconVersion();
  const layout = useEffectsLayout(polarity);
  const [menuOpen, setMenuOpen] = useState(false);

  // With no frame art of its own, the window would otherwise show nothing but
  // the hairline Windows draws around it — brightest while a Shift-drag holds
  // it active, which is exactly when the player is looking at it.
  useEffect(() => {
    if (!isTauri) return;

    void invoke("suppress_btui_window_border").catch((error) =>
      console.warn("[StatusEffects] Failed to suppress window border", error),
    );
  }, []);

  // These windows have no close button of their own, so the settings toggle is
  // the only way to put one away — and in CEF nothing outside a surface can
  // hide it, so the toggle arrives as a broadcast and the window obeys it here.
  useEffect(
    () =>
      subscribeAutoOpenVisibility(EFFECTS_WINDOW_LABEL[polarity], (enabled) => {
        if (enabled) return;
        void hideCurrentBTUIWindow().then((hidden) => {
          if (!hidden) {
            console.warn("[StatusEffects] Failed to hide window", { polarity });
          }
        });
      }),
    [polarity],
  );

  // "Snap to X center" is pressed in the settings window, which cannot move a
  // surface that is not its own, so the request arrives here as a broadcast
  // too.
  useEffect(
    () =>
      subscribeBTUIWindowAction(
        EFFECTS_WINDOW_LABEL[polarity],
        "centerX",
        () => {
          void centerCurrentBTUIWindowX().then((centered) => {
            if (!centered) {
              console.warn("[StatusEffects] Failed to centre window", {
                polarity,
              });
            }
          });
        },
      ),
    [polarity],
  );

  const windowType =
    polarity === "positive"
      ? WindowType.PositiveEffects
      : WindowType.NegativeEffects;

  // Shift-right-click cancels an effect; a plain right-click opens this window's
  // settings instead. A shift-right-click on something the player can't cancel
  // is left to fall through to the same settings rather than doing nothing at
  // all.
  //
  // The icons are what a right-click can land on — every other pixel of this
  // window is transparent and passes the click through — so this is where the
  // window's own menu is summoned from, rather than BTUIWindow's handler, which
  // the icons' `stopPropagation` never reaches.
  const onEffectContextMenu = (
    event: MouseEvent<HTMLDivElement>,
    effect: TrackedStatusEffect,
  ) => {
    event.preventDefault();
    event.stopPropagation();

    if (event.shiftKey && canCancelStatusEffect(effect)) {
      void cancelEffect(effect);
      return;
    }

    // A window one icon wide has nowhere to draw a menu, which is the whole
    // reason the panel is a surface of its own. Where there is no panel to open
    // — outside the game — the window still grows to hold the small menu below.
    if (
      openWindowSettingsSurface(
        windowType,
        EFFECTS_SETTINGS_LINK,
        event.clientX,
        event.clientY,
      )
    ) {
      return;
    }

    setMenuOpen(true);
  };

  const openEffectSettings = () => {
    setMenuOpen(false);
    void openWindow({ WindowName: "InGameSettings" }, { category: "effects" });
  };

  // Holding Shift is what makes the window solid enough to grab — the native
  // side stops treating it as click-through — so it is also how it is moved.
  //
  // Companion windows use the native command, which checks the physical Shift
  // key because the overlay leaves keyboard focus with DAoC. CEF surfaces
  // receive the modifier on their forwarded mouse event, and request their
  // native drag through the host bridge instead. Kept away from BTUIWindow's
  // own Shift handler, since two drags off one press re-enter the modal move
  // loop and the window ends up not moving at all.
  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (event.button !== 0 || (!isTauri && !isCefInGame)) return;

    if (isCefInGame && !event.shiftKey) return;

    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();

    try {
      if (isCefInGame) {
        await getCurrentWebviewWindow().startDragging();
      } else {
        await invoke("start_shift_drag");
      }
    } catch (error) {
      console.warn("[StatusEffects] Failed to start Shift-drag", error);
    }
  };

  const isPositive = polarity === "positive";
  const capacity = layout.maxColumns * layout.maxRows;
  const shown = effects
    .filter((effect) => Boolean(effect.Pos) === isPositive)
    .slice(0, capacity);

  // In game the window is always its full extent, however few icons are in it.
  //
  // The surface is a native frame, so sizing it to the icons meant resizing it
  // every time an effect landed or ran out — and each of those is a round trip
  // through CEF that repaints the page at a new resolution and re-clamps the
  // frame against the screen edge as it grows. That is what made this window
  // blink and walk away from where it was put, which is also why it sits still
  // while its bounds are being shown: that is the one state whose size never
  // changes.
  //
  // The cells no icon reaches cost nothing. The bridge hit-tests the published
  // frame per pixel, so a fully transparent cell passes the click through to
  // whatever is behind it exactly as if the window ended at the last icon. The
  // legacy overlay has no such test — its window is an OS window that takes the
  // mouse across its whole rectangle — so there the window is still cut down to
  // the cells the icons reach, and is drawn at its full extent only while it is
  // being placed.
  const extent =
    isCefInGame || layout.showBounds
      ? { columns: layout.maxColumns, rows: layout.maxRows }
      : occupiedExtent(layout, shown.length);
  const base = gridSize(extent.columns, extent.rows);
  // The window is a native frame sized exactly to its content, so every change
  // to that content has to resize it too — BTUIWindow does that whenever these
  // change.
  const contentSize = {
    Width: Math.round(base.Width * layout.scale),
    Height: Math.round(base.Height * layout.scale),
  };
  // Sized to the icons, the window is often a single cell — far too small to
  // draw its own menu in, and this is a native window with overflow hidden, so
  // anything past its edges is simply cut off. It therefore grows to hold the
  // menu while one is open, which is also the one moment the player does want
  // these pixels taking the mouse.
  const windowSize = menuOpen
    ? {
        Width: Math.max(contentSize.Width, MENU_WIDTH),
        Height: Math.max(contentSize.Height, MENU_HEIGHT),
      }
    : contentSize;

  // A one-icon-wide window is smaller than the menu wants to be, so the menu
  // comes down to it rather than being drawn where it cannot be seen.
  const menuSize = {
    Width: Math.min(MENU_WIDTH, windowSize.Width),
    Height: Math.min(MENU_HEIGHT, windowSize.Height),
    FontSize: Math.max(
      7,
      Math.min(12, Math.min(MENU_HEIGHT, windowSize.Height) - 6),
    ),
  };

  // What survives the polarity filter and reaches the grid. Logged on change
  // rather than on render, which ticks every half second for the countdowns.
  useEffect(() => {
    seLog(polarity, "RENDERING", {
      held: effects.length,
      shownInThisWindow: shown.length,
      names: shown.map((effect) => effect.Name),
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [effects.length, shown.length, polarity]);

  return (
    <BTUIWindow
      width={windowSize.Width}
      height={windowSize.Height}
      type={windowType}
      settingsLink={EFFECTS_SETTINGS_LINK}
      // Every corner control BTUIWindow offers lands on top of an icon here:
      // the grid starts at 0,0, where a framed window would have had 8px of
      // border for them to sit in. The drag handle turned the first icon into
      // a move cursor and the close button would have closed the window on a
      // click meant for the last icon of the top row. Shift-drag moves this
      // window instead, which is a hit area of its own rather than a corner.
      showDragHandle={false}
      showDefaultCloseButton={false}
      showResizeHandle={false}
      containerClassName="bg-transparent"
    >
      <div
        className="relative h-full w-full"
        onClick={() => menuOpen && setMenuOpen(false)}
      >
        {/* Nothing is drawn but the icons themselves — no frame, no empty slots.
          The window is laid out at its natural size and then scaled as a whole,
          so every icon and gap in it grows or shrinks together. */}
        <div
          data-btui-shift-drag-surface
          className="select-none text-white"
          style={{
            width: `${base.Width}px`,
            height: `${base.Height}px`,
            transform: `scale(${layout.scale})`,
            transformOrigin: "top left",
            // Only while the player is placing the window: there is nothing to
            // aim by when it is empty and drawn as nothing at all.
            background: layout.showBounds ? "rgba(0, 0, 0, 0.3)" : undefined,
          }}
          onMouseDownCapture={startShiftDrag}
        >
          {/* Every icon is placed in a named cell rather than dropped into the
            grid's own flow, which only ever fills from the top left: which
            corner these fill from is the player's to choose. Vertical fills a
            column before starting the next one; horizontal fills a row across
            before wrapping. */}
          <div
            className="grid"
            style={{
              gridTemplateColumns: `repeat(${extent.columns}, ${CELL}px)`,
              gridTemplateRows: `repeat(${extent.rows}, ${CELL}px)`,
              gap: `${CELL_GAP}px`,
            }}
          >
            {shown.map((effect, index) => {
              const cell = effectCell(layout, extent, index);
              return (
                <div
                  key={effect.Id}
                  style={{ gridColumn: cell.column, gridRow: cell.row }}
                  onContextMenu={(event) => onEffectContextMenu(event, effect)}
                >
                  <EffectIcon
                    effect={effect}
                    seconds={secondsRemaining(effect, now)}
                    iconVersion={iconVersion}
                  />
                </div>
              );
            })}
          </div>
        </div>

        {/* Drawn outside the scaled grid so it stays readable however small the
          icons are made, and clamped to the window: this is a native window
          with overflow hidden, so anything past its edges is simply cut off. */}
        {menuOpen && (
          <div
            className="absolute left-0 top-0 z-30 overflow-hidden text-left"
            style={{
              width: `${menuSize.Width}px`,
              height: `${menuSize.Height}px`,
              background: "rgba(10,10,10,0.96)",
              border: "1px solid rgba(76,72,68,0.72)",
              boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
            }}
            onContextMenu={(event) => event.preventDefault()}
          >
            <button
              type="button"
              className="block h-full w-full truncate whitespace-nowrap px-2 text-left text-neutral-100 transition-colors hover:bg-[#4a4540]/20 hover:text-white"
              style={{ fontSize: `${menuSize.FontSize}px` }}
              onClick={openEffectSettings}
            >
              Settings
            </button>
          </div>
        )}
      </div>
    </BTUIWindow>
  );
}
