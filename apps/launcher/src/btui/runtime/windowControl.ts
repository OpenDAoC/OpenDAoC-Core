import {
  getCurrentWebviewWindow,
  hasElectronHost,
  invoke,
} from "../../runtime";
import {
  isBTUIRuntime,
  isCefInGame,
  isCompanionWindow,
  isTauri,
} from "../../http/http";
import type { WindowAnchor } from "../../models/config";
import {
  getBTStoreState,
  setBTStoreState,
  subscribeBTStore,
  type BTStoreState,
} from "../hooks/useBTStore";

export async function hideCurrentBTUIWindow(): Promise<boolean> {
  if (isCefInGame) {
    try {
      return window.btuiHost?.setVisible(false) === true;
    } catch (_error) {
      return false;
    }
  }

  if (!isTauri && !window.blackthorn) {
    return false;
  }

  try {
    const label = getCurrentWebviewWindow().label;
    // A user pressing a BTUI close button is closing a surface, not asking the
    // host to keep its renderer alive in a hidden state. Reusing a Chromium
    // BrowserWindow after a focus/visibility transition is what lets stale
    // native input state survive into the next open. Electron destroys the
    // surface here and the next open creates a clean one; the lifecycle and
    // position persistence remain host-owned.
    if (isCompanionWindow && hasElectronHost())
      await invoke("close_btui_window", { label });
    else await invoke("hide_btui_window", { label });
    return true;
  } catch (_error) {
    return false;
  }
}

/**
 * Centre this window on the game's horizontal axis.
 *
 * In game the width to centre against is the D3D9 viewport, which only the
 * injected bridge measures — and the bridge is also what clamps a window to the
 * screen and remembers where it was left. So the surface asks it to centre and
 * it works the position out, rather than a number being computed here from a
 * viewport this side cannot see.
 */
export async function centerCurrentBTUIWindowX(): Promise<boolean> {
  if (isCefInGame) {
    // The renderer and the CEF host are different builds on different release
    // cadences — in development the renderer is served live by Vite while the
    // host is whatever runtime package was last downloaded — so a binding this
    // page expects may simply not be there yet.
    if (typeof window.btuiHost?.centerWindowX !== "function") {
      console.warn(
        "[BTUIWindow] The installed CEF runtime has no centerWindowX binding; rebuild or update the CEF runtime package",
      );
      return false;
    }

    try {
      // The host only forwards the ask to the bridge, which centres on the next
      // frame. True means it was handed over, not that the window has moved.
      return window.btuiHost.centerWindowX() === true;
    } catch (error) {
      console.warn(
        "[BTUIWindow] centerWindowX was rejected by the host",
        error,
      );
      return false;
    }
  }

  if (!isTauri && !window.blackthorn) {
    return false;
  }

  try {
    const label = getCurrentWebviewWindow().label;
    await invoke("center_btui_window_x", { label });
    return true;
  } catch (_error) {
    return false;
  }
}

/**
 * Draw this in-game window at the size its layout was designed for again.
 *
 * In game a window's size is the scale the bridge paints its surface at: the
 * page's CSS viewport stays the layout's own size whatever the player drags the
 * corner to, so there is no scale on this side to put back. The host asks the
 * bridge for the base size, exactly as double-clicking the corner grip does.
 *
 * Returns whether the ask reached the host.
 */
export function resetCurrentBTUIWindowSize(): boolean {
  if (!isCefInGame) return false;

  // The renderer and the CEF host are different builds on different release
  // cadences, so a binding this page expects may simply not be there yet.
  if (typeof window.btuiHost?.resetWindowSize !== "function") {
    console.warn(
      "[BTUIWindow] The installed CEF runtime has no resetWindowSize binding; rebuild or update the CEF runtime package",
    );
    return false;
  }

  try {
    return window.btuiHost.resetWindowSize() === true;
  } catch (error) {
    console.warn(
      "[BTUIWindow] resetWindowSize was rejected by the host",
      error,
    );
    return false;
  }
}

