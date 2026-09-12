import type { ReactNode } from "react";
import { BTTextButton } from "../design-system";

/**
 * A modal yes/no over the whole window, for a decision the player has to own
 * before it is acted on. Shared so every window asks the same way.
 */
export default function ConfirmOverlay({
  title,
  body,
  busy,
  onCancel,
  onConfirm,
}: {
  title: string;
  body: ReactNode;
  busy: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <div className="absolute inset-0 z-[100] flex items-center justify-center bg-black/70">
      <div className="bt-border-strong w-[540px] bg-neutral-950/95 p-[16px]">
        <div className="ysabeauBold bt-border-b mb-[10px] pb-[8px] text-xl text-white">
          {title}
        </div>
        <div className="text-base leading-[22px] text-neutral-300">{body}</div>
        <div className="mt-[16px] flex justify-center gap-[10px]">
          <BTTextButton height={32} className="w-[128px]" onClick={onCancel}>
            Cancel
          </BTTextButton>
          <BTTextButton
            height={32}
            className="w-[128px]"
            disabled={busy}
            onClick={onConfirm}
          >
            Confirm
          </BTTextButton>
        </div>
      </div>
    </div>
  );
}
