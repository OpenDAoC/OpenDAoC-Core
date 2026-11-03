import { getCraftSkillName } from "../../util";
import { BTTextButton } from "../design-system";
import type { EnhancementRequest } from "./model";

interface RequestPromptProps {
  request: EnhancementRequest;
  secondsRemaining: number;
  /** How many more requests are waiting behind this one. */
  queued: number;
  busy: boolean;
  onDecide: (decision: "accept" | "decline") => void;
}

/**
 * Someone nearby wants to enhance one of your items. Shown over the pane the
 * moment the request arrives, with exactly what it will do.
 */
export default function RequestPrompt({
  request,
  secondsRemaining,
  queued,
  busy,
  onDecide,
}: RequestPromptProps) {
  return (
    <div
      role="alertdialog"
      aria-label={`Enhancement request from ${request.enhancerName}`}
      className="absolute left-1/2 top-[8px] z-20 w-[440px] -translate-x-1/2 bt-border bg-[rgba(12,11,10,0.97)] px-[14px] py-[12px] shadow-[0_12px_32px_rgba(0,0,0,0.7)]"
      style={{
        boxShadow: "inset 0 2px 0 #d9a55a, 0 12px 32px rgba(0,0,0,0.7)",
      }}
    >
      <div className="flex items-start gap-[12px]">
        <div className="min-w-0 flex-1">
          <div className="text-[14px] leading-snug text-white">
            <span className="ysabeauBold text-[#d9b46a]">
              {request.enhancerName}
            </span>{" "}
            wants to enhance your{" "}
            <span className="ysabeauBold">{request.itemName}</span>
          </div>
          <div className="mt-[3px] text-[14px] text-neutral-400">
            {getCraftSkillName(request.craftSkillValue)}
            {request.resultText ? ` · ${request.resultText}` : ""}
          </div>
          <div className="mt-[3px] text-[14px] text-[#9fd2aa]">
            Free to you and to {request.enhancerName}.
          </div>
        </div>
        <div
          className="shrink-0 text-[14px] text-[#e5ddd0]"
          aria-label={`${secondsRemaining} seconds left`}
        >
          {secondsRemaining}s
        </div>
      </div>
      <div className="mt-[10px] grid grid-cols-2 gap-[10px]">
        <BTTextButton
          variant="danger"
          height={32}
          fullWidth
          disabled={busy}
          onClick={() => onDecide("decline")}
        >
          Decline
        </BTTextButton>
        <BTTextButton
          variant="primary"
          colorScheme="yellow"
          height={32}
          fullWidth
          disabled={busy}
          onClick={() => onDecide("accept")}
        >
          Accept
        </BTTextButton>
      </div>
      {queued > 0 && (
        <div className="mt-[6px] text-center text-[13px] text-neutral-500">
          {queued} more request{queued === 1 ? "" : "s"} waiting
        </div>
      )}
    </div>
  );
}
