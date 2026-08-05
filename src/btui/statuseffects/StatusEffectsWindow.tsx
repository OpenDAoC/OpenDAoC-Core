import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type MouseEvent,
} from "react";

import { invoke } from "@tauri-apps/api/core";

import iconData from "../../data/icon_data.json";
import { isTauri } from "../../http/http";
import { openWindow } from "../../websockets/handlers/OpenWindowHandler";
import {
  lookupIconSprite,
  lookupIconSpriteByName,
  type IconSprite,
} from "../../iconsCsv";
import {
  BORDER_COLOR,
  iconBgCss,
  WindowType,
  type IconVersion,
} from "../../util";
import { canCancelStatusEffect } from "../api/statusEffects";
import BTUIWindow from "../components/BTUIWindow";
import OverlayTooltip from "../components/OverlayTooltip";
import {
  HIT_AREA_ATTRIBUTE,
  useClickThroughHitAreas,
} from "../hooks/useClickThroughHitAreas";
import { useIconVersion } from "../hooks/useIconVersion";
import { lookupEffectInfo } from "./effectInfo";
import { useEffectsLayout, type StatusEffectsLayout } from "./effectsLayout";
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

// The right-click menu, which holds one item.
const MENU_WIDTH = 120;
const MENU_HEIGHT = 26;

// Laid over the sprite as a background layer of its own, which is why it is a
// gradient rather than a colour: a flat colour can only be the last layer.
const IMMUNITY_TINT =
  "linear-gradient(rgba(176, 36, 36, 0.45), rgba(176, 36, 36, 0.45))";

// The grid at its natural size, before the window's scale is applied to it.
const gridSize = (layout: StatusEffectsLayout) => ({
  Width: layout.maxColumns * CELL + (layout.maxColumns - 1) * CELL_GAP,
  Height: layout.maxRows * CELL + (layout.maxRows - 1) * CELL_GAP,
});

type SpellIconEntry = { iconLocation: number; borderId: number };

// The server sends a spell id; the sprite sheet is addressed by icon location.
const SPELL_ICONS = new Map<number, SpellIconEntry>(
  (
    iconData as Array<{
      spellId?: number;
      iconLocation?: number;
      borderId?: number;
      type?: string;
    }>
  )
    .filter(
      (entry) =>
        entry.type === undefined &&
        typeof entry.spellId === "number" &&
        typeof entry.iconLocation === "number",
    )
    .map((entry) => [
      entry.spellId as number,
      {
        iconLocation: entry.iconLocation as number,
        borderId: entry.borderId ?? -1,
      },
    ]),
);

// Under a minute reads as a plain second count, the way the game's own effect
// bar does. Longer than that it is whole minutes, rounded down: a minute that
// has not finished has not passed, so 19m59s reads as 19m and never as 20m.
const countdownLabel = (seconds: number) =>
  seconds >= 60 ? `${Math.floor(seconds / 60)}m` : `${seconds}`;

// icon_data is keyed by spell id, so it answers only about a spell and only
// about the spell's own id. The `icon` the server sends is no substitute: for
// most spells it is the spell id repeated, and where it is not it belongs to a
// different spell entirely.
const spellSprite = (
  spellId: number,
  version: IconVersion,
): IconSprite | null => {
  const entry = SPELL_ICONS.get(spellId);
  if (!entry) return null;
  const background = iconBgCss(entry.iconLocation, CELL, version);
  return background ? { background, borderId: entry.borderId } : null;
};

