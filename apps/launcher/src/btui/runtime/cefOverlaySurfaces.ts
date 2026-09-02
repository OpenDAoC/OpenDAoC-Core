/**
 * Overlay surfaces: screen-sized CEF surfaces that draw above every BTUI window
 * and never take the mouse. The in-game bridge recognises the same prefix and
 * is what pins them to the viewport and skips them when hit testing.
 *
 * They are not windows in the sense the rest of the launcher means. Nobody
 * opens or closes one, they belong to no character, and an idle one draws
 * nothing — so the sweeps that put BTUI away leave them alone.
 */
export const CEF_OVERLAY_KEY_PREFIX = "overlay-";

export const TOOLTIP_OVERLAY_KEY = "overlay-tooltip";

export const isCefOverlayWindowKey = (key: string): boolean =>
  key.startsWith(CEF_OVERLAY_KEY_PREFIX);
