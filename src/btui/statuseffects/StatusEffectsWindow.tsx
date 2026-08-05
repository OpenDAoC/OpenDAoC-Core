import { useEffect, useMemo, type CSSProperties, type MouseEvent } from "react";

import iconData from "../../data/icon_data.json";
import { lookupIconSprite, lookupItemIconSprite } from "../../iconsCsv";
import {
  BORDER_COLOR,
  iconBgCss,
  WindowType,
  type IconVersion,
} from "../../util";
import { canCancelStatusEffect } from "../api/statusEffects";
import BTUIWindow from "../components/BTUIWindow";
import OverlayTooltip from "../components/OverlayTooltip";
import { useIconVersion } from "../hooks/useIconVersion";
import { lookupEffectInfo } from "./effectInfo";
import { seLog } from "./log";
import {
  secondsRemaining,
  useStatusEffects,
  type TrackedStatusEffect,
} from "./useStatusEffects";
import "../shared.css";

const ROWS = 3;
const COLUMNS = 12;
const CELL = 32;
const CELL_GAP = 2;
const FRAME_BORDER = 8;

const CAPACITY = ROWS * COLUMNS;

export const STATUS_EFFECTS_WINDOW_SIZE = {
  Width: FRAME_BORDER * 2 + COLUMNS * CELL + (COLUMNS - 1) * CELL_GAP,
  Height: FRAME_BORDER * 2 + ROWS * CELL + (ROWS - 1) * CELL_GAP,
};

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
// bar does; anything longer rounds up to whole minutes.
const countdownLabel = (seconds: number) =>
  seconds >= 60 ? `${Math.ceil(seconds / 60)}m` : `${seconds}`;

// A spell's icon is a spell id, looked up in icon_data the way the rest of the
// UI does it.
const spellSprite = (icon: number, version: IconVersion) => {
  const entry = SPELL_ICONS.get(icon);
  // Fall back to reading the value as an icon location, so an effect whose spell
  // is missing from icon_data.json still draws something rather than a hole.
  const iconLocation = entry?.iconLocation ?? icon;
  return {
    background: iconBgCss(iconLocation, CELL, version) ?? undefined,
    borderId: entry?.borderId ?? -1,
  };
};

function EffectIcon({
  effect,
  seconds,
  iconVersion,
}: {
  effect: TrackedStatusEffect;
  seconds: number | null;
  iconVersion: "old" | "new";
}) {
  // Keyed off the ids rather than the effect, which is a fresh object every time
  // a push re-tracks it — several times a second while anything is counting.
  const info = useMemo(
    () => lookupEffectInfo(effect),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [effect.Tip, effect.Icon, effect.Name],
  );

  // A spell keeps the icon its own table gives it. The client's icon table is
  // only asked whether the icon is really an item — a potion or a charge, drawn
  // from the item sheets, which the spell table has no way of saying.
  //
  // Everything else is not in the spell table to begin with, so there `Icon` is
  // a row id in the client's table and the row's baseIconId is the sprite,
  // wherever it lands: that is what puts Stealth on the skill sheet.
  const sprite =
    (info?.kind === "spell"
      ? lookupItemIconSprite(effect.Icon, CELL, iconVersion)
      : lookupIconSprite(effect.Icon, CELL, iconVersion)) ??
    spellSprite(effect.Icon, iconVersion);

  const background = sprite.background;
  const borderColor = BORDER_COLOR[sprite.borderId];

  const title = [
    effect.Name,
    seconds != null && seconds > 0 ? `${seconds}s` : null,
    effect.Imm ? "protected by" : null,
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
          background,
          boxShadow: borderColor ? `inset 0 0 0 1px ${borderColor}` : undefined,
          // An immunity timer or a disabled effect is drawn dimmed: it marks
          // what the player is protected by, not what is running on them.
          opacity: effect.Imm ? 0.45 : 1,
        } as CSSProperties
      }
    >
      {seconds != null && seconds > 0 && (
        <span className="absolute bottom-0 right-0 px-[1px] text-[10px] font-bold leading-[11px] text-white outlineText">
          {countdownLabel(seconds)}
        </span>
      )}
    </div>
  );

  if (!info) return icon;

  // Placed below the bar: it is twelve icons wide and only three tall, so there
  // is far more room under it than beside it.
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

  // A plain right-click still belongs to the window's own menu, and so does a
  // shift-right-click on anything the player can't cancel — swallowing those
  // would take the menu away with nothing to show for it.
  const onEffectContextMenu = (
    event: MouseEvent<HTMLDivElement>,
    effect: TrackedStatusEffect,
  ) => {
    if (!event.shiftKey || !canCancelStatusEffect(effect)) return;

    event.preventDefault();
    event.stopPropagation();
    void cancelEffect(effect);
  };

  const isPositive = polarity === "positive";
  const shown = effects
    .filter((effect) => Boolean(effect.Pos) === isPositive)
    .slice(0, CAPACITY);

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
      width={STATUS_EFFECTS_WINDOW_SIZE.Width}
      height={STATUS_EFFECTS_WINDOW_SIZE.Height}
      type={
        isPositive ? WindowType.PositiveEffects : WindowType.NegativeEffects
      }
      showResizeHandle={false}
      containerClassName="bg-transparent"
    >
      <div
        className="nine-slice-frame select-none text-white"
        style={
          {
            width: STATUS_EFFECTS_WINDOW_SIZE.Width,
            height: STATUS_EFFECTS_WINDOW_SIZE.Height,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        <div
          className="grid"
          style={{
            gridTemplateColumns: `repeat(${COLUMNS}, ${CELL}px)`,
            gridAutoRows: `${CELL}px`,
            gap: `${CELL_GAP}px`,
          }}
        >
          {Array.from({ length: CAPACITY }, (_, index) => {
            const effect = shown[index];

            return (
              <div
                key={effect?.Id ?? `empty-${index}`}
                className="slot"
                onContextMenu={
                  effect
                    ? (event) => onEffectContextMenu(event, effect)
                    : undefined
                }
              >
                {effect && (
                  <EffectIcon
                    effect={effect}
                    seconds={secondsRemaining(effect, now)}
                    iconVersion={iconVersion}
                  />
                )}
              </div>
            );
          })}
        </div>
      </div>
    </BTUIWindow>
  );
}
