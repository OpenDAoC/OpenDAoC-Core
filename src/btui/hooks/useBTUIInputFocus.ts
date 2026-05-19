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

  useEffect(() => {
    if (!isTauri || !supportsWindowsOverlayFocus()) return;

    const clearBlurTimer = () => {
      if (blurTimerRef.current !== null) {
        clearTimeout(blurTimerRef.current);
        blurTimerRef.current = null;
      }
    };

    const onFocusIn = (e: FocusEvent) => {
      if (!isTextInput(e.target)) return;

      // Cancel any pending deactivation – the keyboard stayed inside this
      // window (Tab between inputs). No extra IPC round-trip needed.
      clearBlurTimer();

      if (!inputActiveRef.current) {
        inputActiveRef.current = true;
        invoke("set_btui_input_focus", { focused: true }).catch((err) => {
          console.error("[BTUIInputFocus] activate failed:", err);
          inputActiveRef.current = false;
        });
      }
    };

    const onFocusOut = (e: FocusEvent) => {
      if (!isTextInput(e.target)) return;

      if (options.stickyWithinWindow) {
        return;
      }

      // Debounce: if focus moves to another text input within BLUR_DEBOUNCE_MS
      // the incoming focusin will cancel this timer and we skip the round-trip.
      clearBlurTimer();
      blurTimerRef.current = window.setTimeout(() => {
        blurTimerRef.current = null;
        if (inputActiveRef.current) {
          inputActiveRef.current = false;
          invoke("set_btui_input_focus", { focused: false }).catch((err) => {
            console.error("[BTUIInputFocus] deactivate failed:", err);
          });
        }
      }, BLUR_DEBOUNCE_MS);
    };

    // mousedown fires before blur/focusin. When the user clicks outside a text
    // field while input mode is active we deactivate immediately (cancel the
    // pending focusout timer) to avoid two back-to-back IPCs.
    const onMouseDown = (e: MouseEvent) => {
      if (isTextInput(e.target)) return;
      if (!inputActiveRef.current) return;
      if (options.stickyWithinWindow) return;

      clearBlurTimer();
      inputActiveRef.current = false;
      invoke("set_btui_input_focus", { focused: false }).catch((err) => {
        console.error("[BTUIInputFocus] deactivate-on-click failed:", err);
      });
    };

    // Use the bubbling focusin/focusout events so a single listener on
    // document covers all inputs, including dynamically added ones.
    document.addEventListener("mousedown", onMouseDown);
    document.addEventListener("focusin", onFocusIn);
    document.addEventListener("focusout", onFocusOut);

    return () => {
      document.removeEventListener("mousedown", onMouseDown);
      document.removeEventListener("focusin", onFocusIn);
      document.removeEventListener("focusout", onFocusOut);
      clearBlurTimer();

      // If unmounting while an input is active, restore game focus
      // so the game is never permanently stuck without keyboard.
      if (inputActiveRef.current) {
        inputActiveRef.current = false;
        invoke("set_btui_input_focus", { focused: false }).catch(() => {});
      }
    };
  }, [options.stickyWithinWindow]);
}