/**
 * Fade this companion window itself, rather than what it draws.
 *
 * A companion surface is an ordinary desktop window with an opaque plate behind
 * the page, so lowering the page's own opacity only blends it toward that plate
 * and the window reads as going black. The window manager is the only thing that
 * can genuinely see through it.
 *
 * Returns whether the host applied it. False means the platform does not do
 * window opacity — it is a no-op on Linux — and the caller should fall back to
 * blending in CSS.
 */
export async function setCurrentCompanionWindowOpacity(
  opacity: number,
): Promise<boolean> {
  if (!isTauri && !window.blackthorn) return false;

  try {
    return (await invoke("set_current_window_opacity", { opacity })) === true;
  } catch (_error) {
    // An older launcher build has no such command; CSS still fades the page.
    return false;
  }
}

/**
 * Put this window at `x`, `y` on the game screen.
 *
 * The one way a window nobody can drag is moved at all: the floating combat
 * text is click-through, so the mouse never reaches it and its position can
 * only come from settings. The bridge clamps the ask to the viewport and
 * remembers where it put the window, exactly as it does after a drag, so this
 * is an ask rather than an instruction and the numbers here need no bounds of
 * their own.
 *
 * In game only. Elsewhere the window is a real OS window whose position is the
 * player's window manager's business.
 */
export function setCurrentBTUIWindowPosition(x: number, y: number): boolean {
  if (!isCefInGame) return false;

  // The renderer is served live by Vite in development while the host is
  // whatever runtime package was last downloaded, so a binding this page wants
  // may simply not be there yet.
  if (typeof window.btuiHost?.setWindowPosition !== "function") {
    console.warn(
      "[BTUIWindow] The installed CEF runtime has no setWindowPosition binding; rebuild or update the CEF runtime package",
    );
    return false;
  }

  try {
    return (
      window.btuiHost.setWindowPosition(Math.round(x), Math.round(y)) === true
    );
  } catch (error) {
    console.warn(
      "[BTUIWindow] setWindowPosition was rejected by the host",
      error,
    );
    return false;
  }
}

/** The wire values of `btui::protocol::WindowAnchor`. The two sides ship on
 *  different release cadences, so this mapping is the contract between them and
 *  a corner may only ever be appended to it. */
const ANCHOR_WIRE_VALUES: Record<WindowAnchor, number> = {
  none: 0,
  topLeft: 1,
  topRight: 2,
  bottomLeft: 3,
  bottomRight: 4,
  centerX: 5,
};

/** The four corners, laid out for a 2×2 grid. */
export const WINDOW_CORNER_ANCHORS = [
  "topLeft",
  "topRight",
  "bottomLeft",
  "bottomRight",
] as const satisfies readonly WindowAnchor[];

export const WINDOW_ANCHOR_LABELS: Record<WindowAnchor, string> = {
  none: "Off",
  topLeft: "Top Left",
  topRight: "Top Right",
  bottomLeft: "Bottom Left",
  bottomRight: "Bottom Right",
  centerX: "Center X",
};

/** An anchor is the corner a window grows and shrinks from, which players read
 *  as "move me to that corner of the screen" until told otherwise. */
export const WINDOW_ANCHOR_TOOLTIPS: Record<WindowAnchor, string> = {
  none: "Let the window resize from its top left corner and stay where it is.",
  topLeft:
    "Pin the window's top left corner where it is, so it grows and shrinks from there. This does not move the window to the top left of the screen.",
  topRight:
    "Pin the window's top right corner where it is, so it grows and shrinks from there. This does not move the window to the top right of the screen.",
  bottomLeft:
    "Pin the window's bottom left corner where it is, so it grows and shrinks from there. This does not move the window to the bottom left of the screen.",
  bottomRight:
    "Pin the window's bottom right corner where it is, so it grows and shrinks from there. This does not move the window to the bottom right of the screen.",
  centerX:
    "Keep the window centered horizontally on screen as it grows and shrinks. Its vertical position is unchanged.",
};

