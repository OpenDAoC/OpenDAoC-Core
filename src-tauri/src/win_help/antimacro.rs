//! In-process anti-macro hooks.
//! Runs on a dedicated background thread so the launcher UI is not blocked.
//! The thread self-terminates when the DAoC process exits.

use std::sync::{
    atomic::{AtomicBool, AtomicU32, Ordering},
    mpsc,
};
use std::thread;

use windows::Win32::{
    Foundation::{CloseHandle, HWND, LPARAM, LRESULT, WPARAM},
    System::Threading::{
        GetCurrentThreadId, OpenProcess, WaitForSingleObject, PROCESS_SYNCHRONIZE,
    },
    UI::{
        Accessibility::{SetWinEventHook, UnhookWinEvent, HWINEVENTHOOK},
        WindowsAndMessaging::{
            CallNextHookEx, DispatchMessageW, GetForegroundWindow, GetMessageW,
            GetWindowThreadProcessId, PostThreadMessageW, SetWindowsHookExW, TranslateMessage,
            UnhookWindowsHookEx, EVENT_SYSTEM_FOREGROUND, KBDLLHOOKSTRUCT, MSG, MSLLHOOKSTRUCT,
            WH_KEYBOARD_LL, WH_MOUSE_LL, WINEVENT_OUTOFCONTEXT, WM_QUIT,
        },
    },
};

static DAOC_IS_FOREGROUND: AtomicBool = AtomicBool::new(false);
static DAOC_PID: AtomicU32 = AtomicU32::new(0);

// LLKHF_INJECTED = bit 4 in KBDLLHOOKSTRUCT.flags
const LLKHF_INJECTED: u32 = 0x10;
// LLMHF_INJECTED = bit 0 in MSLLHOOKSTRUCT.flags
const LLMHF_INJECTED: u32 = 0x01;

unsafe extern "system" fn keyboard_hook_proc(
    code: i32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if code >= 0 && DAOC_IS_FOREGROUND.load(Ordering::Relaxed) {
        let info = &*(lparam.0 as *const KBDLLHOOKSTRUCT);
        if info.flags.0 & LLKHF_INJECTED != 0 {
            return LRESULT(1); // swallow injected keystroke
        }
    }
    CallNextHookEx(None, code, wparam, lparam)
}

unsafe extern "system" fn mouse_hook_proc(
    code: i32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if code >= 0 && DAOC_IS_FOREGROUND.load(Ordering::Relaxed) {
        let info = &*(lparam.0 as *const MSLLHOOKSTRUCT);
        if info.flags & LLMHF_INJECTED != 0 {
            return LRESULT(1); // swallow injected mouse event
        }
    }
    CallNextHookEx(None, code, wparam, lparam)
}

unsafe extern "system" fn win_event_proc(
    _hook: HWINEVENTHOOK,
    _event: u32,
    hwnd: HWND,
    _id_object: i32,
    _id_child: i32,
    _dw_event_thread: u32,
    _dwms_event_time: u32,
) {
    let mut pid: u32 = 0;
    GetWindowThreadProcessId(hwnd, Some(&mut pid));
    DAOC_IS_FOREGROUND.store(pid == DAOC_PID.load(Ordering::Relaxed), Ordering::Relaxed);
}

/// Start the anti-macro hook thread for the given DAoC PID.
///
/// Blocks until the hooks are confirmed installed (or returns an error
/// immediately if installation fails). The hook thread self-terminates
/// when the DAoC process exits.
pub fn start(daoc_pid: u32) -> Result<(), &'static str> {
    DAOC_PID.store(daoc_pid, Ordering::Relaxed);

    // Rendezvous channel: the hook thread sends Ok/Err after installing the
    // hooks, then enters the message loop.  The caller blocks here until
    // that signal arrives.
    let (tx, rx) = mpsc::sync_channel::<Result<(), &'static str>>(0);

    thread::spawn(move || {
        unsafe {
            // Seed the foreground flag in case DAoC is already focused.
            let fg = GetForegroundWindow();
            let mut fg_pid: u32 = 0;
            GetWindowThreadProcessId(fg, Some(&mut fg_pid));
            DAOC_IS_FOREGROUND.store(fg_pid == daoc_pid, Ordering::Relaxed);

            // GetCurrentThreadId must be called on THIS thread before spawning
            // the sub-thread so we can post WM_QUIT back to the message loop.
            let hook_thread_id = GetCurrentThreadId();

            // Sub-thread: wait for DAoC to exit, then wake the message loop.
            thread::spawn(move || {
                match OpenProcess(PROCESS_SYNCHRONIZE, false, daoc_pid) {
                    Ok(handle) => {
                        let _ = WaitForSingleObject(handle, u32::MAX);
                        let _ = CloseHandle(handle);
                    }
                    Err(_) => {} // DAoC already gone — fall through to WM_QUIT
                }
                let _ = PostThreadMessageW(hook_thread_id, WM_QUIT, WPARAM(0), LPARAM(0));
            });

            // Install keyboard hook.
            let kb_hook = match SetWindowsHookExW(WH_KEYBOARD_LL, Some(keyboard_hook_proc), None, 0) {
                Ok(h) => h,
                Err(_) => {
                    let _ = tx.send(Err("failed to install keyboard hook"));
                    return;
                }
            };

            // Install mouse hook.
            let ms_hook = match SetWindowsHookExW(WH_MOUSE_LL, Some(mouse_hook_proc), None, 0) {
                Ok(h) => h,
                Err(_) => {
                    let _ = UnhookWindowsHookEx(kb_hook);
                    let _ = tx.send(Err("failed to install mouse hook"));
                    return;
                }
            };

            // WinEvent hook to track foreground window changes.
            let ev_hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                None,
                Some(win_event_proc),
                0,
                0,
                WINEVENT_OUTOFCONTEXT,
            );

            // Signal success — the caller unblocks here.
            let _ = tx.send(Ok(()));

            // Message loop — required to keep LL hooks alive.
            // GetMessageW returns 0 for WM_QUIT and -1 on error; both exit.
            let mut msg = MSG::default();
            loop {
                match GetMessageW(&mut msg, None, 0, 0).0 {
                    0 => break,  // WM_QUIT
                    -1 => break, // error — thread queue invalid
                    _ => {
                        let _ = TranslateMessage(&msg);
                        DispatchMessageW(&msg);
                    }
                }
            }

            // Clean up hooks before the thread exits.
            let _ = UnhookWindowsHookEx(kb_hook);
            let _ = UnhookWindowsHookEx(ms_hook);
            let _ = UnhookWinEvent(ev_hook);

            // Reset statics so a subsequent game launch starts fresh.
            DAOC_PID.store(0, Ordering::Relaxed);
            DAOC_IS_FOREGROUND.store(false, Ordering::Relaxed);
        }
    });

    rx.recv().map_err(|_| "hook thread terminated unexpectedly")?
}
