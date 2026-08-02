//! Keyboard-focus isolation helpers for BTUI overlay windows.
//!
//! BTUI overlays are created with `WS_EX_NOACTIVATE` so that mouse clicks on
//! them never steal keyboard focus or audio priority from the DAoC game window.
//! When the user clicks a text field inside an overlay the frontend calls the
//! `set_btui_input_focus` Tauri command, which uses these helpers to
//! temporarily remove `WS_EX_NOACTIVATE` (enabling normal keyboard input) and
//! then restore it once the user leaves the field.
//!
//! ## Normal interaction (no input field focused)
//!
//! - All BTUI windows carry `WS_EX_NOACTIVATE`: mouse clicks are delivered
//!   to the webview as usual but the OS never changes the active (keyboard)
//!   window. The game retains keyboard focus and audio priority at all times.
//!
//! ## Input-field focus handshake
//!
//! 1. User clicks a BTUI text field  →  TS `focusin` fires  →
//!    `set_btui_input_focus(focused=true)` Tauri command  →  `enable_input`:
//!    flag set, `WS_EX_NOACTIVATE` removed, overlay brought to foreground.
//! 2. `window_listener` sees BTUI gaining foreground. Checks
//!    `is_input_mode_active()`: `true` → leave it alone, user is typing.
//! 3. User leaves the field  →  TS `focusout` fires  →
//!    `set_btui_input_focus(focused=false)`  →  `disable_input`:
//!    flag cleared, `WS_EX_NOACTIVATE` restored, game gets focus back.
//!
//! ## Emergency cleanup
//!
//! If the game window gains foreground while input mode is still active
//! (e.g. user Alt+Tab'd), `window_listener` calls `force_disable_input` which
//! clears the flag and restores `WS_EX_NOACTIVATE` without needing to go
//! through the frontend.

use std::sync::atomic::{AtomicBool, AtomicIsize, AtomicUsize, Ordering};

use windows::Win32::{
    Foundation::HWND,
    UI::WindowsAndMessaging::{
        GetWindowLongPtrW, SetForegroundWindow, SetWindowLongPtrW, GWL_EXSTYLE,
        WS_EX_NOACTIVATE, WS_EX_TRANSPARENT,
    },
};

/// `true` while a BTUI overlay has `WS_EX_NOACTIVATE` stripped and the user
/// is actively typing in an input field.
static INPUT_MODE_ACTIVE: AtomicBool = AtomicBool::new(false);

/// Raw HWND (`isize`) of the BTUI window that currently has `WS_EX_NOACTIVATE`
/// stripped. Zero means no window is in input mode. Used by
/// `force_disable_input` to restore the style without needing a parameter.
static INPUT_HWND: AtomicIsize = AtomicIsize::new(0);

/// How many BTUI overlay drags are currently in progress.
///
/// Windows moves a window through a modal drag loop that only runs while that
/// window keeps the foreground. `window_listener` normally hands the foreground
/// straight back to the game whenever a BTUI window gains it, which cancels the
/// drag before it starts — the same reason the Floating UI position editor is
/// exempted there. A non-zero count marks the drag as legitimate so the listener
/// leaves the foreground alone until the mouse button is released.
///
/// This is a count rather than a flag because a single mouse press can register
/// more than one drag, and each registration gets its own release watchdog. With
/// a flag, the first watchdog to see the button come up cleared it for every
/// other drag still running, which let a queued window-state save walk into a
/// live modal loop and deadlock the app.
static DRAG_MODE_DEPTH: AtomicUsize = AtomicUsize::new(0);

// ---------------------------------------------------------------------------
// Public API
// ---------------------------------------------------------------------------

/// Returns `true` if a BTUI overlay is currently in keyboard-input mode
/// (`WS_EX_NOACTIVATE` stripped so the user can type).
#[inline]
pub fn is_input_mode_active() -> bool {
    INPUT_MODE_ACTIVE.load(Ordering::Acquire)
}

/// Returns `true` while at least one drag of a BTUI overlay is in progress.
#[inline]
pub fn is_drag_mode_active() -> bool {
    DRAG_MODE_DEPTH.load(Ordering::Acquire) > 0
}

/// Register the start of a drag. Every call must be paired with exactly one
/// `end_drag_mode`.
#[inline]
pub fn begin_drag_mode() {
    DRAG_MODE_DEPTH.fetch_add(1, Ordering::AcqRel);
}

/// Register the end of a drag. Saturates at zero so an unpaired call can never
/// wrap the count into a state that reads as "drag forever in progress".
#[inline]
pub fn end_drag_mode() {
    let _ = DRAG_MODE_DEPTH.fetch_update(Ordering::AcqRel, Ordering::Acquire, |depth| {
        Some(depth.saturating_sub(1))
    });
}

