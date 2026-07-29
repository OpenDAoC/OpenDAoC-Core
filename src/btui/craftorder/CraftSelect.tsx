import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";

/** Compact dropdown used by the craft slot editor and the New Order flow. */
export function CraftSelect({
  value,
  options,
  onChange,
  placeholder = "—",
  disabled = false,
  className = "",
  upward = false,
}: {
  value: string | number;
  options: { value: string | number; label: string }[];
  onChange: (v: string | number) => void;
  placeholder?: string;
  disabled?: boolean;
  className?: string;
  upward?: boolean;
}) {
  const [open, setOpen] = useState(false);
  const [rect, setRect] = useState<DOMRect | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  const selectedLabel =
    options.find((o) => String(o.value) === String(value))?.label ??
    (value !== "" && value !== 0 ? String(value) : placeholder);

  const toggle = () => {
    if (disabled) return;
    setRect(triggerRef.current?.getBoundingClientRect() ?? null);
    setOpen((v) => !v);
  };

  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent) => {
      if (
        !listRef.current?.contains(e.target as Node) &&
        !triggerRef.current?.contains(e.target as Node)
      )
        setOpen(false);
    };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, [open]);

  return (
    <>
      <button
        ref={triggerRef}
        type="button"
        disabled={disabled}
        onClick={toggle}
        className={`flex items-center justify-between gap-1 pl-2 pr-1.5 py-1 text-[13px] transition-colors disabled:opacity-40 disabled:cursor-not-allowed ${
          open
            ? "bg-neutral-700 border border-neutral-600 text-neutral-100"
            : "bg-neutral-800 border border-neutral-700/60 text-neutral-300 hover:bg-neutral-700/60 hover:border-neutral-600"
        } ${className}`}
      >
        <span className="truncate">{selectedLabel}</span>
        <svg
          className={`w-3 h-3 flex-shrink-0 text-neutral-400 transition-transform duration-150 ${
            open ? (upward ? "" : "rotate-180") : upward ? "rotate-180" : ""
          }`}
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          strokeWidth={2}
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M19 9l-7 7-7-7"
          />
        </svg>
      </button>
      {open &&
        rect &&
        createPortal(
          <div
            ref={listRef}
            style={{
              position: "fixed",
              ...(upward
                ? { bottom: window.innerHeight - rect.top + 2 }
                : { top: rect.bottom + 2 }),
              left: rect.left,
              width: rect.width,
              zIndex: 99999,
              maxHeight: 200,
            }}
            className="bg-neutral-800 border border-neutral-600/80 shadow-xl shadow-black/60 overflow-y-auto py-0.5"
          >
            {options.map((opt) => (
              <div
                key={opt.value}
                onMouseDown={(e) => {
                  e.preventDefault();
                  onChange(opt.value);
                  setOpen(false);
                }}
                className="px-2.5 py-0.5 text-[13px] cursor-pointer whitespace-nowrap truncate text-neutral-300 hover:bg-neutral-700 hover:text-neutral-100"
              >
                {opt.label}
              </div>
            ))}
          </div>,
          document.body,
        )}
    </>
  );
}

export default CraftSelect;
