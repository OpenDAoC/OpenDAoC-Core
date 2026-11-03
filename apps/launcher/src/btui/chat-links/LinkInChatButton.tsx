import { useState } from "react";
import { linkInChat, type LinkRequest } from "./api";
import { isCompanionWindow } from "../../http/http";

export default function LinkInChatButton({
  request,
}: {
  request: LinkRequest;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [copied, setCopied] = useState(false);
  return (
    <span className="inline-flex flex-col items-start gap-1">
      <button
        type="button"
        disabled={busy}
        className="rounded border border-neutral-600 bg-neutral-950 px-2 py-1 text-xs text-neutral-200 hover:bg-neutral-800 disabled:opacity-50"
        onClick={async (event) => {
          event.stopPropagation();
          setBusy(true);
          setError("");
          setCopied(false);
          try {
            setCopied((await linkInChat(request)) === "copied");
          } catch (e) {
            setError(e instanceof Error ? e.message : "Could not insert link.");
          } finally {
            setBusy(false);
          }
        }}
      >
        {busy
          ? "Creating link…"
          : isCompanionWindow
            ? "Copy chat link"
            : "Link in chat"}
      </button>
      {copied && (
        <span role="status" className="max-w-64 text-xs text-neutral-300">
          Copied. Paste into game chat with Ctrl+V.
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
