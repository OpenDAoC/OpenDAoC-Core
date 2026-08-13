// The extra-data payload Rust (or the browser shell) attaches to a BTUI window
// when it opens. localStorage is SHARED across every same-origin BTUI webview
// window, so the global 'WindowExtraData' key gets clobbered whenever several
// windows open at once (e.g. PatchNotes + Tips + BTMenu on login). Rust also
// stashes the payload in a per-window JS global — each webview has its own
// `window` object, so that copy cannot be overwritten by another window's open.
// Prefer the per-window global; fall back to the shared localStorage read for
// browser-preview mode, where a single document has no clobbering peers.

export const WINDOW_EXTRA_DATA_KEY = "WindowExtraData";
const WINDOW_EXTRA_DATA_GLOBAL = "__btuiWindowExtraData";

// Returns the parsed extra-data payload for this window, or null when none was
// provided. Never throws.
export function readWindowExtraData<T = any>(): T | null {
  const scoped = (window as any)[WINDOW_EXTRA_DATA_GLOBAL];
  if (scoped != null) {
    return scoped as T;
  }

  try {
    const raw = localStorage.getItem(WINDOW_EXTRA_DATA_KEY);
    if (raw != null && raw !== "") {
      return JSON.parse(raw) as T;
    }
  } catch {}

  return null;
}

// Mirrors a payload into both the per-window global and shared localStorage so a
// window that writes its own extra data (or the browser shell) stays consistent
// with readWindowExtraData. Pass null to clear.
export function writeWindowExtraData(payload: unknown) {
  try {
    (window as any)[WINDOW_EXTRA_DATA_GLOBAL] = payload ?? null;
  } catch {}
  try {
    if (payload == null) {
      localStorage.removeItem(WINDOW_EXTRA_DATA_KEY);
    } else {
      localStorage.setItem(WINDOW_EXTRA_DATA_KEY, JSON.stringify(payload));
    }
  } catch {}
}

// Removes the payload from both the per-window global and shared localStorage.
// Use for consume-once payloads (e.g. a one-shot filter) that must not be
// re-applied on a later warm-start read.
export function clearWindowExtraData() {
  writeWindowExtraData(null);
}
