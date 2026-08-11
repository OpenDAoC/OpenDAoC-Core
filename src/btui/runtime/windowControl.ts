import { getCurrentWebviewWindow, invoke } from "../../runtime";
import { isBTUIRuntime, isCefInGame, isTauri } from "../../http/http";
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
    await invoke("hide_btui_window", { label });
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
 * Where a request to centre some *other* window is published.
 *
 * Nothing outside a CEF surface can move it, so the settings window cannot
 * centre an effect window directly the way it could a launcher window. The ask
 * travels over the shared BTUI store instead and the window centres itself.
 * It is a count rather than a flag because pressing the button twice — after
 * dragging the window in between — has to mean two separate requests.
 */
const CENTER_X_STORE_KEY = "btuiWindowCenterXRequests";

const readCenterRequests = (
  state: Readonly<BTStoreState>,
): Record<string, number> => {
  const stored = state[CENTER_X_STORE_KEY];
  return stored && typeof stored === "object" && !Array.isArray(stored)
    ? (stored as Record<string, number>)
    : {};
};

const requestCount = (state: Readonly<BTStoreState>, id: string): number => {
  const count = readCenterRequests(state)[id];
  return typeof count === "number" ? count : 0;
};

/** Ask the window known by `id` to centre itself. */
export function requestBTUIWindowCenterX(id: string): void {
  if (!isBTUIRuntime) return;

  setBTStoreState((state) => ({
    [CENTER_X_STORE_KEY]: {
      ...readCenterRequests(state),
      [id]: requestCount(state, id) + 1,
    },
  }));
}

/** Hear centring requests aimed at `id`, for the window that answers to it. */
export function subscribeBTUIWindowCenterX(
  id: string,
  onRequest: () => void,
): () => void {
  // Only what is asked from here on. A count left in the store by an earlier
  // session is a request that was already served.
  let served = requestCount(getBTStoreState(), id);

  return subscribeBTStore((state) => {
    const count = requestCount(state, id);
    if (count <= served) return;
    served = count;
    onRequest();
  });
}
