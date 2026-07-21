import { emit as tauriEmit } from "@tauri-apps/api/event";

import { isTauri } from "../http/http";
import type { BtuiMenuOrientation } from "../models/config";

/**
 * Broadcast when the BTUI menu orientation changes so the already-open menu
 * window relays out immediately instead of waiting for its next config read.
 */
export const BTUI_MENU_ORIENTATION_EVENT = "btuimenuorientationchanged";

export const normalizeMenuOrientation = (
  value: unknown,
): BtuiMenuOrientation => (value === "vertical" ? "vertical" : "horizontal");

export function emitMenuOrientation(orientation: BtuiMenuOrientation): void {
  const payload = { orientation };
  if (isTauri) {
    void tauriEmit(BTUI_MENU_ORIENTATION_EVENT, payload);
  } else {
    window.dispatchEvent(
      new CustomEvent(BTUI_MENU_ORIENTATION_EVENT, { detail: payload }),
    );
  }
}
