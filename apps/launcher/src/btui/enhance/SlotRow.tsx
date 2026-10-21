import { useEffect, useState } from "react";

import { BTTextButton } from "../design-system";
import type { SlotView } from "./model";

export const SLOT_COLORS = {
  base: "#d9a55a",
  spellcraft: "#8fb4e3",
  alchemy: "#93c99f",
  seal: "#b99ad8",
  ready: "#9fd2aa",
  blocked: "#e88674",
  muted: "#8f8a84",
} as const;

interface SlotRowProps {
  title: string;
  color: string;
  slot: SlotView;
  busyLabel?: string;
  isBusy: boolean;
  isWaiting: boolean;
  /** Undefined hides the button (nothing to do). */
  actionLabel?: string;
  onAction: () => void;
  actionDisabled: boolean;
  /** Yellow for the player's own items, plain for asking someone else. */
  ownAction: boolean;
}

/**
 * One enhancement: what it grants, who can add it, and the one action that
 * fills it. One that another crafter adds collapses to a single dim line.
 */
export default function SlotRow({
  title,
  color,
  slot,
  busyLabel,
  isBusy,
  isWaiting,
  actionLabel,
  onAction,
  actionDisabled,
  ownAction,
}: SlotRowProps) {
  const label = `${title}: ${slot.result}`;

  if (slot.state === "none" || slot.state === "other") {
    return (
      <section
        className="flex items-baseline gap-[8px] bt-border-b bg-[rgba(7,7,7,0.5)] px-[12px] py-[6px] last:border-b-0"
        style={{ boxShadow: "inset 3px 0 0 #3a3835" }}
        aria-label={label}
      >
        <span
          className="ysabeauBold shrink-0 text-[14px] opacity-70"
          style={{ color }}
        >
          {title}
        </span>
        <span
          className="truncate text-[12px] text-neutral-500"
          title={slot.detail}
        >
          {slot.detail}
        </span>
      </section>
    );
  }

  return (
    <section
      className="relative grid grid-cols-[minmax(0,1fr)_136px] items-center gap-[12px] bt-border-b bg-[rgba(7,7,7,0.68)] px-[12px] py-[7px] last:border-b-0"
      style={{ boxShadow: `inset 3px 0 0 ${color}` }}
      aria-label={label}
    >
      <div className="min-w-0">
        <div
          className="ysabeauBold text-[14px] leading-tight"
          style={{ color }}
        >
          {title}
        </div>
        <div
          className="truncate text-[14px] leading-tight text-[#eee8e2]"
          title={slot.result}
        >
          {slot.result}
        </div>
        {slot.detail && (
          <div
            className="truncate text-[12px] leading-snug text-neutral-500"
            title={slot.detail}
          >
            {slot.detail}
          </div>
        )}
      </div>

      <div className="flex flex-col items-stretch justify-center text-center">
        {slot.state === "done" ? (
          <div
            className="min-w-0 text-center"
            title={
              slot.enhancedBy ? `Enhanced by ${slot.enhancedBy}` : undefined
            }
          >
            <div className="flex items-center justify-center gap-[5px] text-[13px] text-[#9fd2aa]">
              <svg
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                strokeWidth={2.4}
                strokeLinecap="round"
                strokeLinejoin="round"
                className="h-[13px] w-[13px] shrink-0"
                aria-hidden="true"
              >
                <path d="M5 12l5 5 9-10" />
              </svg>
              Enhanced
            </div>
            {slot.enhancedBy && (
              <div className="truncate text-[12px] text-neutral-400">
                by {slot.enhancedBy}
              </div>
            )}
          </div>
        ) : isBusy ? (
          <BusyBar label={busyLabel || "Working…"} />
        ) : (
          actionLabel && (
            <BTTextButton
              variant="primary"
              colorScheme={ownAction ? "yellow" : "default"}
              height={28}
              fullWidth
              title={actionLabel}
              disabled={actionDisabled || isWaiting}
              onClick={onAction}
            >
              {isWaiting ? "Waiting…" : actionLabel}
            </BTTextButton>
          )
        )}
      </div>
    </section>
  );
}

/** Fills over the 3 seconds the server takes to finish an enhancement. */
function BusyBar({ label }: { label: string }) {
  const [started, setStarted] = useState(false);

  useEffect(() => {
    const frame = requestAnimationFrame(() => setStarted(true));
    return () => cancelAnimationFrame(frame);
  }, []);

  return (
    <div className="flex flex-col gap-[5px]" role="status">
      <div className="text-[13px] text-[#e5ddd0]">{label}</div>
      <div className="relative h-[4px] bg-[#1e1d1b]">
        <div
          className="absolute inset-y-0 left-0 bg-[#9fd2aa] transition-[width] duration-[3000ms] ease-linear"
          style={{ width: started ? "100%" : "0%" }}
        />
      </div>
    </div>
  );
}
