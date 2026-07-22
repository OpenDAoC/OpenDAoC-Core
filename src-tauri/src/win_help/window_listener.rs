use std::{
    ffi::c_void,
    ptr::null_mut,
    sync::atomic::{AtomicU64, Ordering},
    time::{SystemTime, UNIX_EPOCH},
};

use tauri::{AppHandle, Manager};
use windows::{
    core::{w, BOOL, HSTRING},
    Win32::{
        Foundation::{HWND, LPARAM},
        Storage::FileSystem::{
            GetFileVersionInfoSizeW, GetFileVersionInfoW, VerQueryValueW, VS_FIXEDFILEINFO,
        },
        UI::{
            Accessibility::{SetWinEventHook, UnhookWinEvent, HWINEVENTHOOK},
            WindowsAndMessaging::{
                DispatchMessageW, EnumWindows, GetForegroundWindow, GetMessageW, GetWindowTextW,
                GetWindowThreadProcessId, IsWindowVisible, LockSetForegroundWindow,
                SetForegroundWindow, SystemParametersInfoW, TranslateMessage,
                EVENT_SYSTEM_FOREGROUND, LSFW_LOCK, LSFW_UNLOCK, MSG, SPI_SETFOREGROUNDLOCKTIMEOUT,
                SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS, WINEVENT_OUTOFCONTEXT,
            },
        },
    },
};

use crate::{
    commands::{get_daoc_pid, get_keep_btui_visible_on_blur, set_btui_active, set_daoc_active},
    constants::{HIDE_OVERLAYS_NAME, LAUNCHER_WINDOW_NAME, SHOW_ALL_ACTIVE_NAME},
    tray::{hide_floating_ui_overlay, hide_show},
    AppState, ConfigState, DAOCProcessId, APP_HANDLE,
};
use anyhow::{anyhow, Error};

/// Timestamp (ms since UNIX epoch) of the last time SHOW_ALL_ACTIVE successfully
/// showed overlay windows. Used to debounce transient "Other" focus events that
/// fire right after ALT+TAB completes (task switcher teardown, DWM updates, etc.)
/// which would otherwise call HIDE_OVERLAYS and immediately re-hide the windows.
static OVERLAYS_LAST_SHOWN_MS: AtomicU64 = AtomicU64::new(0);

/// Called by tray::hide_show(SHOW_ALL_ACTIVE_NAME) when it actually restores
/// at least one overlay window. Records the current wall-clock time so the
/// "Other" branch in event_callback can ignore transient focus events.
pub fn note_overlays_shown() {
    let ms = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as u64)
        .unwrap_or(0);
    OVERLAYS_LAST_SHOWN_MS.store(ms, Ordering::Relaxed);
}

fn ms_since_overlays_shown() -> u64 {
    let stored = OVERLAYS_LAST_SHOWN_MS.load(Ordering::Relaxed);
    if stored == 0 {
        return u64::MAX;
    }
    let now = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as u64)
        .unwrap_or(0);
    now.saturating_sub(stored)
}

fn app_handle<'a>() -> &'a AppHandle {
    APP_HANDLE.get().unwrap()
}

fn should_keep_btui_visible_on_blur() -> bool {
    get_keep_btui_visible_on_blur(app_handle().state::<ConfigState>())
}

fn is_game_process(window_process_id: u32, game_process_id: u32) -> bool {
    game_process_id != 0 && window_process_id == game_process_id
}

fn is_game_window(hwnd: HWND, game_process_id: u32) -> bool {
    let mut window_process_id = 0;
    unsafe { GetWindowThreadProcessId(hwnd, Some(&mut window_process_id)) };
    is_game_process(window_process_id, game_process_id)
}

#[cfg(test)]
mod tests {
    use super::is_game_process;

    #[test]
    fn only_the_tracked_process_is_the_game() {
        assert!(is_game_process(42, 42));
        assert!(!is_game_process(41, 42));
        assert!(!is_game_process(42, 0));
    }
}

struct EnumData {
    process_id: u32,
    window_handle: Option<HWND>,
}

