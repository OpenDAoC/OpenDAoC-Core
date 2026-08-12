import { useEffect, useRef } from "react";

import { useListen } from "../hooks/useListen";

/**
 * Run `refresh` whenever a settings window comes up.
 *
 * The settings a player can change live in two places — the launcher's
 * config.json and the character's row on the game server — and each window
 * holds its own copy of both. Nothing tells one window that the other has
 * written, so a window that has been sitting open, or hidden rather than
 * destroyed, is showing whatever was true when it last looked.
 *
 * The three ways a window comes up, in the three hosts it runs in: mounting,
 * a launcher-hosted BTUI window being shown again, and an in-game CEF surface
 * being made visible. Focus is in there too, for the case where both windows
 * are open at once and the player is switching between them.
 */
export function useSettingsRefresh(refresh: () => void): void {
  // Held in a ref so a caller can pass an inline closure over current state
  // without re-subscribing — the listeners are set up once.
  const latest = useRef(refresh);
  latest.current = refresh;

  useEffect(() => {
    latest.current();

    const onVisibilityChanged = (event: Event) => {
      if ((event as CustomEvent<{ visible?: boolean }>).detail?.visible) {
        latest.current();
      }
    };
    const onFocus = () => latest.current();

    window.addEventListener(
      "btui-window-visibility-changed",
      onVisibilityChanged,
    );
    window.addEventListener("focus", onFocus);

    return () => {
      window.removeEventListener(
        "btui-window-visibility-changed",
        onVisibilityChanged,
      );
      window.removeEventListener("focus", onFocus);
    };
  }, []);

  useListen("force_show", (event: any) => {
    const url = event?.payload?.url;
    if (url && url !== window.location.pathname) return;
    latest.current();
  });
}
