import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import {
  ALBION_CLASSES,
  MIDGARD_CLASSES,
  HIBERNIA_CLASSES,
} from "../templatebuilder/ClassData";

export interface ClassDropdownOption {
  type: "realm" | "class";
  label: string;
  id?: number;
  realmColor?: string;
}

const REALM_CLASS_GROUPS = [
  {
    realm: 1,
    label: "Albion",
    realmColor: "text-red-400",
    classes: ALBION_CLASSES,
  },
  {
    realm: 2,
    label: "Midgard",
    realmColor: "text-blue-400",
    classes: MIDGARD_CLASSES,
  },
  {
    realm: 3,
    label: "Hibernia",
    realmColor: "text-emerald-400",
    classes: HIBERNIA_CLASSES,
  },
];

/**
 * Classes grouped under their realm heading, alphabetical within a realm.
 * Pass a realm to list only that realm's classes — the heading is then dropped,
 * since there is nothing to tell apart.
 */
export const buildClassDropdownOptions = (realm = 0): ClassDropdownOption[] => {
  const groups = REALM_CLASS_GROUPS.filter(
    (g) => realm === 0 || g.realm === realm,
  );
  return groups.flatMap((group) => [
    ...(groups.length > 1
      ? [
          {
            type: "realm" as const,
            label: group.label,
            realmColor: group.realmColor,
          },
        ]
      : []),
    ...[...group.classes]
      .sort((a, b) => a.name.localeCompare(b.name))
      .map((c) => ({ type: "class" as const, label: c.name, id: c.id })),
  ]);
};

/** Realm-grouped class picker used by the paper doll and the New Order flow. */
export function ClassDropdown({
  selectedLabel,
  options,
  onSelect,
  className = "",
  minWidth = "7rem",
}: {
  selectedLabel: string;
  options: ClassDropdownOption[];
  onSelect: (id: number) => void;
  className?: string;
  minWidth?: string;
}) {
  const [open, setOpen] = useState(false);
  const [rect, setRect] = useState<DOMRect | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  const toggle = () => {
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
        onClick={toggle}
        className={`flex items-center justify-between gap-1 pl-2 pr-1.5 py-1.5 text-[13px] transition-colors ${
          open
            ? "bg-neutral-700 border border-neutral-600 text-neutral-100"
            : "bg-neutral-800 border border-neutral-700/60 text-neutral-300 hover:bg-neutral-700/60 hover:border-neutral-600"
        } ${className}`}
        style={{ minWidth }}
      >
        <span className="truncate">{selectedLabel}</span>
        <svg
          className={`w-3 h-3 flex-shrink-0 text-neutral-400 transition-transform duration-150 ${open ? "rotate-180" : ""}`}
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
              top: rect.bottom + 2,
              left: rect.left,
              width: Math.max(rect.width, 130),
              zIndex: 99999,
              maxHeight: 250,
            }}
            className="bg-neutral-800 border border-neutral-600/80 shadow-xl shadow-black/60 overflow-y-auto py-0.5"
          >
            {options.map((opt, i) =>
              opt.type === "realm" ? (
                <div
                  key={`realm-${i}`}
                  className={`px-2.5 pt-2 pb-0.5 text-[13px] ysabeauBold uppercase select-none ${opt.realmColor}`}
                >
                  {opt.label}
                </div>
              ) : (
                <div
                  key={opt.id}
                  onMouseDown={(e) => {
                    e.preventDefault();
                    onSelect(opt.id!);
                    setOpen(false);
                  }}
                  className="px-2.5 py-1.5 pl-4 text-[13px] cursor-pointer whitespace-nowrap text-neutral-300 hover:bg-neutral-700 hover:text-neutral-100"
                >
                  {opt.label}
                </div>
              ),
            )}
          </div>,
          document.body,
        )}
    </>
  );
}

export default ClassDropdown;
