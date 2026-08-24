import { useCallback, useRef, useState, type CSSProperties } from "react";
import { createPortal } from "react-dom";

import { useAnchoredPopup } from "./anchoredPopup";

export interface SettingsSelectOption {
  label: string;
  value: string;
  /** Draws the option in the font it names, for a font picker. */
  fontFamily?: string;
}

export interface SettingsSelectProps {
  value: string;
  options: readonly SettingsSelectOption[];
  onChange: (value: string) => void;
  ariaLabel: string;
  className?: string;
}

/** Tall enough to be worth opening downwards into. */
const MIN_DROP_SPACE = 160;
const MAX_LIST_HEIGHT = 220;

/**
 * The mechanics of a drop-down, written once for both settings windows.
 *
 * A native `<select>` is not an option in game (see `useAnchoredPopup`), so the
 * list is ordinary markup and each skin passes the classes that make it look
 * like the window it is in.
 */
export function SettingsSelectField({
  value,
  options,
  onChange,
  ariaLabel,
  className,
  triggerClassName,
  listClassName,
  optionClassName,
  selectedOptionClassName,
}: SettingsSelectProps & {
  triggerClassName: string;
  listClassName: string;
  optionClassName: string;
  selectedOptionClassName: string;
}) {
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const selected = options.find((option) => option.value === value);
  const close = useCallback(() => setOpen(false), []);

  const listStyle = useAnchoredPopup({
    open,
    onClose: close,
    triggerRef,
    popupRef: listRef,
    width: "trigger",
    maxHeight: MAX_LIST_HEIGHT,
    minDropSpace: MIN_DROP_SPACE,
  });

  const optionStyle = (option: SettingsSelectOption): CSSProperties =>
    option.fontFamily ? { fontFamily: option.fontFamily } : {};

  return (
    <div className={`min-w-0 ${className ?? ""}`}>
      <button
        ref={triggerRef}
        type="button"
        className={`${triggerClassName} btui-settings-select-trigger`}
        aria-label={ariaLabel}
        aria-expanded={open}
        onClick={() => setOpen((current) => !current)}
      >
        <span className="min-w-0 flex-1 truncate text-left">
          {selected ? selected.label : value}
        </span>
        <span aria-hidden="true" className="shrink-0 opacity-70">
          ▾
        </span>
      </button>
      {open &&
        createPortal(
          <div
            ref={listRef}
            role="listbox"
            aria-label={ariaLabel}
            className={`${listClassName} btui-settings-select-list`}
            style={listStyle}
          >
            {options.map((option) => (
              <button
                key={option.value}
                type="button"
                role="option"
                aria-selected={option.value === value}
                style={optionStyle(option)}
                className={`${
                  option.value === value
                    ? selectedOptionClassName
                    : optionClassName
                } btui-settings-select-option`}
                onClick={() => {
                  onChange(option.value);
                  setOpen(false);
                }}
              >
                {option.label}
              </button>
            ))}
          </div>,
          document.body,
        )}
    </div>
  );
}
