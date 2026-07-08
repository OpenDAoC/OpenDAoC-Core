// src/btui/hooks/useBTUIInputFocus.ts
//
// Handles the WS_EX_NOACTIVATE focus-isolation protocol for BTUI overlay
// windows.
//
// Default state: every BTUI overlay runs with WS_EX_NOACTIVATE so the game
// keeps keyboard focus and audio priority at all times. Mouse clicks on the
// overlay still work normally.
//
// Input state: when the user clicks a text field this hook calls
// set_btui_input_focus(focused=true) → Rust removes WS_EX_NOACTIVATE and
// grants OS keyboard focus to the overlay so the user can type. When the
// field loses focus the hook calls set_btui_input_focus(focused=false) → Rust
// restores WS_EX_NOACTIVATE and returns keyboard focus to the game.
//
// A 50 ms debounce on blur prevents a redundant round-trip when the user
// Tabs between two inputs in the same window.

import { useEffect, useRef } from "react";
import { invoke } from "@tauri-apps/api/core";
import { isTauri } from "../../http/http";
import { supportsWindowsOverlayFocus } from "../../platform";

const BLUR_DEBOUNCE_MS = 0;

interface BTUIInputFocusOptions {
  stickyWithinWindow?: boolean;
}

/** Returns true for elements that require keyboard text input. */
function isTextInput(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) return false;

  const tag = target.tagName.toLowerCase();

  if (tag === "textarea") return true;
  if (target.getAttribute("contenteditable") === "true") return true;
  if (tag === "input") {
    const type = ((target as HTMLInputElement).type ?? "text").toLowerCase();
    // These types do not require free-form keyboard input.
    const nonText = new Set([
      "checkbox",
      "radio",
      "button",
      "submit",
      "reset",
      "hidden",
      "file",
      "image",
      "range",
      "color",
    ]);
    return !nonText.has(type);
  }

  return false;
}

/** Best-effort conversion of an event target to a concrete Element node. */
function asElement(target: EventTarget | null): Element | null {
  if (target instanceof Element) return target;
  if (target instanceof Node) return target.parentElement;
  return null;
}

/**
 * Mount this hook in every BTUI overlay window (via BTUIWindow) to
 * seamlessly hand keyboard focus to the overlay while the user is typing
 * and return it to the game the moment they stop.
 *
 * No-op outside of Tauri (browser dev mode).
 */
