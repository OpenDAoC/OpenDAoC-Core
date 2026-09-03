import cefWindowManifest from "./cefWindowManifest.json";

/**
 * Asking the CEF host to open one of the manifest's surfaces from a page.
 *
 * A BTUI page cannot open a window, but it can ask the host to, and the host
 * will create a surface it has never heard of as long as the request carries a
 * key and a size. That is how a surface that only exists once something needs it
 * — the tooltip overlay, the window settings panel — comes into being, and it is
 * the same call a server window command ends up making.
 */

export interface ManifestWindow {
  key: string;
  path: string;
  width: number;
  height: number;
  x: number;
  y: number;
}

const MANIFEST_WINDOWS = cefWindowManifest.windows as ManifestWindow[];

/** The manifest entry for `key`, which is where a surface's size and the
 *  position it is first created at are declared. */
export function getCefWindowDefinition(
  key: string,
): ManifestWindow | undefined {
  return MANIFEST_WINDOWS.find((window) => window.key === key);
}

/** Carried over from the surface making the request so the new one is a fully
 *  wired BTUI page rather than a bare route. */
const RELAY_PARAMETERS = [
  "btuiHost",
  "btuiController",
  "btuiRelayUrl",
  "btuiRelayCommandUrl",
  "btuiRelayToken",
];

export interface CefWindowRequest {
  /** Manifest key, which is also the surface's identity to the host. */
  key: string;
  /** Delivered to the page as its window extra data. Must survive JSON. */
  extraData?: unknown;
  /** The host drops a repeat of the same signature within half a second, which
   *  is what stops one click opening a window twice. Pass something that varies
   *  when two requests genuinely mean different things. */
  signature?: string;
  /** Where the surface is first created, in game pixels. Only the first
   *  creation honours it: from then on the surface has a position of its own
   *  that the bridge remembers, the way every BTUI window does. */
  position?: { x: number; y: number };
}

/** Returns whether the ask reached the host, not that the window is up yet. */
export function requestCefWindow({
  key,
  extraData,
  signature,
  position,
}: CefWindowRequest): boolean {
  const definition = getCefWindowDefinition(key);
  const host = window.btuiHost;
  if (!definition || typeof host?.requestWindow !== "function") {
    return false;
  }

  const routeUrl = new URL(definition.path, window.location.origin);
  const currentUrl = new URL(window.location.href);
  for (const parameter of RELAY_PARAMETERS) {
    const value = currentUrl.searchParams.get(parameter);
    if (value != null) routeUrl.searchParams.set(parameter, value);
  }
  routeUrl.searchParams.set("btuiSurfaceKey", key);

  try {
    return host.requestWindow(
      routeUrl.toString(),
      true,
      signature ?? JSON.stringify([key, "show", null]),
      key,
      definition.width,
      definition.height,
      position?.x ?? definition.x,
      position?.y ?? definition.y,
      extraData === undefined ? "null" : JSON.stringify(extraData),
    );
  } catch (error) {
    console.warn(`[BTUI] the host rejected a request for '${key}'`, error);
    return false;
  }
}
