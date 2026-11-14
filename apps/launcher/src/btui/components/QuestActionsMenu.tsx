import { useEffect, useMemo, useRef, useState } from "react";
import {
  linkInChatCopiedText,
  linkInChatLabel,
  useLinkInChat,
} from "../chat-links/useLinkInChat";

interface Props {
  questId: number;
  /** Shows the Abandon item; it calls this and closes the menu. */
  onAbandon?: () => void;
  className?: string;
}

const itemClass =
  "flex h-[26px] w-full items-center whitespace-nowrap px-3 text-left text-[13px] transition-colors hover:bg-[#4a4540]/20 disabled:opacity-50";

/** Quest header dropdown holding "Link in chat" and "Abandon". */
export default function QuestActionsMenu({
  questId,
  onAbandon,
  className = "",
}: Props) {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const request = useMemo(
    () => ({ kind: "quest" as const, questId }),
    [questId],
  );
  const link = useLinkInChat(request);

  useEffect(() => setOpen(false), [questId]);

  useEffect(() => {
    if (!open) return;
    const onPointerDown = (event: PointerEvent) => {
      if (!rootRef.current?.contains(event.target as Node)) setOpen(false);
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape") setOpen(false);
    };
    document.addEventListener("pointerdown", onPointerDown);
    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("pointerdown", onPointerDown);
      document.removeEventListener("keydown", onKeyDown);
    };
  }, [open]);

  return (
    <div ref={rootRef} className={`relative shrink-0 ${className}`}>
      <button
        type="button"
        aria-label="Quest actions"
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={(event) => {
          event.stopPropagation();
          setOpen((value) => !value);
        }}
        className={`flex h-[24px] w-[24px] items-center justify-center border text-neutral-200 hover:border-neutral-500 hover:bg-neutral-900 ${
          open
            ? "border-neutral-500 bg-neutral-900"
            : "border-neutral-700 bg-neutral-950"
        }`}
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={1.5}
          stroke="currentColor"
          className="size-4"
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="m19.5 8.25-7.5 7.5-7.5-7.5"
          />
        </svg>
      </button>
      {open && (
        <div
          role="menu"
          className="absolute right-0 top-[28px] z-[1000] min-w-[150px] py-1"
          style={{
            background: "rgba(10,10,10,0.96)",
            border: "1px solid rgba(76,72,68,0.72)",
            boxShadow: "0 8px 18px rgba(0,0,0,0.7)",
          }}
          onClick={(event) => event.stopPropagation()}
        >
          <button
            type="button"
            role="menuitem"
            disabled={link.busy}
            className={`${itemClass} text-neutral-100 hover:text-white`}
            onClick={async () => {
              const result = await link.run();
              if (result && result !== "copied") setOpen(false);
            }}
          >
            {link.busy ? "Creating link…" : linkInChatLabel}
          </button>
          {link.copied && (
            <div
              role="status"
              className="max-w-[220px] px-3 pb-1 text-xs text-neutral-300"
            >
              {linkInChatCopiedText}
            </div>
          )}
          {link.error && (
            <div
              role="alert"
              className="max-w-[220px] px-3 pb-1 text-xs text-red-300"
            >
              {link.error}
            </div>
          )}
          {onAbandon && (
            <button
              type="button"
              role="menuitem"
              className={`${itemClass} text-red-400 hover:text-red-300`}
              onClick={() => {
                setOpen(false);
                onAbandon();
              }}
            >
              Abandon
            </button>
          )}
        </div>
      )}
    </div>
  );
}