/// Callback function for EnumWindows. It checks if a window belongs to our process.
extern "system" fn enum_window_callback(hwnd: HWND, lparam: LPARAM) -> BOOL {
    let enum_data = unsafe { &mut *(lparam.0 as *mut EnumData) };
    let mut window_process_id: u32 = 0;

    // Get the process ID for the given window handle
    unsafe { GetWindowThreadProcessId(hwnd, Some(&mut window_process_id)) };

    // If the PID matches and the window is visible, we've found our window.
    if window_process_id == enum_data.process_id && unsafe { IsWindowVisible(hwnd) }.as_bool() {
        enum_data.window_handle = Some(hwnd);
        return BOOL(0); // Stop enumerating
    }

    BOOL(1) // Continue enumerating
}

/// Give keyboard focus to the main visible window of `process_id`.
///
/// Works from any thread including Tokio worker threads because
/// `set_foreground_hook` sets `SPI_SETFOREGROUNDLOCKTIMEOUT` to 0 at startup,
/// which disables Windows' foreground-steal protection for the session.
/// This is standard practice for overlay applications.
pub fn set_foreground(process_id: u32) {
    if process_id == 0 {
        return;
    }
    let mut enum_data = EnumData {
        process_id,
        window_handle: None,
    };
    unsafe {
        EnumWindows(
            Some(enum_window_callback),
            LPARAM(&mut enum_data as *mut _ as isize),
        )
        .ok();
    }
    if let Some(hwnd) = enum_data.window_handle {
        log::debug!(
            "[set_foreground] Setting game window {:?} as foreground",
            hwnd
        );
        if !unsafe { SetForegroundWindow(hwnd) }.as_bool() {
            log::warn!("[set_foreground] SetForegroundWindow returned false");
        }
    } else {
        log::warn!(
            "[set_foreground] No visible window found for PID {}",
            process_id
        );
    }
}

pub fn is_process_foreground(process_id: u32) -> bool {
    if process_id == 0 {
        return false;
    }

    let hwnd = unsafe { GetForegroundWindow() };
    if hwnd.0.is_null() {
        return false;
    }

    let mut foreground_pid: u32 = 0;
    unsafe { GetWindowThreadProcessId(hwnd, Some(&mut foreground_pid)) };
    foreground_pid == process_id
}

