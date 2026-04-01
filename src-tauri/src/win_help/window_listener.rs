use std::{ffi::c_void, ptr::null_mut, sync::atomic::{AtomicU64, Ordering}, time::{SystemTime, UNIX_EPOCH}};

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
                DispatchMessageW, EnumWindows, GetMessageW, GetWindowTextW,
                GetWindowThreadProcessId, IsWindowVisible, LockSetForegroundWindow, LSFW_LOCK,
                LSFW_UNLOCK, SetForegroundWindow, TranslateMessage, EVENT_SYSTEM_FOREGROUND, MSG,
                WINEVENT_OUTOFCONTEXT,
            },
        },
    },
};

use crate::{
    commands::{get_daoc_pid, set_btui_active, set_daoc_active},
    constants::{HIDE_OVERLAYS_NAME, LAUNCHER_WINDOW_NAME, SHOW_ALL_ACTIVE_NAME},
    tray::hide_show,
    AppState, DAOCProcessId, APP_HANDLE,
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

/// Finds the main window for a given process ID and sets it as the foreground window.
pub fn set_foreground(process_id: u32) {
    if process_id == 0 {
        return;
    }
    let mut enum_data = EnumData {
        process_id,
        window_handle: None,
    };

    // Enumerate all top-level windows, passing our data struct to the callback
    unsafe {
        EnumWindows(
            Some(enum_window_callback),
            LPARAM(&mut enum_data as *mut _ as isize),
        )
        .ok();
    }

    // If we found a handle, try to set it to the foreground
    if let Some(hwnd) = enum_data.window_handle {
        log::debug!("Found game window with handle: {:?}", hwnd);
        if !unsafe { SetForegroundWindow(hwnd) }.as_bool() {
            log::error!("⚠️ Could not set foreground window. This can happen if another application has focus.");
        } else {
            log::debug!("✅ Game window set to foreground.");
        }
    } else {
        log::error!(
            "⚠️ Could not find a visible window for process ID {}.",
            process_id
        );
    }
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

    if window_title.contains("Dark Age of Camelot") {
        log::info!("Got game focus");
        // User went back to the game — release the lock so the game can hold
        // the foreground normally and BTUI overlays behave as expected.
        let _ = LockSetForegroundWindow(LSFW_UNLOCK);
        hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
        let state = app_handle().state::<AppState>();
        set_daoc_active(&true, state.clone());
        set_btui_active(&false, state.clone());
        return;
    }
    if window_title.contains("BTUI") {
        // A BTUI overlay window (map, craft, etc.) has focus. These are our
        // own process windows with always_on_top, so they stay visible
        // regardless. Hold the foreground lock so the game cannot
        // programmatically steal focus while the user is interacting with
        // an overlay — this also keeps the launcher visible if it was open.
        log::debug!("Got BTUI focus");
        let _ = LockSetForegroundWindow(LSFW_LOCK);
        let state = app_handle().state::<AppState>();
        set_daoc_active(&false, state.clone());
        set_btui_active(&true, state.clone());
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
        // HIDE_OVERLAYS uses minimize() (not hide()), so SHOW_ALL_ACTIVE
        // will correctly restore them when the user clicks back into the game.
        hide_show(HIDE_OVERLAYS_NAME, app_handle());
        let state = app_handle().state::<AppState>();
        set_daoc_active(&false, state.clone());
        set_btui_active(&false, state.clone());
        return;
    }
    // Some other, unrelated application got focus — release the lock and
    // minimize BTUI overlay windows, but leave the launcher untouched.
    // Guard: if SHOW_ALL_ACTIVE just restored overlays less than 500 ms ago,
    // this event is almost certainly a transient OS focus change caused by
    // the ALT+TAB switcher teardown or DWM cleanup — not a real app switch.
    // Suppress HIDE_OVERLAYS in that window to prevent an immediate re-hide.
    log::debug!("Got Other focus, hiding BTUI overlay windows");
    let _ = LockSetForegroundWindow(LSFW_UNLOCK);
    let elapsed = ms_since_overlays_shown();
    if elapsed < 500 {
        log::debug!("[OtherFocus] Suppressing HIDE_OVERLAYS — only {}ms since last show", elapsed);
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
        // Register the hook for the foreground window change event.
        let hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            None,
            Some(event_callback),
            0, // idProcess = 0 to listen to all processes
            0, // idThread = 0 to listen to all threads
            WINEVENT_OUTOFCONTEXT,
        ); // Use the ? operator to handle potential errors

        // The hook handle being 0 is considered invalid in recent windows-rs versions.
        if hook.0 == null_mut() {
            panic!("Failed to set event hook");
        }

        log::debug!("Listening for foreground window changes... (Press Ctrl+C to exit)");

        // A message loop is necessary for the hook to receive events.
        let mut msg = MSG::default();

        // GetMessageW returns BOOL, which can be checked with .as_bool()

        while GetMessageW(&mut msg, None, 0, 0).as_bool() {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        log::debug!("Stopping Listen for foreground window changes");
        // Unhook when the application exits (e.g., when the message loop terminates).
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
