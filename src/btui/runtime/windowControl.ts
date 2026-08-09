import { getCurrentWebviewWindow, invoke } from "../../runtime";
import { isBTUIRuntime, isCefInGame, isTauri } from "../../http/http";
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
