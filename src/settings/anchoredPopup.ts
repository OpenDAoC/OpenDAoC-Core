import {
  useEffect,
  useLayoutEffect,
  useState,
  type CSSProperties,
} from "react";
import type { RefObject } from "react";

/** Keeps a popup clear of the window edge. */
const VIEWPORT_MARGIN = 8;

export interface AnchoredPopupOptions {
  open: boolean;
  onClose: () => void;
  triggerRef: RefObject<HTMLElement | null>;
  popupRef: RefObject<HTMLElement | null>;
  /** The trigger's own width, or a fixed one clamped to the viewport. */
  width: "trigger" | number;
  maxHeight: number;
  /** Room below the trigger that is worth opening downwards into. */
  minDropSpace: number;
}

/**
 * Positions a popup against the control it belongs to and closes it again.
 *
 * In game the page is drawn offscreen by CEF and painted into the game's back
 * buffer, so the platform's own popup widgets have no surface to appear on and
 * everything that drops down has to be ordinary markup. That markup is drawn
 * through a portal, since the settings tables scroll and a popup inside one is
 * clipped by it, and a portalled popup then has to be pinned here.
 */
export function useAnchoredPopup({
  open,
  onClose,
  triggerRef,
  popupRef,
  width,
  maxHeight,
  minDropSpace,
}: AnchoredPopupOptions): CSSProperties {
  const [style, setStyle] = useState<CSSProperties>({});

  useLayoutEffect(() => {
    if (!open) return;

    const place = () => {
      const trigger = triggerRef.current;
      if (!trigger) return;

      const rect = trigger.getBoundingClientRect();
      const below = window.innerHeight - rect.bottom;
      const dropDown = below >= minDropSpace || below >= rect.top;
      const popupWidth = width === "trigger" ? rect.width : width;
      const left = Math.min(
        rect.left,
        Math.max(
          VIEWPORT_MARGIN,
          window.innerWidth - popupWidth - VIEWPORT_MARGIN,
        ),
      );

      setStyle({
        position: "fixed",
        left: `${Math.round(left)}px`,
        width: `${Math.round(popupWidth)}px`,
        maxHeight: `${Math.round(Math.min(maxHeight, (dropDown ? below : rect.top) - VIEWPORT_MARGIN))}px`,
        ...(dropDown
          ? { top: `${Math.round(rect.bottom + 2)}px` }
          : { bottom: `${Math.round(window.innerHeight - rect.top + 2)}px` }),
        zIndex: 200,
      });
    };

    place();
    // A popup pinned to the screen no longer follows the control it belongs to,
    // so anything that could move that control closes it rather than leaving it
    // adrift. Scrolling inside the popup is not one of those things: it is
    // caught here too, since scroll events do not bubble and have to be
    // listened for in the capture phase.
    const onScroll = (event: Event) => {
      if (popupRef.current?.contains(event.target as Node)) return;
      onClose();
    };
    window.addEventListener("resize", onClose);
    window.addEventListener("scroll", onScroll, true);
    return () => {
      window.removeEventListener("resize", onClose);
      window.removeEventListener("scroll", onScroll, true);
    };
  }, [open, onClose, triggerRef, popupRef, width, maxHeight, minDropSpace]);

  useEffect(() => {
    if (!open) return;
    const onMouseDown = (event: MouseEvent) => {
      const target = event.target as Node;
      if (
        triggerRef.current?.contains(target) ||
        popupRef.current?.contains(target)
      ) {
        return;
      }
      onClose();
    };
    document.addEventListener("mousedown", onMouseDown);
    return () => document.removeEventListener("mousedown", onMouseDown);
  }, [open, onClose, triggerRef, popupRef]);

  return style;
}
