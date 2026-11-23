import {
  createContext,
  useContext,
  type ComponentType,
  type ReactNode,
} from "react";

import type { SettingsSelectProps } from "./selectField";

export type { SettingsSelectOption, SettingsSelectProps } from "./selectField";

/**
 * The launcher's settings window and the in-game settings window offer the same
 * settings and are laid out the same way, but they are drawn in two different
 * visual languages: one is a launcher card, the other a nine-slice DAoC frame.
 *
 * A skin is that visual language expressed as a handful of primitives. The
 * panels under `./panels` are written once against these, so a setting added
 * there shows up in both windows and each keeps its own look.
 */

export interface SettingRowProps {
  title: string;
  description?: ReactNode;
  control: ReactNode;
  /** Whether a row separator is drawn under this row, where the skin has one. */
  divider?: boolean;
}

export interface SettingToggleProps {
  checked: boolean;
  disabled?: boolean;
  /** Describes the toggle where the row title is not next to it. */
  ariaLabel?: string;
  onChange: (next: boolean) => void;
}

export interface SettingSliderProps {
  title: string;
  valueLabel: ReactNode;
  description?: ReactNode;
  min: number;
  max: number;
  step: number;
  value: number;
  minLabel: ReactNode;
  maxLabel: ReactNode;
  onChange: (next: number) => void;
  /** Fired when the drag ends, for changes too expensive to apply per frame. */
  onCommit?: (next: number) => void;
}

export interface SettingsToggleGridItem {
  id: string;
  label: string;
}

export interface SettingsToggleGridProps<
  T extends SettingsToggleGridItem = SettingsToggleGridItem,
> {
  items: readonly T[];
  isEnabled: (item: T) => boolean;
  onToggled: (item: T, next: boolean) => void;
}

export type SettingsTextTone = "default" | "muted" | "danger" | "success";

export interface SettingsTextProps {
  children: ReactNode;
  tone?: SettingsTextTone;
  bold?: boolean;
  className?: string;
}

export interface SettingsButtonProps {
  children: ReactNode;
  onClick: () => void;
  disabled?: boolean;
  fullWidth?: boolean;
  className?: string;
}

export interface SettingsNumberInputProps {
  value: number;
  min: number;
  max: number;
  step?: number;
  ariaLabel: string;
  onChange: (next: number) => void;
  className?: string;
}

export interface SettingsTextInputProps {
  value: string;
  ariaLabel: string;
  placeholder?: string;
  onChange: (next: string) => void;
  className?: string;
}

export interface SettingsColorInputProps {
  value: string;
  ariaLabel: string;
  onChange: (next: string) => void;
  className?: string;
}

export interface SettingsSkin {
  Row: ComponentType<SettingRowProps>;
  Toggle: ComponentType<SettingToggleProps>;
  Slider: ComponentType<SettingSliderProps>;
  SectionLabel: ComponentType<{ children: ReactNode }>;
  SubSectionLabel: ComponentType<{ title: string; description?: ReactNode }>;
  ToggleGrid: ComponentType<SettingsToggleGridProps>;
  Text: ComponentType<SettingsTextProps>;
  Button: ComponentType<SettingsButtonProps>;
  EmptyState: ComponentType<{ children: ReactNode }>;
  Select: ComponentType<SettingsSelectProps>;
  NumberInput: ComponentType<SettingsNumberInputProps>;
  ColorInput: ComponentType<SettingsColorInputProps>;
  TextInput: ComponentType<SettingsTextInputProps>;
}

const SettingsSkinContext = createContext<SettingsSkin | null>(null);

export function SettingsSkinProvider({
  skin,
  children,
}: {
  skin: SettingsSkin;
  children: ReactNode;
}) {
  return (
    <SettingsSkinContext.Provider value={skin}>
      {children}
    </SettingsSkinContext.Provider>
  );
}

export function useSettingsSkin(): SettingsSkin {
  const skin = useContext(SettingsSkinContext);
  if (!skin) {
    throw new Error("Settings panels must be rendered inside a settings skin.");
  }
  return skin;
}

export function SettingRow(props: SettingRowProps) {
  const { Row } = useSettingsSkin();
  return <Row {...props} />;
}

export function SettingToggle(props: SettingToggleProps) {
  const { Toggle } = useSettingsSkin();
  return <Toggle {...props} />;
}

export function SettingSlider(props: SettingSliderProps) {
  const { Slider } = useSettingsSkin();
  return <Slider {...props} />;
}

export function SettingsSectionLabel({ children }: { children: ReactNode }) {
  const { SectionLabel } = useSettingsSkin();
  return <SectionLabel>{children}</SectionLabel>;
}

export function SettingsSubSectionLabel(props: {
  title: string;
  description?: ReactNode;
}) {
  const { SubSectionLabel } = useSettingsSkin();
  return <SubSectionLabel {...props} />;
}

/**
 * Generic at the call site so a caller keeps its own item type, and erased on
 * the way into the skin, which only ever reads `id` and `label` and hands the
 * item straight back to the caller's own callbacks.
 */
export function SettingsToggleGrid<T extends SettingsToggleGridItem>(
  props: SettingsToggleGridProps<T>,
) {
  const { ToggleGrid } = useSettingsSkin();
  return <ToggleGrid {...(props as unknown as SettingsToggleGridProps)} />;
}

export function SettingsText(props: SettingsTextProps) {
  const { Text } = useSettingsSkin();
  return <Text {...props} />;
}

export function SettingsButton(props: SettingsButtonProps) {
  const { Button } = useSettingsSkin();
  return <Button {...props} />;
}

export function SettingsEmptyState({ children }: { children: ReactNode }) {
  const { EmptyState } = useSettingsSkin();
  return <EmptyState>{children}</EmptyState>;
}

export function SettingsSelect(props: SettingsSelectProps) {
  const { Select } = useSettingsSkin();
  return <Select {...props} />;
}

export function SettingsNumberInput(props: SettingsNumberInputProps) {
  const { NumberInput } = useSettingsSkin();
  return <NumberInput {...props} />;
}

export function SettingsTextInput(props: SettingsTextInputProps) {
  const { TextInput } = useSettingsSkin();
  return <TextInput {...props} />;
}

export function SettingsColorInput(props: SettingsColorInputProps) {
  const { ColorInput } = useSettingsSkin();
  return <ColorInput {...props} />;
}
