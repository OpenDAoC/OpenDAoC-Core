import type { CSSProperties, ReactNode } from "react";

import {
  BTEmptyState,
  BTSectionLabel,
  BTText,
  BTTextButton,
} from "../design-system";
import DAoCCheckbox from "../components/DAoCCheckbox";
import { SettingsColorField } from "../../settings/colorField";
import { SettingsSelectField } from "../../settings/selectField";
import type {
  SettingsColorInputProps,
  SettingsTextInputProps,
  SettingsNumberInputProps,
  SettingsSelectProps,
  SettingRowProps,
  SettingSliderProps,
  SettingToggleProps,
  SettingsButtonProps,
  SettingsSkin,
  SettingsTextProps,
  SettingsToggleGridProps,
} from "../../settings/skin";

/** The nine-slice DAoC look the in-game settings window wears. */

function Row({ title, description, control, divider = true }: SettingRowProps) {
  return (
    <div
      className={`flex items-center justify-between gap-4 px-1 py-[14px] ${
        divider ? "bt-border-b last:border-b-0" : ""
      }`}
    >
      <div className="min-w-0">
        <BTText as="div" size="text-sm" bold>
          {title}
        </BTText>
        {description && (
          <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
            {description}
          </BTText>
        )}
      </div>
      <div className="shrink-0">{control}</div>
    </div>
  );
}

function Toggle({
  checked,
  disabled,
  ariaLabel,
  onChange,
}: SettingToggleProps) {
  return (
    <DAoCCheckbox checked={checked} disabled={disabled} onToggled={onChange}>
      <span aria-label={ariaLabel} />
    </DAoCCheckbox>
  );
}

function Slider({
  title,
  valueLabel,
  description,
  min,
  max,
  step,
  value,
  minLabel,
  maxLabel,
  onChange,
  onCommit,
}: SettingSliderProps) {
  return (
    <div className="px-1 py-[14px]">
      <div className="flex items-center justify-between">
        <BTText as="div" size="text-sm" bold>
          {title}
        </BTText>
        <div className="ysabeauBold text-[15px] text-btgold">{valueLabel}</div>
      </div>
      {description && (
        <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
          {description}
        </BTText>
      )}
      <input
        type="range"
        className="mt-3 w-full accent-[#c7a452]"
        min={min}
        max={max}
        step={step}
        value={value}
        onChange={(event) => onChange(Number(event.target.value))}
        onPointerUp={(event) => onCommit?.(Number(event.currentTarget.value))}
        onKeyUp={(event) => onCommit?.(Number(event.currentTarget.value))}
      />
      <div className="mt-1 flex justify-between text-[13px] text-neutral-400">
        <span>{minLabel}</span>
        <span>{maxLabel}</span>
      </div>
    </div>
  );
}

function SectionLabel({ children }: { children: ReactNode }) {
  return (
    <BTSectionLabel className="mb-1 mt-5 px-1 text-base text-btgold first:mt-0">
      {children}
    </BTSectionLabel>
  );
}

function SubSectionLabel({
  title,
  description,
}: {
  title: string;
  description?: ReactNode;
}) {
  return (
    <div className="px-1 pb-[2px] pt-[14px]">
      <BTText as="div" size="text-sm" bold>
        {title}
      </BTText>
      {description && (
        <BTText as="div" size="text-sm" tone="muted" className="mt-[3px]">
          {description}
        </BTText>
      )}
    </div>
  );
}

function ToggleGrid({ items, isEnabled, onToggled }: SettingsToggleGridProps) {
  return (
    <div className="grid grid-cols-3 gap-x-4 gap-y-[6px] px-1 py-[10px]">
      {items.map((item) => (
        <DAoCCheckbox
          key={item.id}
          checked={isEnabled(item)}
          onToggled={(next) => onToggled(item, next)}
        >
          <BTText as="span" size="text-sm">
            {item.label}
          </BTText>
        </DAoCCheckbox>
      ))}
    </div>
  );
}

function Text({ children, tone, bold, className }: SettingsTextProps) {
  return (
    <BTText
      as="div"
      size="text-sm"
      bold={bold}
      tone={tone === "default" ? undefined : tone}
      className={`px-1 py-[6px] ${className ?? ""}`}
    >
      {children}
    </BTText>
  );
}

function Button({
  children,
  onClick,
  disabled,
  fullWidth,
  className,
}: SettingsButtonProps) {
  return (
    <div className="px-1 py-[14px]">
      <BTTextButton
        fullWidth={fullWidth}
        disabled={disabled}
        onClick={onClick}
        className={className}
      >
        {children}
      </BTTextButton>
    </div>
  );
}

function EmptyState({ children }: { children: ReactNode }) {
  return <BTEmptyState className="px-1 py-[14px]">{children}</BTEmptyState>;
}

const FIELD_CLASS =
  "h-[24px] w-full min-w-0 rounded-none border border-neutral-700/90 bg-black/80 px-[5px] text-[13px] text-neutral-200 outline-none focus:border-neutral-500";

function Select(props: SettingsSelectProps) {
  return (
    <SettingsSelectField
      {...props}
      triggerClassName={`${FIELD_CLASS} flex items-center justify-between gap-1 text-left`}
      listClassName="overflow-y-auto border border-neutral-600/80 bg-black p-[2px] shadow-[0_12px_24px_rgba(0,0,0,0.6)]"
      optionClassName="block w-full px-[6px] py-[4px] text-left text-[13px] leading-tight hover:bg-neutral-900"
      selectedOptionClassName="block w-full bg-neutral-800 px-[6px] py-[4px] text-left text-[13px] leading-tight"
    />
  );
}

function NumberInput({
  value,
  min,
  max,
  step = 1,
  ariaLabel,
  onChange,
  className,
}: SettingsNumberInputProps) {
  return (
    <input
      type="number"
      className={`${FIELD_CLASS} ${className ?? ""}`}
      min={min}
      max={max}
      step={step}
      value={value}
      aria-label={ariaLabel}
      onChange={(event) => onChange(Number(event.target.value))}
    />
  );
}

function TextInput({
  value,
  ariaLabel,
  placeholder,
  onChange,
  className,
}: SettingsTextInputProps) {
  return (
    <input
      type="text"
      spellCheck={false}
      className={`${FIELD_CLASS} my-[4px] ${className ?? ""}`}
      value={value}
      placeholder={placeholder}
      aria-label={ariaLabel}
      onChange={(event) => onChange(event.target.value)}
    />
  );
}

function ColorInput({
  value,
  ariaLabel,
  onChange,
  className,
}: SettingsColorInputProps) {
  return (
    <SettingsColorField
      value={value}
      ariaLabel={ariaLabel}
      onChange={onChange}
      className={`shrink-0 ${className ?? ""}`}
      swatchClassName="h-[24px] w-[30px] cursor-pointer rounded-none border border-neutral-700/90"
      popupClassName="overflow-y-auto border border-neutral-600/80 bg-black p-[6px] shadow-[0_12px_24px_rgba(0,0,0,0.6)]"
      hexInputClassName={FIELD_CLASS}
    />
  );
}

export const BTUI_SETTINGS_SKIN: SettingsSkin = {
  Row,
  Toggle,
  Slider,
  SectionLabel,
  SubSectionLabel,
  ToggleGrid,
  Text,
  Button,
  EmptyState,
  Select,
  NumberInput,
  ColorInput,
  TextInput,
};

export const NINE_SLICE_FRAME_STYLE = {
  "--nine-slice-border": "9px",
} as CSSProperties;
