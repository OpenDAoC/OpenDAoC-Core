//! src/main.rs
use crate::commands::{get_daoc_pid, set_daoc_pid};
use crate::constants::{HIDE_ALL_NAME, SHOW_ALL_ACTIVE_NAME};
use crate::tray::hide_show;
use crate::win_help::patcher;
use crate::{AppState, DAOCProcessId, APP_HANDLE};
use anyhow::anyhow;

use anyhow::{Error, Result};

use futures_util::future::ok;
use futures_util::FutureExt;
use serde::Deserialize;
use std::collections::HashMap;
use std::ffi::{c_void, OsStr};

use std::os::windows::ffi::OsStrExt;
use std::path::Path;
use std::ptr::null_mut;
use std::thread;
use std::time::{Duration, Instant};
use tauri::async_runtime::block_on;
use tauri::{AppHandle, Manager, State};
use windows::core::{w, BOOL, HSTRING, PCWSTR, PWSTR};
use windows::Win32::Foundation::{CloseHandle, HWND, LPARAM};
use windows::Win32::Storage::FileSystem::{
    GetFileVersionInfoSizeW, GetFileVersionInfoW, VerQueryValueW, VS_FIXEDFILEINFO,
};
use windows::Win32::System::Threading::{
    CreateProcessW, ResumeThread, WaitForSingleObject, PROCESS_CREATION_FLAGS, PROCESS_INFORMATION,
    STARTUPINFOW,
};
use windows::Win32::UI::Accessibility::{SetWinEventHook, UnhookWinEvent, HWINEVENTHOOK};
use windows::Win32::UI::Input::KeyboardAndMouse::SetActiveWindow;
use windows::Win32::UI::WindowsAndMessaging::{
    DispatchMessageW, EnumWindows, GetMessageW, GetWindowTextW, GetWindowThreadProcessId,
    IsWindowVisible, SetForegroundWindow, TranslateMessage, EVENT_SYSTEM_FOREGROUND, MSG,
    WINEVENT_OUTOFCONTEXT,
};

pub struct DaocArgs {
    /// Full path to the game1127.dll file.
    pub game_path: String,

    /// Server IP address.
    pub ip: String,

    /// Server port.
    pub port: u16,

    /// Account name.
    pub account: String,

    pub password: String,

    /// (Optional) Character name.
    pub character: Option<String>,

    /// (Optional) Realm name.
    pub realm: Option<String>,

    pub char_patch: Vec<String>,
    pub button_patch: Vec<String>,
}

#[derive(Deserialize)]
struct MemPatches {
    patch: Vec<String>,
}

struct Patch {
    offset: usize,
    op: Vec<u8>,
    description: String,
}

fn app_handle<'a>() -> &'a AppHandle {
    APP_HANDLE.get().unwrap()
}

pub fn start_daoc(
    args: DaocArgs,
    daoc_state: State<DAOCProcessId>,
) -> Result<(), Box<dyn std::error::Error>> {
    // 1. Prepare process information and arguments
    let path = Path::new(&args.game_path);
    let working_dir = path.parent().unwrap_or_else(|| Path::new("."));

    let mut si = STARTUPINFOW::default();
    si.cb = std::mem::size_of::<STARTUPINFOW>() as u32;
    let mut pi = PROCESS_INFORMATION::default();

    let game_args = format!(
        "{} {} 42 {} {} {} {}",
        args.ip,
        args.port,
        args.account,
        args.password,
        args.character.as_deref().unwrap_or(""),
        args.realm.as_deref().unwrap_or("")
    );
    let mut command_line: Vec<u16> = format!("\"{}\" {}", args.game_path, game_args)
        .encode_utf16()
        .collect();
    command_line.push(0); // Null terminator

    let working_dir_ws: Vec<u16> = working_dir
        .as_os_str()
        .encode_wide()
        .chain(Some(0))
        .collect();

    // 2. Create the process in a suspended state
    log::info!("🚀 Starting game process...");
    unsafe {
        CreateProcessW(
            PCWSTR::null(),
            Some(PWSTR::from_raw(command_line.as_mut_ptr())),
            None,
            None,
            false,
            PROCESS_CREATION_FLAGS(0x00000004), // CREATE_SUSPENDED
            None,
            PCWSTR(working_dir_ws.as_ptr()),
            &si,
            &mut pi,
        )?;
    }
    log::debug!(
        "Process created with ID: {}. Applying patches...",
        pi.dwProcessId
    );

    set_daoc_pid(daoc_state, pi.dwProcessId);

    // 3. Define and apply patches
    //let mut patches = HashMap::new();
    let mut disable_encryption = patcher::Patch {
        name: "DisableEncryption".to_string(),
        start: 0x40F000,
        end: 0x414000,
        signature: vec![
            Some(80),
            Some(199),
            Some(5),
            None,
            None,
            None,
            None,
            Some(2),
            Some(0),
            Some(0),
            Some(0),
            Some(232),
            None,
            None,
            None,
            None,
            Some(89),
            Some(199),
            Some(5),
            None,
            None,
            None,
            None,
            Some(3),
            Some(0),
            Some(0),
            Some(0),
        ],
        changes: HashMap::from([(7, 1), (23, 1)]),
        ..Default::default()
    };

    match patcher::apply(pi.hProcess, &mut disable_encryption) {
        Ok(addr) => println!("✅ Patch 'DisableEncryption' applied at 0x{:X}", addr),
        Err(e) => eprintln!("❌ Failed to apply patch: {:?}", e),
    }

    // 4. Resume the main thread to start the game
    log::debug!("Resuming process...");
    unsafe { ResumeThread(pi.hThread) };

    log::debug!("Applying char patches after game has been resumed.");
    let cloned_pid = pi.dwProcessId.clone();

    if let Err(e) =
        apply_char_select_patches(cloned_pid, args.ip, args.char_patch, args.button_patch)
    {
        log::error!("Failed to apply character select patches: {}", e);
    }
    // 5. Wait for the game to exit and clean up handles
    log::info!("Game is running. Waiting for exit...");
    unsafe {
        WaitForSingleObject(pi.hProcess, u32::MAX);
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
    }
    log::debug!("Game has exited. Goodbye!");

    Ok(())
}