/**
 * Pin this window's chosen corner against the game screen.
 *
 * Only the bridge can move an in-game window — it alone knows the game's
 * viewport and how much of the surface the page is actually drawing — so this
 * publishes the corner and the bridge holds it, the same division of labour
 * centring uses. It is desired state rather than a command: the bridge re-reads
 * it on every frame and acts when the window's size changes under it, so calling
 * this with an unchanged corner costs nothing.
 *
 * Anchoring is an in-game concept. Elsewhere the window is a real OS window the
 * player's own window manager places, so this is a no-op there.
 */
export function setCurrentBTUIWindowAnchor(anchor: WindowAnchor): boolean {
  if (!isCefInGame) return false;

  // The renderer is served live by Vite in development while the host is
  // whatever runtime package was last downloaded, so a binding this page wants
  // may simply not exist yet. An unanchored window is the old behaviour, so
  // there is nothing to warn about until a corner is actually asked for.
  if (typeof window.btuiHost?.setWindowAnchor !== "function") {
    if (anchor !== "none") {
      console.warn(
        "[BTUIWindow] The installed CEF runtime has no setWindowAnchor binding; rebuild or update the CEF runtime package",
      );
    }
    return false;
  }

  try {
    return window.btuiHost.setWindowAnchor(ANCHOR_WIRE_VALUES[anchor]) === true;
  } catch (error) {
    console.warn(
      "[BTUIWindow] setWindowAnchor was rejected by the host",
      error,
    );
    return false;
  }
}

/**
 * Something one BTUI window asks another to do to itself.
 *
 * Each of these is an act only the window itself can carry out — it reloads its
 * own page, resets its own scale, asks the bridge to centre the surface it is
 * drawn in — so a settings panel in another surface cannot simply do it. Unlike
 * opacity and anchors, which are configuration any surface can write and the
 * target picks up, these have no state to change: they happen once and leave
 * nothing behind.
 */
export type BTUIWindowAction = "centerX" | "reload" | "resetSize";

/**
 * Where those asks are published.
 *
 * The shared BTUI store spans every surface, so it is the one channel that
 * reaches a window this page has no other handle on. Counts rather than flags,
 * because pressing a button twice — after dragging the window in between — has
 * to mean two separate requests.
 */
const ACTION_STORE_KEY = "btuiWindowActionRequests";

// Nested id -> action -> count. Values are plain numbers rather than an
// optional record so the whole thing stays a legal `BTStoreValue`; a key that
// has never been asked for is simply absent, which the reader treats as zero.
type WindowActionCounts = Record<string, Record<string, number>>;

const readActionRequests = (
  state: Readonly<BTStoreState>,
): WindowActionCounts =>
  state[ACTION_STORE_KEY] &&
  typeof state[ACTION_STORE_KEY] === "object" &&
  !Array.isArray(state[ACTION_STORE_KEY])
    ? (state[ACTION_STORE_KEY] as WindowActionCounts)
    : {};

const requestCount = (
  state: Readonly<BTStoreState>,
  id: string,
  action: BTUIWindowAction,
): number => {
  const count = readActionRequests(state)[id]?.[action] as number | undefined;
  return typeof count === "number" ? count : 0;
};

/** Ask the window known by `id` to do `action` to itself. */
export function requestBTUIWindowAction(
  id: string,
  action: BTUIWindowAction,
): void {
  if (!isBTUIRuntime) return;

  setBTStoreState((state) => {
    const requests = readActionRequests(state);
    return {
      [ACTION_STORE_KEY]: {
        ...requests,
        [id]: {
          ...requests[id],
          [action]: requestCount(state, id, action) + 1,
        },
      },
    };
  });
}

/** Hear `action` requests aimed at `id`, for the window that answers to it. */
export function subscribeBTUIWindowAction(
  id: string,
  action: BTUIWindowAction,
  onRequest: () => void,
): () => void {
  // Only what is asked from here on. A count left in the store by an earlier
  // session is a request that was already served.
  let served = requestCount(getBTStoreState(), id, action);

  return subscribeBTStore((state) => {
    const count = requestCount(state, id, action);
    if (count <= served) return;
    served = count;
    onRequest();
  });
}
