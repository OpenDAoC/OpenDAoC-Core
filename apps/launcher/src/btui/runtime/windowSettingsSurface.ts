import { isCefInGame } from "../../http/http";
import { WindowType } from "../../util";
import { requestCefWindow } from "./cefWindowRequest";
import { toGameScreenPoint } from "./cefSurfaceGeometry";

/**
 * The window settings panel: one shared surface that edits whichever window
 * summoned it.
 *
 * A BTUI window's own right-click menu is drawn inside that window, and in game
 * a window *is* its surface, so on the small ones — the compass, the menu, the
 * effect windows — the menu has nowhere to go and is simply cut off. Tooltips
 * solved the same problem with a screen-sized overlay, but that overlay is
 * deliberately never hit-tested, so a menu drawn there could be seen and not
 * clicked. This is the other half of the same idea: a real surface, hit-tested
 * like any window, that opens beside the one being configured.
 *
 * It is one surface rather than one per window. The host keys surfaces, so
 * asking again with a different target re-points the panel that is already open
 * instead of accumulating a panel per window.
 */
export const WINDOW_SETTINGS_KEY = "window-settings";

/** A window's settings identity: the key its opacity and anchor are stored
 *  under, and the id its window actions are addressed to. */
export const windowSettingsKey = (type: WindowType) => WindowType[type];

/** "PositiveEffects" reads as "Positive Effects" once it is a heading rather
 *  than a key. */
const windowSettingsTitle = (type: WindowType) =>
  WindowType[type].replace(/([a-z0-9])([A-Z])/g, "$1 $2");

/**
 * A window whose own settings live somewhere richer than this panel.
 *
 * The effect windows are the case: how they lay their icons out is configured
 * in the in-game settings, and right-clicking one used to be how a player got
 * there. The panel now answers that right-click, so it carries the way onwards
 * rather than replacing it.
 */
export interface WindowSettingsLink {
  label: string;
  /** A server window name, as `openWindow` understands it. */
  windowName: string;
  extraData?: Record<string, unknown>;
}

export interface WindowSettingsTarget {
  windowKey: string;
  /** What to call the window in the panel's header. */
  title: string;
  link?: WindowSettingsLink;
}

/**
 * Open the panel on `target`, beside the point it was summoned from.
 *
 * The position is in this page's client coordinates and only lands the very
 * first time the panel is ever created: from then on it is a window like any
 * other, and the bridge puts it back where the player last left it.
 *
 * Returns whether the ask reached the host — false means there is no panel and
 * the caller should fall back to its own in-window menu.
 */
export function openWindowSettingsSurface(
  type: WindowType,
  link?: WindowSettingsLink,
  clientX?: number,
  clientY?: number,
): boolean {
  if (!isCefInGame) return false;

  const target: WindowSettingsTarget = {
    windowKey: windowSettingsKey(type),
    title: windowSettingsTitle(type),
    link,
  };
  const position =
    clientX == null || clientY == null
      ? undefined
      : (toGameScreenPoint(clientX, clientY) ?? undefined);

  return requestCefWindow({
    key: WINDOW_SETTINGS_KEY,
    extraData: target,
    // The host folds together repeats of a signature within half a second.
    // Right-clicking one window and then another in quick succession is two
    // different asks, so the target is part of what tells them apart.
    signature: JSON.stringify([WINDOW_SETTINGS_KEY, target.windowKey]),
    position,
  });
}