fn apply_char_select_patches(
    process_id: u32,
    ip: String,
    select_patches: Vec<String>,
    button_patches: Vec<String>,
) -> Result<(), String> {
    log::debug!("--- Applying Character Selection Patches ---");

    let module_name = "game1127.dll";
    let start_time = Instant::now();
    let timeout = Duration::from_secs(30);
    let mut base_address = 0;

    while start_time.elapsed() < timeout {
        if let Some(addr) = patcher::get_module_base_address(process_id, module_name) {
            base_address = addr;
            break;
        }
        log::debug!("Waiting for module '{}' to load...", module_name);
        thread::sleep(Duration::from_secs(1));
    }

    if base_address == 0 {
        return Err(format!(
            "Failed to get base address for module '{}' after {} seconds",
            module_name,
            timeout.as_secs()
        ));
    }

    let mov_zero = vec![0xC7, 0x45, 0xEC, 0x00, 0x00, 0x00, 0x00];
    let _mov_esi = vec![0x89, 0x75, 0xEC];
    let push_5a = vec![0x6A, 0x5A]; // push 5A opcode

    let mut patches: Vec<Patch> = vec![];

    for patch in select_patches {
        log::debug!("Original patch string: '{}'", patch);
        let hex_str = patch.strip_prefix("0x").unwrap_or(&patch);
        log::debug!("After strip_prefix: '{}'", hex_str);
        let offset = usize::from_str_radix(hex_str, 16)
            .map_err(|e| format!("Failed to parse patch offset '{}': {}", patch, e))?;
        log::debug!("Parsed offset: 0x{:X}", offset);
        let patch_to_push = Patch {
            op: mov_zero.clone(),
            offset,
            description: "".to_string(),
        };
        patches.push(patch_to_push);
    }

    for patch in button_patches {
        let hex_str = patch.strip_prefix("0x").unwrap_or(&patch);
        let offset = usize::from_str_radix(hex_str, 16)
            .map_err(|e| format!("Failed to parse patch offset '{}': {}", patch, e))?;
        let patch_to_push = Patch {
            op: push_5a.clone(),
            offset,
            description: "".to_string(),
        };
        patches.push(patch_to_push);
    }

    for patch in patches {
        let target_address = base_address + patch.offset;
        log::debug!(
            "Base address: 0x{:X}, Patch offset: 0x{:X}, Target address: 0x{:X}",
            base_address,
            patch.offset,
            target_address
        );
        match patcher::write_memory(process_id, target_address, &patch.op) {
            Ok(_) => log::debug!("  ✅ Patch applied successfully."),
            Err(e) => log::error!("  ❌ Failed to apply patch: {}", e),
        }
    }
    log::debug!("--- Character Selection Patching Complete ---");
    Ok(())
}

/// A struct to hold data passed to the EnumWindows callback.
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
    log::debug!("Current pid is {}", pid);
    if pid == 0 {
        log::debug!("DAOC has exited lets disable hook");
        UnhookWinEvent(h_win_event_hook);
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
        log::debug!("Got game focus");
        hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
        return;
    }
    if window_title.contains("BTUI") {
        log::debug!("Got BTUI focus");
        //hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
        return;
    } else {
        log::debug!("Got Other focus hide all windows");
        hide_show(HIDE_ALL_NAME, app_handle());
    }
    // Print the handle and the retrieved title of the new foreground window.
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

pub fn get_dll_version(path: String) -> anyhow::Result<String, Error> {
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