export function useBTUIInputFocus(options: BTUIInputFocusOptions = {}): void {
  // True when Rust has been told "input is active" (WS_EX_NOACTIVATE removed).
  const inputActiveRef = useRef(false);
  // Pending timeout id for the blur debounce.
  const blurTimerRef = useRef<number | null>(null);
  // True while a drag-region mousedown is in progress. During this window we
  // suppress focusout-driven deactivation so native window dragging cannot
  // trigger the SW_HIDE/SW_SHOWNA cycle in Rust.
  const dragSuppressRef = useRef(false);
  const dragMouseUpHandlerRef = useRef<((e: MouseEvent) => void) | null>(null);

  useEffect(() => {
    if (!isTauri || !supportsWindowsOverlayFocus()) return;

    const clearBlurTimer = () => {
      if (blurTimerRef.current !== null) {
        clearTimeout(blurTimerRef.current);
        blurTimerRef.current = null;
      }
    };

    const clearDragMouseUpHandler = () => {
      if (dragMouseUpHandlerRef.current) {
        document.removeEventListener(
          "mouseup",
          dragMouseUpHandlerRef.current,
          true,
        );
        dragMouseUpHandlerRef.current = null;
      }
    };

    const deactivateInput = (errorLabel: string) => {
      clearBlurTimer();
      if (!inputActiveRef.current) return;

      inputActiveRef.current = false;
      invoke("set_btui_input_focus", { focused: false }).catch((err) => {
        console.error(errorLabel, err);
      });
    };

    const activateInput = () => {
      clearBlurTimer();
      inputActiveRef.current = true;
      invoke("set_btui_input_focus", { focused: true }).catch((err) => {
        console.error("[BTUIInputFocus] activate failed:", err);
        inputActiveRef.current = false;
      });
    };

    const finishDragSuppression = () => {
      const wasSuppressed = dragSuppressRef.current;
      dragSuppressRef.current = false;
      clearDragMouseUpHandler();
      if (!wasSuppressed) return;
      if (options.stickyWithinWindow) return;
      if (!inputActiveRef.current) return;

      // If a text input is still focused after drag end, keep input mode on.
      if (isTextInput(document.activeElement)) return;

      deactivateInput("[BTUIInputFocus] deactivate-after-drag failed:");
    };

    const onFocusIn = (e: FocusEvent) => {
      if (!isTextInput(e.target)) return;

      // Cancel any pending deactivation – the keyboard stayed inside this
      // window (Tab between inputs). No extra IPC round-trip needed.
      clearBlurTimer();

      if (!inputActiveRef.current) {
        activateInput();
      }
    };

    const onFocusOut = (e: FocusEvent) => {
      if (!isTextInput(e.target)) return;

      // Dragging a native title region can blur the input transiently. Do not
      // deactivate during that transition.
      if (dragSuppressRef.current) {
        return;
      }

      if (options.stickyWithinWindow) {
        return;
      }

      // Blur to "nowhere" (relatedTarget=null) commonly happens when clicking
      // non-focusable UI like title bars. In that case onMouseDown handles
      // deactivation more reliably; skipping here avoids duplicate/conflicting
      // deactivate calls during drag starts.
      if (!e.relatedTarget) {
        return;
      }

      // Debounce: if focus moves to another text input within BLUR_DEBOUNCE_MS
      // the incoming focusin will cancel this timer and we skip the round-trip.
      clearBlurTimer();
      blurTimerRef.current = window.setTimeout(() => {
        blurTimerRef.current = null;
        deactivateInput("[BTUIInputFocus] deactivate failed:");
      }, BLUR_DEBOUNCE_MS);
    };

    // mousedown fires before blur/focusin. When the user clicks outside a text
    // field while input mode is active we deactivate immediately (cancel the
    // pending focusout timer) to avoid two back-to-back IPCs.
    const onMouseDown = (e: MouseEvent) => {
      const target = asElement(e.target);
      const isDragRegionClick = Boolean(
        target?.closest("[data-tauri-drag-region]"),
      );

      if (
        isDragRegionClick &&
        inputActiveRef.current &&
        !options.stickyWithinWindow
      ) {
        // Mark drag transition so focusout does not deactivate input mode
        // mid-drag, then reconcile on mouseup.
        clearBlurTimer();
        dragSuppressRef.current = true;
        clearDragMouseUpHandler();
        const onMouseUpCapture = () => {
          finishDragSuppression();
        };
        dragMouseUpHandlerRef.current = onMouseUpCapture;
        document.addEventListener("mouseup", onMouseUpCapture, true);
        return;
      }

      if (isTextInput(e.target)) {
        // Re-activate when the overlay lacks OS keyboard focus. This happens
        // after the user clicks the game window: Rust's window_listener runs
        // force_disable_input (restoring WS_EX_NOACTIVATE) but leaves the
        // frontend's inputActiveRef stale. Clicking back into the field does
        // not fire focusin (it is still the DOM activeElement), so without
        // this the overlay never regains keyboard focus and typing is broken.
        // WS_EX_NOACTIVATE prevents the click from activating the window, so
        // document.hasFocus() staying false is a reliable signal here.
        if (!inputActiveRef.current || !document.hasFocus()) {
          activateInput();
        }
        return;
      }
      if (!inputActiveRef.current) return;
      if (options.stickyWithinWindow) return;

      deactivateInput("[BTUIInputFocus] deactivate-on-click failed:");
    };

    // When the overlay loses OS focus (e.g. the user clicks the game window),
    // Rust's window_listener runs force_disable_input, restoring
    // WS_EX_NOACTIVATE and clearing INPUT_MODE_ACTIVE. Resync our local flag so
    // the next click on a text field re-activates input mode instead of being
    // suppressed as redundant. Skipped mid-drag so native title-bar dragging
    // (which can transiently blur) does not clobber the drag reconciliation.
    const onWindowBlur = () => {
      if (dragSuppressRef.current) return;
      clearBlurTimer();
      inputActiveRef.current = false;
    };

    // Use the bubbling focusin/focusout events so a single listener on
    // document covers all inputs, including dynamically added ones.
    document.addEventListener("mousedown", onMouseDown);
    document.addEventListener("focusin", onFocusIn);
    document.addEventListener("focusout", onFocusOut);
    window.addEventListener("blur", onWindowBlur);

    return () => {
      document.removeEventListener("mousedown", onMouseDown);
      document.removeEventListener("focusin", onFocusIn);
      document.removeEventListener("focusout", onFocusOut);
      window.removeEventListener("blur", onWindowBlur);
      clearBlurTimer();
      dragSuppressRef.current = false;
      clearDragMouseUpHandler();

      // If unmounting while an input is active, restore game focus
      // so the game is never permanently stuck without keyboard.
      if (inputActiveRef.current) {
        deactivateInput("[BTUIInputFocus] deactivate-on-unmount failed:");
      }
    };
  }, [options.stickyWithinWindow]);
}
