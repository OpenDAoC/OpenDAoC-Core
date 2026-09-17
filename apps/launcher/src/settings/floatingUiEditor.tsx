import type { CSSProperties } from "react";

import { invoke } from "../runtime";
import { isCefInGame, isTauri } from "../http/http";
import type { Config } from "../models/config";
import { requestCefWindow } from "../btui/runtime/cefWindowRequest";
import {
  clampFloatingUiFontSize,
  DEFAULT_FLOATING_UI_APPEARANCE,
  getDefaultFloatingUiPosition,
  readFloatingUiPosition,
  writeFloatingUiPosition,
  FLOATING_UI_APPEARANCE_OPTIONS,
  FLOATING_UI_FONT_FAMILIES,
  getFloatingUiFontFamilyCss,
  MAX_FLOATING_UI_STAGGER_MS,
  MIN_FLOATING_UI_STAGGER_MS,
  normalizeFloatingUiAppearanceMap,
  normalizeFloatingUiFontColor,
  readFloatingUiMultiLane,
  readFloatingUiRandomOffset,
  readFloatingUiStaggerMs,
  supportsFloatingUiCrit,
  writeFloatingUiAppearanceSettings,
  writeFloatingUiEnabled,
  writeFloatingUiMultiLane,
  writeFloatingUiRandomOffset,
  writeFloatingUiStaggerMs,
  type FloatingUiAppearanceKey,
} from "../btui/floating-ui/settings";
import {
  SettingsButton,
  SettingsColorInput,
  SettingsNumberInput,
  SettingsSectionLabel,
  SettingsSelect,
  SettingsText,
  SettingToggle,
} from "./skin";
import type { SettingsConfigChange } from "./panels";

/**
 * One row per event type, nine controls wide, in a window 900px across. Each
 * column is only as wide as its control needs — two digits for a font size, a
 * swatch for a colour, a font name in full — and the last one takes up whatever
 * slack is left, so the row packs to the left rather than spreading out.
 */
const ROW_COLUMNS =
  "104px 34px 38px 36px 168px 34px 64px 38px 36px minmax(0,1fr)";
const ROW_MIN_WIDTH = "584px";

const rowStyle: CSSProperties = {
  display: "grid",
  gridTemplateColumns: ROW_COLUMNS,
  minWidth: ROW_MIN_WIDTH,
};

/**
 * `Crit` heads both of the columns after it: the colour and the size a critical
 * hit is drawn at, which sit side by side so the pair reads as one setting.
 */
const COLUMN_HEADINGS: { label: string; span?: number }[] = [
  { label: "Event type" },
  { label: "On" },
  { label: "Color" },
  { label: "Size" },
  { label: "Font" },
  { label: "Bold" },
  { label: "Move" },
  { label: "Crit", span: 2 },
];

const FONT_OPTIONS = FLOATING_UI_FONT_FAMILIES.map((family) => ({
  label: family.label,
  value: family.value,
  fontFamily: getFloatingUiFontFamilyCss(family.value),
}));

const MOVEMENT_OPTIONS = [
  { label: "Up", value: "up" },
  { label: "Down", value: "down" },
];

/** Two digits, which is what the fields are sized for. */
const MIN_FONT_SIZE = 0;
const MAX_FONT_SIZE = 48;

