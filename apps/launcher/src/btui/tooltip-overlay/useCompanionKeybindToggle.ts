import { useEffect } from "react";
import { invoke } from "../../runtime";
import { isCefInGame } from "../../http/http";

interface ToggleRequest {
  toggleWindow?: unknown;
  sequence?: unknown;
}

/** Native keybind window keys the game bridge publishes (bridge_win.cpp). */
export const COMPANION_KEYBIND_WINDOW_KEYS: ReadonlySet<string> = new Set([
  "craft",
  "map",
  "characterbags",
  "characterequipment",
  "characterbonuses",
  "characterstorage",
  "charactervault",
  "characterskills",
  "charactertitles",
]);

const isCompanionPresentation = () =>
  isCefInGame &&
  new URLSearchParams(window.location.search).get("btuiPresentation") ===
    "companion";

/**
 * In Companion mode the CEF host only runs this overlay, so a Blackthorn
 * keybind pressed in game (Craft, BTMap) has no in-game surface to toggle. The
 * host hands it here instead, and the launcher toggles its companion window.
 */
export function useCompanionKeybindToggle() {
  useEffect(() => {
    if (!isCompanionPresentation()) return;
    let lastSequence: unknown;
    const listener = (event: Event) => {
      const detail = (event as CustomEvent<ToggleRequest | undefined>).detail;
      const key = detail?.toggleWindow;
      if (typeof key !== "string" || !COMPANION_KEYBIND_WINDOW_KEYS.has(key))
        return;
      // The same extra data can be applied twice (load completion replays it).
      if (detail?.sequence !== undefined && detail.sequence === lastSequence)
        return;
      lastSequence = detail?.sequence;
      void invoke("toggle_companion_window", { key }).catch((error) =>
        console.warn("[Keybind] companion window toggle failed", error),
      );
    };
    // Only live events: the extra data present at load is an old press.
    window.addEventListener("btui-window-extra-data", listener);
    return () => window.removeEventListener("btui-window-extra-data", listener);
  }, []);
}
