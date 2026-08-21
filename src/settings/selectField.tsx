import {
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import { createPortal } from "react-dom";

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
 * A native `<select>` is not an option: in game the page is drawn offscreen by
 * CEF and painted into the game's back buffer, and the platform's own popup
 * widget has no surface to appear on. So the list is ordinary markup, and each
 * skin passes the classes that make it look like the window it is in.
 *
 * It is drawn through a portal, pinned to the trigger's place on screen. The
 * settings tables scroll sideways, and a list positioned inside one of them is
 * clipped by it — which in a window only a few hundred pixels tall means most
 * of the list is simply not there.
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
  const [listStyle, setListStyle] = useState<CSSProperties>({});
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const selected = options.find((option) => option.value === value);

  useLayoutEffect(() => {
    if (!open) return;

    const place = () => {
      const trigger = triggerRef.current;
      if (!trigger) return;

      const rect = trigger.getBoundingClientRect();
      const below = window.innerHeight - rect.bottom;
      const dropDown = below >= MIN_DROP_SPACE || below >= rect.top;

      setListStyle({
        position: "fixed",
        left: `${Math.round(rect.left)}px`,
        width: `${Math.round(rect.width)}px`,
        maxHeight: `${Math.round(Math.min(MAX_LIST_HEIGHT, (dropDown ? below : rect.top) - 8))}px`,
        ...(dropDown
          ? { top: `${Math.round(rect.bottom + 2)}px` }
          : { bottom: `${Math.round(window.innerHeight - rect.top + 2)}px` }),
        zIndex: 200,
      });
    };

    place();
    // A list pinned to the screen no longer follows the field it belongs to, so
    // anything that could move the field closes it rather than leaving it
    // adrift. Scrolling the list is not one of those things: it is caught here
    // too, since scroll events do not bubble and have to be listened for in the
    // capture phase, and closing on it makes a list too long to fit unusable.
    const onScroll = (event: Event) => {
      if (listRef.current?.contains(event.target as Node)) return;
      setOpen(false);
    };
    const close = () => setOpen(false);
    window.addEventListener("resize", close);
    window.addEventListener("scroll", onScroll, true);
    return () => {
      window.removeEventListener("resize", close);
      window.removeEventListener("scroll", onScroll, true);
    };
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const onMouseDown = (event: MouseEvent) => {
      const target = event.target as Node;
      if (
        triggerRef.current?.contains(target) ||
        listRef.current?.contains(target)
      ) {
        return;
      }
      setOpen(false);
    };
    document.addEventListener("mousedown", onMouseDown);
    return () => document.removeEventListener("mousedown", onMouseDown);
  }, [open]);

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
