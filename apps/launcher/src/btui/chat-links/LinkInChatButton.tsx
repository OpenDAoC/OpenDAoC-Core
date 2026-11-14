import type { LinkRequest } from "./api";
import {
  linkInChatCopiedText,
  linkInChatLabel,
  useLinkInChat,
} from "./useLinkInChat";

export default function LinkInChatButton({
  request,
}: {
  request: LinkRequest;
}) {
  const { busy, error, copied, run } = useLinkInChat(request);
  return (
    <span className="inline-flex flex-col items-start gap-1">
      <button
        type="button"
        disabled={busy}
        className="rounded border border-neutral-600 bg-neutral-950 px-2 py-1 text-xs text-neutral-200 hover:bg-neutral-800 disabled:opacity-50"
        onClick={(event) => {
          event.stopPropagation();
          void run();
        }}
      >
        {busy ? "Creating link…" : linkInChatLabel}
      </button>
      {copied && (
        <span role="status" className="max-w-64 text-xs text-neutral-300">
          {linkInChatCopiedText}
        </span>
      )}
      {error && (
        <span role="alert" className="max-w-64 text-xs text-red-300">
          {error}
        </span>
      )}
    </span>
  );
}
