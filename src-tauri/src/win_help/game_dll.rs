//! src/main.rs
use crate::commands::{get_daoc_pid, set_daoc_pid};
use crate::win_help::patcher;
use crate::{AppState, DAOCProcessId};

use std::collections::HashMap;
use std::ffi::OsStr;
use std::os::windows::ffi::OsStrExt;
use std::path::Path;
use std::ptr::null_mut;
use std::thread;
use std::time::Duration;
use tauri::State;
use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::{CloseHandle, HWND, WAIT_OBJECT_0};
use windows::Win32::System::Threading::{
    CreateProcessW, ResumeThread, WaitForSingleObject, PROCESS_CREATION_FLAGS, PROCESS_INFORMATION,
    STARTUPINFOW,
};
use windows::Win32::UI::Input::KeyboardAndMouse::SetActiveWindow;
use windows::Win32::UI::WindowsAndMessaging::{
    BringWindowToTop, FindWindowExW, GetWindowThreadProcessId, SetForegroundWindow,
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
    println!("🚀 Starting game process...");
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
    println!(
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
    println!("Resuming process...");
    unsafe { ResumeThread(pi.hThread) };

    // 5. Wait for the game to exit and clean up handles
    println!("Game is running. Waiting for exit...");
    unsafe {
        WaitForSingleObject(pi.hProcess, u32::MAX);
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
    }
    println!("Game has exited. Goodbye!");

    Ok(())
}

fn find_windows_by_pid(pid: u32) -> Vec<HWND> {
    let mut wnds: Vec<HWND> = Vec::new();
    let mut current_wnd = HWND::default(); // HWND(0) is the null handle in windows-rs

    loop {
        // Find the next window in the Z order.
        // This is an unsafe call as it's interacting with the C-style Windows API.
        unsafe {
            match FindWindowExW(None, Some(current_wnd), None, None) {
                Ok(hwnd) => current_wnd = hwnd,
                Err(e) => log::error!("Got error finding window {}", e),
            }
            // HWND_DESKTOP (None) - Searches top-level windows.
            // hwndChildAfter (Some(current_wnd)) - Starts search after the last found window.
            // lpszClass (None) - Any class.
            // lpszWindow (None) - Any title.
        };

        // If FindWindowExW returns a null handle, we've enumerated all windows.
        // This is the exit condition: `while (hCurWnd != nullptr);`
        if current_wnd.0 == null_mut() {
            break;
        }

        // Variable to store the process ID of the found window.
        let mut check_pid: u32 = 0;

        // Get the process ID for the current window handle.
        // This is also an unsafe call. The second parameter is an optional mutable pointer.
        unsafe {
            GetWindowThreadProcessId(current_wnd, Some(&mut check_pid));
        }

        // If the window's PID matches the target PID, add its handle to our vector.
        if check_pid == pid {
            wnds.push(current_wnd);
        }
    }

    wnds
}

fn find_first_window_by_pid(pid: u32) -> Option<HWND> {
    // Start with a null HWND to begin the search for top-level windows.
    // This corresponds to `HWND hCurWnd = nullptr;`
    let mut current_wnd = HWND::default(); // HWND(0) is the null handle in windows-rs

    // This loop emulates the C++ `do-while` loop. It continues until
    // FindWindowExW returns a null handle, indicating no more windows were found.
    loop {
        // Find the next window in the Z order.
        // This is an unsafe call that now returns a Result, which we handle with `?`.
        unsafe {
            match FindWindowExW(None, Some(current_wnd), None, None) {
                Ok(hwnd) => current_wnd = hwnd,
                Err(e) => log::error!("Got error finding window {}", e),
            }
            // HWND_DESKTOP (None) - Searches top-level windows.
            // hwndChildAfter (Some(current_wnd)) - Starts search after the last found window.
            // lpszClass (None) - Any class.
            // lpszWindow (None) - Any title.
        };

        // If FindWindowExW returns a null handle, we've enumerated all windows.
        // This is the exit condition: `while (hCurWnd != nullptr);`
        if current_wnd.0 == null_mut() {
            break;
        }

        // Variable to store the process ID of the found window.
        let mut check_pid: u32 = 0;

        // Get the process ID for the current window handle.
        // This is also an unsafe call. The second parameter is an optional mutable pointer.
        unsafe {
            GetWindowThreadProcessId(current_wnd, Some(&mut check_pid));
        }

        // If the window's PID matches the target PID, we've found our window.
        if check_pid == pid {
            // Return the handle immediately, wrapped in Ok(Some(...)).
            return Some(current_wnd);
        }
    }

    // If the loop completes without finding a matching window, return Ok(None).
    None
}

pub unsafe fn set_game_window_focused(daoc_state: State<DAOCProcessId>) {
    let pid = get_daoc_pid(daoc_state);
    let game_window = find_first_window_by_pid(pid);
    //thread::sleep(Duration::from_millis(250));
    match game_window {
        Some(hwnd) => {
            log::debug!(
                "Setting game focused success:{:#?} {:#?} {:#?}",
                SetForegroundWindow(hwnd),
                SetActiveWindow(hwnd),
                BringWindowToTop(hwnd)
            );
        }
        None => {
            print!("Failed to find window handle");
        }
    }
}