/// This is the callback function that will be executed on the event.
/// It now also retrieves and prints the title of the new foreground window.
unsafe extern "system" fn event_callback(
    h_win_event_hook: HWINEVENTHOOK,
    _event: u32,
    hwnd: HWND,
    _id_object: i32,
    _id_child: i32,
    _id_event_thread: u32,
    _dwms_event_time: u32,
) {
    let pid = get_daoc_pid(app_handle().state::<DAOCProcessId>());
    log::info!("Current pid is {}", pid);
    if pid == 0 {
        log::info!("DAOC has exited, showing launcher and disabling hook");
        hide_show(HIDE_OVERLAYS_NAME, app_handle());
        let state = app_handle().state::<AppState>();
        set_daoc_active(&false, state.clone());
        set_btui_active(&false, state.clone());
        // Release any foreground lock before showing the launcher so its
        // own SetForegroundWindow call is not blocked.
        let _ = LockSetForegroundWindow(LSFW_UNLOCK);
        hide_show(LAUNCHER_WINDOW_NAME, &app_handle());
        UnhookWinEvent(h_win_event_hook);
        return;
    }
    // Create a buffer to hold the window title.
    // Windows API uses wide characters (u16), so we create a Vec<u16>.
    // We pre-allocate a reasonable size. 512 characters should be plenty.
    let mut title_buffer: Vec<u16> = vec![0; 512];

    // Call GetWindowTextW to get the window's title.
    // It returns the number of characters copied, not including the null terminator.
    let title_length = GetWindowTextW(hwnd, title_buffer.as_mut());

    let window_title = if title_length > 0 {
        // If the title was successfully retrieved, convert the buffer to a Rust String.
        // We use from_utf16_lossy to handle potential encoding issues gracefully.
        String::from_utf16_lossy(&title_buffer[..title_length as usize])
    } else {
        // If the title length is 0, there is no title or an error occurred.
        String::from("[No Title]")
    };

    // The title is only diagnostic data. It is not a reliable game identifier:
    // browser tabs, search results, and Explorer folders can all contain the
    // game's title. The tracked DAoC process ID is the authoritative signal.
    if is_game_window(hwnd, pid) {
        log::info!("Got game focus");
        // If a BTUI text-input was active when the game regained focus
        // (e.g. Alt+Tab, direct click on game), clean up immediately so
        // WS_EX_NOACTIVATE is restored on the BTUI window.
        crate::win_help::overlay_focus::force_disable_input();
        // Clear the focus-restore guard so the "Other" branch can react
        // normally to future focus changes.
        crate::win_help::overlay_focus::finish_focus_restore();
        // User went back to the game — release the lock so the game can hold
        // the foreground normally and BTUI overlays behave as expected.
        let _ = LockSetForegroundWindow(LSFW_UNLOCK);
        // Minimize the launcher so it cannot receive stray focus events while
        // the user is playing. In the normal launch flow run_command() calls
        // window.minimize() before the hook starts, so the launcher is already
        // minimised. When the launcher is restarted with the game already
        // running the launcher is visible; without this call it sits in the
        // Z-order and Windows may transiently route focus through it (DWM
        // cleanup, shell notifications, etc.), firing EVENT("Blackthorn
        // Launcher") → HIDE_OVERLAYS and causing overlays to vanish.
        // minimize() on an already-minimised window is a no-op, so this is
        // safe for both code paths.
        if let Some(launcher) = app_handle().get_webview_window("launcher") {
            let _ = launcher.minimize();
        }

        // If the left mouse button is still held at this moment the click
        // that returned focus to the game is still in progress.  Showing
        // BTUI windows now would make them appear under the cursor while
        // LMB is held, causing subsequent MOUSEMOVE/LBUTTONUP events to be
        // split between the BTUI window and the game ("buggy camera" bug).
        // Wait for LMB release first, then re-show.
        use windows::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON};
        let lmb_held = GetAsyncKeyState(i32::from(VK_LBUTTON.0)) < 0;
        if lmb_held {
            log::debug!("[Listener] LMB held on game-focus — deferring BTUI re-show until release");
            let handle = app_handle().clone();
            tauri::async_runtime::spawn(async move {
                // Poll up to 2 s (100 × 20 ms) for LMB release.
                for _ in 0..100u8 {
                    tokio::time::sleep(std::time::Duration::from_millis(20)).await;
                    if unsafe { GetAsyncKeyState(i32::from(VK_LBUTTON.0)) } >= 0 {
                        break;
                    }
                }
                // Guard: only re-show overlays if the game process still owns
                // the foreground window at this moment.  The user may have
                // switched to another app (VSCode, etc.) between the game
                // gaining focus and LMB being released.  Without this check,
                // SHOW_ALL_ACTIVE would (a) flash the overlays briefly and
                // (b) call set_foreground(game_pid) which steals keyboard
                // focus back from whatever the user intentionally switched to.
                let game_pid = get_daoc_pid(handle.state::<DAOCProcessId>());
                let fg_is_game = unsafe {
                    let fg_hwnd = GetForegroundWindow();
                    let mut fg_pid: u32 = 0;
                    GetWindowThreadProcessId(fg_hwnd, Some(&mut fg_pid));
                    fg_pid == game_pid && game_pid != 0
                };
                if !fg_is_game {
                    log::debug!("[Listener] LMB-deferred task: game no longer foreground — aborting re-show");
                    return;
                }
                hide_show(SHOW_ALL_ACTIVE_NAME, &handle);
            });
        } else {
            hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
        }

        let state = app_handle().state::<AppState>();
        set_daoc_active(&true, state.clone());
        set_btui_active(&false, state.clone());
        return;
    }
    // The floating UI position editor is intentionally interactive. Unlike
    // normal BTUI overlays, it must be allowed to take focus so its webview
    // can receive pointer events for dragging and saving. Keep this check
    // before the generic BTUI focus-return path below.
    if window_title.contains("FloatingUiPositionEditor")
        || window_title.contains("Floating UI Position Editor")
    {
        log::debug!("[Listener] Floating UI position editor has focus");
        // The editor must stay interactive for dragging and saving, so do not
        // apply the foreground lock here. That lock interferes with native
        // window drag activation on Windows.
        let _ = LockSetForegroundWindow(LSFW_UNLOCK);
        return;
    }
    if window_title.contains("BTUI") {
        // With WS_EX_NOACTIVATE set on all BTUI windows this branch only
        // fires when enable_input explicitly called SetForegroundWindow to
        // let the user type in a text field.
        if crate::win_help::overlay_focus::is_input_mode_active() {
            // Legitimate focus: user is typing in a BTUI input field.
            // Mark both btui AND daoc as active so the overlay content stays
            // visible and mouse-interactive in the frontend while the user types.
            log::debug!("[Listener] BTUI keyboard-input mode active — keeping focus");
            let state = app_handle().state::<AppState>();
            set_btui_active(&true, state.clone());
            // Keep daoc=true: overlay content visibility depends on this flag.
            set_daoc_active(&true, state.clone());
        } else if crate::win_help::overlay_focus::is_drag_mode_active() {
            // The user is Shift-dragging this overlay. Windows runs the move in
            // a modal loop that only survives while the window keeps the
            // foreground, so returning focus to the game here would cancel the
            // drag before it moved a pixel — the same reason the Floating UI
            // position editor is exempted above.
            log::debug!("[Listener] BTUI Shift-drag in progress — leaving focus alone");
            let _ = LockSetForegroundWindow(LSFW_UNLOCK);
        } else {
            // Unexpected focus gain (WS_EX_NOACTIVATE should normally prevent
            // this).  Return focus to the game immediately without a state change.
            log::debug!("[Listener] BTUI got unexpected focus — returning to game");
            let _ = LockSetForegroundWindow(LSFW_UNLOCK);
            set_foreground(pid);
        }
        return;
    }
    if window_title.contains("Blackthorn Launcher") {
        // Launcher gained focus (e.g. via ALT+TAB or taskbar click). Lock
        // SetForegroundWindow so the game cannot programmatically reclaim
        // focus ~0.5 s later. User-initiated focus changes bypass this lock.
        log::debug!("Got Launcher focus");
        let _ = LockSetForegroundWindow(LSFW_LOCK);
        // Hide all BTUI overlay windows when the launcher gets focus.
        // They are always_on_top and would otherwise float on top of the
        // launcher, making it appear as if the launcher is not visible.
        if should_keep_btui_visible_on_blur() {
            log::debug!(
                "[Listener] Keeping BTUI overlay windows visible while launcher is focused"
            );
            hide_floating_ui_overlay(app_handle());
        } else {
            hide_show(HIDE_OVERLAYS_NAME, app_handle());
        }
        let state = app_handle().state::<AppState>();
        set_daoc_active(&false, state.clone());
        set_btui_active(&false, state.clone());
        return;
    }
    // Some other, unrelated application got focus — release the lock and
    // hide BTUI overlay windows, but leave the launcher untouched.
    // Guard: if SHOW_ALL_ACTIVE just restored overlays less than 500 ms ago,
    // this event is almost certainly a transient OS focus change caused by
    // the ALT+TAB switcher teardown or DWM cleanup — not a real app switch.
    // Suppress HIDE_OVERLAYS in that window to prevent an immediate re-hide.
    log::debug!("Got Other focus, hiding BTUI overlay windows");
    let _ = LockSetForegroundWindow(LSFW_UNLOCK);
    // Suppress HIDE_OVERLAYS during the SW_HIDE → SW_SHOWNA → set_foreground
    // transition in set_btui_input_focus. SW_HIDE momentarily makes some other
    // window active, firing this "Other" branch, but the game is about to
    // become foreground on the very next event. Hiding overlays here would
    // cause a visible flicker as they get immediately re-shown.
    if crate::win_help::overlay_focus::is_focus_restore_in_progress() {
        log::debug!("[OtherFocus] Suppressing HIDE_OVERLAYS — focus restore in progress");
        return;
    }
    let elapsed = ms_since_overlays_shown();
    if elapsed < 500 {
        log::debug!(
            "[OtherFocus] Suppressing HIDE_OVERLAYS — only {}ms since last show",
            elapsed
        );
        return;
    }
    if should_keep_btui_visible_on_blur() {
        log::debug!("[OtherFocus] Keeping BTUI overlay windows visible by launcher setting");
        hide_floating_ui_overlay(app_handle());
        return;
    }
    hide_show(HIDE_OVERLAYS_NAME, app_handle());
    log::debug!(
        "Foreground window changed to: HWND({:?}) - Title: {}",
        hwnd.0,
        window_title
    );
}

