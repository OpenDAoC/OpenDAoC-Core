import { useCallback, useState } from "react";
import { linkInChat, type LinkRequest } from "./api";
import { isCompanionWindow } from "../../http/http";

export const linkInChatLabel = isCompanionWindow
  ? "Copy chat link"
  : "Link in chat";

export const linkInChatCopiedText = "Copied. Paste into game chat with Ctrl+V.";

/** Shared state for "Link in chat" actions (button or menu item). */
export function useLinkInChat(request: LinkRequest) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [copied, setCopied] = useState(false);
  const run = useCallback(async () => {
    setBusy(true);
    setError("");
    setCopied(false);
    try {
      const result = await linkInChat(request);
      setCopied(result === "copied");
      return result;
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not insert link.");
      return undefined;
    } finally {
      setBusy(false);
    }
  }, [request]);
  return { busy, error, copied, run };
}