export function FloatingUiEditor({
  config,
  onConfigChange,
}: {
  config: Config;
  onConfigChange: SettingsConfigChange;
}) {
  const appearance = normalizeFloatingUiAppearanceMap(
    config.uiOptions?.floatingUiAppearance,
  );
  const staggerMs =
    config.uiOptions?.floatingUiStaggerMs ?? readFloatingUiStaggerMs();
  const multiLane =
    config.uiOptions?.floatingUiMultiLane ?? readFloatingUiMultiLane();
  const randomOffset =
    config.uiOptions?.floatingUiRandomOffset ?? readFloatingUiRandomOffset();
  const enabled = Boolean(config.uiOptions?.floatingUiEnabled);

  // "Mixed" while the event types disagree, which choosing a font resolves.
  const commonFont = (() => {
    const fonts = FLOATING_UI_APPEARANCE_OPTIONS.map(
      (option) => appearance[option.key].fontFamily,
    );
    return fonts.every((font) => font === fonts[0]) ? fonts[0] : "";
  })();

  // Every control here writes as it is changed. The appearance also goes to the
  // shared store, which is what the floating UI window itself reads, so a change
  // shows over the game without waiting for the next login.
  const writeAppearance = (next: typeof appearance) => {
    writeFloatingUiAppearanceSettings(next);
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, floatingUiAppearance: next },
    });
  };

  const setAppearance = (
    key: FloatingUiAppearanceKey,
    values: {
      enabled?: boolean;
      fontColor?: string;
      critColor?: string;
      fontSize?: number;
      critFontSize?: number;
      fontFamily?: string;
      direction?: "up" | "down";
      bold?: boolean;
    },
  ) => {
    const current = appearance[key];
    writeAppearance({
      ...appearance,
      [key]: {
        enabled: values.enabled ?? current.enabled,
        fontColor:
          normalizeFloatingUiFontColor(values.fontColor ?? current.fontColor) ||
          current.fontColor,
        critColor:
          normalizeFloatingUiFontColor(values.critColor ?? current.critColor) ||
          current.critColor,
        fontSize: clampFloatingUiFontSize(values.fontSize ?? current.fontSize),
        critFontSize: clampFloatingUiFontSize(
          values.critFontSize ?? current.critFontSize,
        ),
        fontFamily: values.fontFamily ?? current.fontFamily,
        direction: values.direction ?? current.direction,
        bold: values.bold ?? current.bold,
      },
    });
  };

  const setAllFonts = (fontFamily: string) => {
    writeAppearance(
      FLOATING_UI_APPEARANCE_OPTIONS.reduce(
        (result, option) => {
          result[option.key] = { ...appearance[option.key], fontFamily };
          return result;
        },
        { ...appearance },
      ),
    );
  };

  const setStaggerMs = (value: number) => {
    const clamped = writeFloatingUiStaggerMs(value);
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, floatingUiStaggerMs: clamped },
    });
  };

  const setMultiLane = (value: boolean) => {
    writeFloatingUiMultiLane(value);
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, floatingUiMultiLane: value },
    });
  };

  const setRandomOffset = (value: boolean) => {
    writeFloatingUiRandomOffset(value);
    onConfigChange({
      ...config,
      uiOptions: { ...config.uiOptions, floatingUiRandomOffset: value },
    });
  };

  const resetAppearance = async () => {
    const next = normalizeFloatingUiAppearanceMap(
      DEFAULT_FLOATING_UI_APPEARANCE,
    );
    writeFloatingUiAppearanceSettings(next);
    writeFloatingUiEnabled(enabled);
    // Publishing the default sends the floating text back to the centre of the
    // screen, rather than leaving it wherever it was dragged until the next
    // login clears it.
    writeFloatingUiPosition(getDefaultFloatingUiPosition());
    onConfigChange({
      ...config,
      uiOptions: {
        ...config.uiOptions,
        floatingUiAppearance: next,
        floatingUiEnabled: enabled,
        floatingUiPosition: undefined,
      },
    });

    if (!isTauri && !isCefInGame) return;
    try {
      await invoke("reset_floating_ui_position");
    } catch (error) {
      console.warn(
        "[Settings] Failed to reset the floating UI position",
        error,
      );
    }
  };

  // The position is chosen by dragging a stand-in the size of the floating text
  // around, since the text itself is click-through and cannot be dragged.
  //
  // In game that stand-in is a surface, opened where the text currently is, and
  // the game screen is what it is dragged across. On the desktop the launcher
  // opens a window of its own rather than going through the ordinary window
  // path, which turns into an in-game surface whenever the game is running.
  const openPositionEditor = () => {
    if (isCefInGame) {
      requestCefWindow({
        key: "floatinguipositioneditor",
        position: readFloatingUiPosition(),
      });
      return;
    }

    void invoke("open_floating_ui_position_editor").catch((error) =>
      console.warn("[Settings] Failed to open the position editor", error),
    );
  };

  return (
    <div className="floating-ui-settings">
      <SettingsSectionLabel>Appearance</SettingsSectionLabel>
      <div className="settings-action-row flex flex-wrap items-center gap-2 px-1 py-[6px]">
        <SettingsButton onClick={openPositionEditor}>
          Change Position
        </SettingsButton>
        <SettingsButton onClick={() => void resetAppearance()}>
          Reset to Default
        </SettingsButton>
      </div>
      <SettingsText tone="muted">
        Adjust each event type independently. Changes are saved automatically.
      </SettingsText>

      <div className="grid grid-cols-4 gap-3 px-1 py-[8px]">
        <label className="min-w-0">
          <div className="mb-1 text-[11px] uppercase tracking-[0.08em] text-neutral-400">
            Font (all events)
          </div>
          <SettingsSelect
            value={commonFont || "Mixed"}
            options={FONT_OPTIONS}
            onChange={setAllFonts}
            ariaLabel="Font for all event types"
          />
        </label>
        <label className="min-w-0">
          <div className="mb-1 text-[11px] uppercase tracking-[0.08em] text-neutral-400">
            Message stagger (ms)
          </div>
          <SettingsNumberInput
            value={staggerMs}
            min={MIN_FLOATING_UI_STAGGER_MS}
            max={MAX_FLOATING_UI_STAGGER_MS}
            step={50}
            ariaLabel="Message stagger in milliseconds"
            onChange={setStaggerMs}
          />
        </label>
        <label className="min-w-0">
          <div className="mb-1 text-[11px] uppercase tracking-[0.08em] text-neutral-400">
            Spread across 3 lanes
          </div>
          <SettingToggle
            checked={multiLane}
            ariaLabel="Spread messages across three lanes"
            onChange={setMultiLane}
          />
        </label>
        <label className="min-w-0">
          <div className="mb-1 text-[11px] uppercase tracking-[0.08em] text-neutral-400">
            Random X offset
          </div>
          <SettingToggle
            checked={randomOffset}
            ariaLabel="Nudge each message a random distance sideways"
            onChange={setRandomOffset}
          />
        </label>
      </div>

      <div className="w-full overflow-x-auto px-1">
        <div
          className="gap-x-2 pb-1 text-[10px] uppercase tracking-normal text-neutral-400"
          style={rowStyle}
        >
          {COLUMN_HEADINGS.map((heading) => (
            <span
              key={heading.label}
              className="truncate"
              style={
                heading.span
                  ? { gridColumn: `span ${heading.span}` }
                  : undefined
              }
            >
              {heading.label}
            </span>
          ))}
        </div>
        {FLOATING_UI_APPEARANCE_OPTIONS.map((option) => {
          const values = appearance[option.key];
          return (
            <div
              key={option.key}
              className="items-center gap-x-2 border-t border-white/10 py-[5px]"
              style={rowStyle}
            >
              <span className="truncate text-[13px] text-neutral-200">
                {option.label}
              </span>
              <SettingToggle
                checked={values.enabled}
                ariaLabel={`${option.label} enabled`}
                onChange={(next) =>
                  setAppearance(option.key, { enabled: next })
                }
              />
              <SettingsColorInput
                value={values.fontColor}
                ariaLabel={`${option.label} font color`}
                onChange={(fontColor) =>
                  setAppearance(option.key, { fontColor })
                }
              />
              <SettingsNumberInput
                value={values.fontSize}
                min={MIN_FONT_SIZE}
                max={MAX_FONT_SIZE}
                ariaLabel={`${option.label} font size`}
                onChange={(fontSize) => setAppearance(option.key, { fontSize })}
              />
              <SettingsSelect
                value={values.fontFamily}
                options={FONT_OPTIONS}
                ariaLabel={`${option.label} font family`}
                onChange={(fontFamily) =>
                  setAppearance(option.key, { fontFamily })
                }
              />
              <SettingToggle
                checked={values.bold}
                ariaLabel={`${option.label} bold`}
                onChange={(bold) => setAppearance(option.key, { bold })}
              />
              <SettingsSelect
                value={values.direction}
                options={MOVEMENT_OPTIONS}
                ariaLabel={`${option.label} movement`}
                onChange={(direction) =>
                  setAppearance(option.key, {
                    direction: direction === "down" ? "down" : "up",
                  })
                }
              />
              {supportsFloatingUiCrit(option.key) ? (
                <>
                  <SettingsColorInput
                    value={values.critColor}
                    ariaLabel={`${option.label} critical hit color`}
                    onChange={(critColor) =>
                      setAppearance(option.key, { critColor })
                    }
                  />
                  <SettingsNumberInput
                    value={values.critFontSize}
                    min={MIN_FONT_SIZE}
                    max={MAX_FONT_SIZE}
                    ariaLabel={`${option.label} critical hit font size`}
                    onChange={(critFontSize) =>
                      setAppearance(option.key, { critFontSize })
                    }
                  />
                </>
              ) : (
                <>
                  <span />
                  <span />
                </>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}