pub fn set_foreground_hook() {
    unsafe {
        // Disable the foreground-lock timeout for this Windows session.
        // By default Windows prevents background processes from calling
        // SetForegroundWindow (to stop focus-stealing). Setting the timeout to
        // 0 makes the lock expire immediately, allowing any process to set the
        // foreground window. This is the standard approach used by overlay
        // applications (AutoHotkey, game overlays, etc.).
        // The change is memory-only (no SPIF_UPDATEINIFILE) so it does not
        // persist to the registry and resets on the next Windows session.
        let _ = SystemParametersInfoW(
            SPI_SETFOREGROUNDLOCKTIMEOUT,
            0,
            None,
            SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS(0),
        );

        // Register the hook for the foreground window change event.
        let hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            None,
            Some(event_callback),
            0,
            0,
            WINEVENT_OUTOFCONTEXT,
        );

        if hook.0 == null_mut() {
            panic!("Failed to set event hook");
        }

        log::debug!("Listening for foreground window changes...");

        let mut msg = MSG::default();
        while GetMessageW(&mut msg, None, 0, 0).as_bool() {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        log::debug!("Stopping listen for foreground window changes");
        UnhookWinEvent(hook);
    }
}

pub fn get_file_version(path: String) -> anyhow::Result<String, Error> {
    let file_path = &HSTRING::from(path);
    let version_size = unsafe { GetFileVersionInfoSizeW(file_path, None) };
    if version_size == 0 {
        return Err(anyhow!("Could not obtain file version size."));
    }

    let mut version_data = vec![0u8; version_size as usize];

    unsafe {
        GetFileVersionInfoW(
            file_path,
            Some(0), // This handle is ignored, must be 0
            version_size,
            version_data.as_mut_ptr() as *mut c_void,
        )?;
    }

    // 5. Query for the root version block to get the fixed file info.
    let mut buffer: *mut c_void = std::ptr::null_mut();
    let mut size = 0;

    unsafe {
        VerQueryValueW(
            version_data.as_ptr() as *const c_void,
            w!("\\"),
            &mut buffer,
            &mut size,
        )
        .unwrap();
    };

    if size > 0 {
        // Cast the buffer to the VS_FIXEDFILEINFO struct.
        let ver_info = unsafe { &*(buffer as *const VS_FIXEDFILEINFO) };

        // Check the signature to ensure the data is valid.
        if ver_info.dwSignature == 0xFEEF04BD {
            let major = (ver_info.dwFileVersionMS >> 16) & 0xFFFF;
            let minor = ver_info.dwFileVersionMS & 0xFFFF;
            let patch = (ver_info.dwFileVersionLS >> 16) & 0xFFFF;
            let build = ver_info.dwFileVersionLS & 0xFFFF;

            log::debug!("File Version: {}.{}.{}.{}", major, minor, patch, build);
            Ok(format!("{}.{}.{}.{}", major, minor, patch, build))
        } else {
            log::debug!("Invalid version signature.");
            Err(anyhow!("Invalid version signature."))
        }
    } else {
        log::debug!("Could not find version information block.");
        Err(anyhow!("Could not find version information block."))
    }
}
