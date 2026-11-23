import type { ReactNode } from "react";

import { SettingsSelectField } from "../settings/selectField";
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
} from "../settings/skin";

/** The launcher card look the launcher's settings window wears. */

function TogglePill({ checked }: { checked: boolean }) {
  return (
    <span className={`settings-toggle ${checked ? "settings-toggle-on" : ""}`}>
      <span className="settings-toggle-knob" />
    </span>
  );
}

function Row({ title, description, control }: SettingRowProps) {
  return (
    <div className="settings-block settings-toggle-row settings-toggle-row-static">
      <span className="settings-toggle-copy">
        <span className="settings-toggle-title">{title}</span>
        {description && (
          <span className="settings-toggle-desc">{description}</span>
        )}
      </span>
      <div className="settings-row-control">{control}</div>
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
    <button
      type="button"
      className="settings-toggle-btn"
      role="switch"
      aria-checked={checked}
      aria-label={ariaLabel}
      disabled={disabled}
      onClick={() => onChange(!checked)}
    >
      <TogglePill checked={checked} />
    </button>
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
    <div className="settings-block settings-slider-field">
      <div className="settings-slider-header">
        <span>{title}</span>
        <span className="settings-slider-value">{valueLabel}</span>
      </div>
      {description && (
        <span className="settings-toggle-desc">{description}</span>
      )}
      <input
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        aria-label={title}
        onChange={(event) => onChange(Number(event.target.value))}
        onPointerUp={(event) => onCommit?.(Number(event.currentTarget.value))}
        onKeyUp={(event) => onCommit?.(Number(event.currentTarget.value))}
      />
      <div className="settings-slider-scale">
        <span className="settings-slider-tick settings-slider-tick-default">
          {minLabel}
        </span>
        <span className="settings-slider-tick">{maxLabel}</span>
      </div>
    </div>
  );
}

function SectionLabel({ children }: { children: ReactNode }) {
  return <div className="settings-section-label">{children}</div>;
}

function SubSectionLabel({
  title,
  description,
}: {
  title: string;
  description?: ReactNode;
}) {
  return (
    <div className="settings-block settings-subsection">
      <span className="settings-toggle-title">{title}</span>
      {description && (
        <span className="settings-toggle-desc">{description}</span>
      )}
    </div>
  );
}

function ToggleGrid({ items, isEnabled, onToggled }: SettingsToggleGridProps) {
  return (
    <div className="settings-block settings-grid">
      {items.map((item) => {
        const checked = isEnabled(item);
        return (
          <button
            key={item.id}
            type="button"
            className="settings-grid-toggle"
            role="switch"
            aria-checked={checked}
            onClick={() => onToggled(item, !checked)}
          >
            <TogglePill checked={checked} />
            <span className="settings-grid-toggle-label">{item.label}</span>
          </button>
        );
      })}
    </div>
  );
}

function Text({
  children,
  tone = "default",
  bold,
  className,
}: SettingsTextProps) {
  return (
    <div
      className={`settings-block settings-text settings-text-${tone}${
        bold ? " settings-text-bold" : ""
      } ${className ?? ""}`}
    >
      {children}
    </div>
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
    <button
      type="button"
      className={`settings-block settings-mini-action-btn${
        fullWidth ? "" : " settings-mini-action-btn-auto"
      } ${className ?? ""}`}
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </button>
  );
}

function EmptyState({ children }: { children: ReactNode }) {
  return <div className="settings-block settings-empty">{children}</div>;
}

function Select(props: SettingsSelectProps) {
  return (
    <SettingsSelectField
      {...props}
      triggerClassName="settings-field settings-field-trigger"
      listClassName="settings-select-list"
      optionClassName="settings-select-option"
      selectedOptionClassName="settings-select-option settings-select-option-selected"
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
      className={`settings-field ${className ?? ""}`}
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
      className={`settings-field ${className ?? ""}`}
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
    <input
      type="color"
      className={`settings-color-field ${className ?? ""}`}
      value={value}
      aria-label={ariaLabel}
      onChange={(event) => onChange(event.target.value)}
    />
  );
}

export const LAUNCHER_SETTINGS_SKIN: SettingsSkin = {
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