/// Apply `WS_EX_NOACTIVATE` to a freshly created BTUI overlay window.
///
/// Accepts the raw HWND value as `isize` so callers that obtain the handle
/// from a different version of the `windows` crate (e.g. tauri's transitive
/// dependency) can pass `hwnd.0 as isize` without a type-mismatch error.
///
/// After this call, mouse clicks on the window are delivered to the webview
/// normally but the OS never changes the active (foreground + keyboard)
/// window, so the game retains keyboard focus and audio priority.
pub unsafe fn apply_noactivate(raw_hwnd: isize) {
    let hwnd = HWND(raw_hwnd as _);
    let style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
    SetWindowLongPtrW(hwnd, GWL_EXSTYLE, style | (WS_EX_NOACTIVATE.0 as isize));
}

/// Make a special-purpose overlay window fully hit-testable. Some Windows
/// overlay styles retain `WS_EX_TRANSPARENT` even after Tauri's
/// `set_ignore_cursor_events(false)` call. The position editor is interactive,
/// so clear both click-through styles after the native window is shown.
pub unsafe fn make_interactive(raw_hwnd: isize) {
    let hwnd = HWND(raw_hwnd as _);
    let style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
    SetWindowLongPtrW(
        hwnd,
        GWL_EXSTYLE,
        style & !(WS_EX_NOACTIVATE.0 as isize) & !(WS_EX_TRANSPARENT.0 as isize),
    );
}

/// Remove `WS_EX_NOACTIVATE` from the window identified by `raw_hwnd`, record
/// it as the active input window, and bring it to the foreground so the user
/// can type.  Accepts the raw HWND value as `isize` — pass `hwnd.0 as isize`.
///
/// Sets `INPUT_MODE_ACTIVE` — checked by `window_listener` to distinguish a
/// legitimate keyboard-input focus from an unexpected focus gain.
pub unsafe fn enable_input(raw_hwnd: isize) {
    let hwnd = HWND(raw_hwnd as _);
    INPUT_HWND.store(raw_hwnd, Ordering::Release);
    INPUT_MODE_ACTIVE.store(true, Ordering::Release);
    let style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
    SetWindowLongPtrW(hwnd, GWL_EXSTYLE, style & !(WS_EX_NOACTIVATE.0 as isize));
    let _ = SetForegroundWindow(hwnd);
}

/// Restore `WS_EX_NOACTIVATE` on the window identified by `raw_hwnd` and
/// clear `INPUT_MODE_ACTIVE`. The caller is responsible for returning focus
/// to the game (via `window_listener::set_foreground`) after this call.
pub unsafe fn disable_input(raw_hwnd: isize) {
    let hwnd = HWND(raw_hwnd as _);
    let style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
    SetWindowLongPtrW(hwnd, GWL_EXSTYLE, style | (WS_EX_NOACTIVATE.0 as isize));
    INPUT_MODE_ACTIVE.store(false, Ordering::Release);
    INPUT_HWND.store(0, Ordering::Release);
}

/// Emergency cleanup: return focus to `game_pid`, restore `WS_EX_NOACTIVATE`,
/// and clear `INPUT_MODE_ACTIVE` — without needing the BTUI HWND passed in.
///
/// Called by `window_listener::event_callback` when the game window regains
/// the foreground while input mode is still active (e.g. Alt+Tab).
/// In that case the game already has focus so `give_focus_to_pid` is a no-op,
/// but we still need to restore the style and clear the flag.
pub unsafe fn force_disable_input() {
    let raw = INPUT_HWND.swap(0, Ordering::AcqRel);
    INPUT_MODE_ACTIVE.store(false, Ordering::Release);
    if raw != 0 {
        let hwnd = HWND(raw as _);
        let style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        SetWindowLongPtrW(hwnd, GWL_EXSTYLE, style | (WS_EX_NOACTIVATE.0 as isize));
    }
}

/// Set to `true` for the duration of the SW_HIDE → SW_SHOWNA → set_foreground
/// sequence in `set_btui_input_focus`. Prevents `event_callback`'s "Other"
/// branch from calling HIDE_OVERLAYS on the spurious focus event that
/// SW_HIDE produces before the game window has become foreground.
static FOCUS_RESTORE_IN_PROGRESS: AtomicBool = AtomicBool::new(false);

pub fn start_focus_restore() {
    FOCUS_RESTORE_IN_PROGRESS.store(true, Ordering::Release);
}

pub fn finish_focus_restore() {
    FOCUS_RESTORE_IN_PROGRESS.store(false, Ordering::Release);
}

pub fn is_focus_restore_in_progress() -> bool {
    FOCUS_RESTORE_IN_PROGRESS.load(Ordering::Acquire)
}