// Last resort: read the value as an icon location, so an effect that no table
// answers for draws something rather than a hole.
const rawSprite = (icon: number, version: IconVersion) => ({
  background: iconBgCss(icon, CELL, version) ?? undefined,
  borderId: -1,
});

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

  const spell = info?.kind === "spell" ? info.spell : undefined;

  // An effect the client's table names is settled there, over anything the
  // spell table would have said. The name is the one key that crosses between
  // the two id spaces intact — Boreal Guard arrives carrying icon 15238, a
  // ClientEffect id no table here holds, and the row named "Boreal Guard" is
  // the only thing that knows its sprite — and where the two disagree about a
  // named effect the client is the one to believe: it puts Grapple on the skill
  // sheet and Throw Weapon on a style sheet, both of which icon_data files under
  // spells.
  //
  // Border included. A borderId is the tier colour drawn around one particular
  // sprite, so it belongs to whichever table that sprite came from; pairing a
  // border with artwork the other table chose is how a line ends up tiered in an
  // order neither of them meant.
  const named = lookupIconSpriteByName(effect.Name, CELL, iconVersion);

  // Failing a name, a spell that answered to the effect's own name keeps the
  // icon its own table gives it. A spell that merely shares a tooltip id has not
  // earned that: an effect the spell table has never heard of lands on one
  // anyway — Rested arrives as tip 520 and spell 520 is an unrelated
  // Disintegrating Cloud — and its own artwork is elsewhere.
  //
  // Elsewhere means `Icon` read as a row id in the client's table, whose
  // baseIconId is the sprite wherever it lands: an item sheet for Rested and for
  // a poison charge, the skill sheet for Stealth. A guessed spell is still
  // better than nothing, so it gets the rung below that.
  const sprite =
    named ??
    (info?.matchedByName && spell
      ? spellSprite(spell.spellId, iconVersion)
      : null) ??
    lookupIconSprite(effect.Icon, CELL, iconVersion) ??
    (spell ? spellSprite(spell.spellId, iconVersion) : null) ??
    rawSprite(effect.Icon, iconVersion);

  // An immunity timer or a disabled effect is not something running on the
  // player, it is something they are protected from — so the artwork is washed
  // red rather than drawn as a live effect. Composed into the one background so
  // the tint animates with the sprite when the icon is about to run out.
  const background = effect.Imm
    ? [IMMUNITY_TINT, sprite.background].filter(Boolean).join(", ")
    : sprite.background;
  const borderColor = BORDER_COLOR[sprite.borderId];

  const title = [
    effect.Name,
    seconds != null && seconds > 0 ? `${seconds}s` : null,
    effect.Imm ? "protected from" : null,
  ]
    .filter(Boolean)
    .join(" — ");

  const icon = (
    <div
      // Native hover text only where there is nothing better to show; two
      // tooltips for one icon would just fight each other.
      title={info ? undefined : title}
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
      {seconds != null && seconds > 0 && (
        <span className="btui-effect-timer absolute bottom-0 right-0 px-[1px] text-[11px] font-bold leading-[12px] text-white">
          {countdownLabel(seconds)}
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
  // The window is transparent apart from the icons, so only the icons take the
  // mouse — everything around them belongs to the game.
  const gridRef = useRef<HTMLDivElement>(null);
  useClickThroughHitAreas(gridRef);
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

  // Shift-right-click cancels an effect; a plain right-click opens this
  // window's own menu instead. A shift-right-click on something the player
  // can't cancel is left to fall through to the same menu rather than doing
  // nothing at all.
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

    setMenuOpen(true);
  };

  const openEffectSettings = () => {
    setMenuOpen(false);
    void openWindow({ WindowName: "InGameSettings" }, { category: "effects" });
  };

  // Holding Shift is what makes the window solid enough to grab — the native
  // side stops treating it as click-through — so it is also how it is moved.
  //
  // The physical key is checked natively rather than read off the event: BTUI
  // overlays leave keyboard focus with DAoC, which is exactly what makes
  // `event.shiftKey` unreliable here. Kept away from BTUIWindow's own Shift
  // handler, since two drags off one press re-enter the modal move loop and
  // the window ends up not moving at all.
  const startShiftDrag = async (event: MouseEvent<HTMLDivElement>) => {
    if (!isTauri || event.button !== 0) return;

    event.stopPropagation();
    event.nativeEvent.stopImmediatePropagation();

    try {
      await invoke("start_shift_drag");
    } catch (error) {
      console.warn("[StatusEffects] Failed to start Shift-drag", error);
    }
  };

  const isPositive = polarity === "positive";
  const capacity = layout.maxColumns * layout.maxRows;
  const base = gridSize(layout);
  // The window is a native frame sized exactly to its content, so every layout
  // change has to resize it too — BTUIWindow does that whenever these change.
  const windowSize = {
    Width: Math.round(base.Width * layout.scale),
    Height: Math.round(base.Height * layout.scale),
  };
  const shown = effects
    .filter((effect) => Boolean(effect.Pos) === isPositive)
    .slice(0, capacity);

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
      type={
        isPositive ? WindowType.PositiveEffects : WindowType.NegativeEffects
      }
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
          <div
            ref={gridRef}
            className="grid"
            style={{
              gridTemplateColumns: `repeat(${layout.maxColumns}, ${CELL}px)`,
              gridTemplateRows: `repeat(${layout.maxRows}, ${CELL}px)`,
              // Vertical fills a column top to bottom before starting the next
              // one; horizontal fills a row across before wrapping.
              gridAutoFlow:
                layout.orientation === "vertical" ? "column" : "row",
              gap: `${CELL_GAP}px`,
            }}
          >
            {shown.map((effect) => (
              <div
                key={effect.Id}
                {...{ [HIT_AREA_ATTRIBUTE]: "" }}
                onContextMenu={(event) => onEffectContextMenu(event, effect)}
              >
                <EffectIcon
                  effect={effect}
                  seconds={secondsRemaining(effect, now)}
                  iconVersion={iconVersion}
                />
              </div>
            ))}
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
