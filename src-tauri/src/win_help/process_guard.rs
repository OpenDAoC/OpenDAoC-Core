//! Best-effort client-side protection for the legacy DAoC process.
//!
//! This module deliberately does not claim to provide kernel-level protection.
//! It applies a process DACL that blocks ordinary user-mode memory/injection
//! handles and runs a lightweight monitor for obvious radar/injector module
//! names. Existing launcher handles remain usable, so the launcher's runtime
//! patches continue to work.

use std::ffi::c_void;
use std::os::windows::ffi::OsStrExt;
use std::ptr::null_mut;
use std::thread;
use std::time::Duration;

use windows::core::Error;
use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Module32FirstW, Module32NextW, MODULEENTRY32W, TH32CS_SNAPMODULE,
    TH32CS_SNAPMODULE32,
};
use windows::Win32::System::Threading::{
    OpenProcess, TerminateProcess, WaitForSingleObject, PROCESS_SYNCHRONIZE, PROCESS_TERMINATE,
};

const SECURITY_DESCRIPTOR_REVISION: u32 = 1;
const SE_KERNEL_OBJECT: u32 = 6;
const DACL_SECURITY_INFORMATION: u32 = 0x0000_0004;

// PROCESS_CREATE_THREAD (0x0002)
// PROCESS_VM_OPERATION  (0x0008)
// PROCESS_VM_READ       (0x0010)
// PROCESS_VM_WRITE      (0x0020)
// PROCESS_DUP_HANDLE    (0x0040)
const BLOCKED_PROCESS_RIGHTS: u32 = 0x007A;

const SUSPICIOUS_MODULE_MARKERS: &[&str] = &[
    "daochook", "radar", "windower", "ashita", "cheat", "injector", "hacktool",
];

#[link(name = "advapi32")]
unsafe extern "system" {
    fn ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string_security_descriptor: *const u16,
        string_sd_revision: u32,
        security_descriptor: *mut *mut c_void,
        security_descriptor_size: *mut u32,
    ) -> i32;

    fn GetSecurityDescriptorDacl(
        security_descriptor: *mut c_void,
        dacl_present: *mut i32,
        dacl: *mut *mut c_void,
        dacl_defaulted: *mut i32,
    ) -> i32;

    fn SetSecurityInfo(
        object_handle: *mut c_void,
        object_type: u32,
        security_info: u32,
        owner: *mut c_void,
        group: *mut c_void,
        dacl: *mut c_void,
        sacl: *mut c_void,
    ) -> u32;
}

#[link(name = "kernel32")]
unsafe extern "system" {
    fn LocalFree(memory: *mut c_void) -> *mut c_void;
}

/// Apply a DACL denying memory-read/write, remote-thread, and handle-duplication
/// rights to interactive users. The launcher's already-open handle is not
/// revoked, so existing runtime patches remain valid.
pub fn protect_process(process_handle: HANDLE) -> Result<(), String> {
    let sddl = format!(
        "D:(D;;0x{:X};;;IU)(A;;0x1F0FFF;;;WD)",
        BLOCKED_PROCESS_RIGHTS
    );
    let sddl_wide: Vec<u16> = std::ffi::OsStr::new(&sddl)
        .encode_wide()
        .chain(Some(0))
        .collect();

    let mut security_descriptor: *mut c_void = null_mut();
    let mut _descriptor_size = 0u32;
    let converted = unsafe {
        ConvertStringSecurityDescriptorToSecurityDescriptorW(
            sddl_wide.as_ptr(),
            SECURITY_DESCRIPTOR_REVISION,
            &mut security_descriptor,
            &mut _descriptor_size,
        )
    };
    if converted == 0 {
        return Err(format!(
            "failed to build game process security descriptor: {}",
            Error::from_thread()
        ));
    }

    let mut dacl_present = 0i32;
    let mut dacl: *mut c_void = null_mut();
    let mut dacl_defaulted = 0i32;
    let dacl_result = unsafe {
        GetSecurityDescriptorDacl(
            security_descriptor,
            &mut dacl_present,
            &mut dacl,
            &mut dacl_defaulted,
        )
    };
    if dacl_result == 0 || dacl_present == 0 || dacl.is_null() {
        unsafe {
            let _ = LocalFree(security_descriptor);
        }
        return Err(format!(
            "failed to extract game process DACL: {}",
            Error::from_thread()
        ));
    }

    let result = unsafe {
        SetSecurityInfo(
            process_handle.0,
            SE_KERNEL_OBJECT,
            DACL_SECURITY_INFORMATION,
            null_mut(),
            null_mut(),
            dacl,
            null_mut(),
        )
    };

    unsafe {
        let _ = LocalFree(security_descriptor);
    }

    if result != 0 {
        return Err(format!(
            "failed to apply game process DACL: Win32 error {}",
            result
        ));
    }

    log::info!("[ProcessGuard] Applied memory/injection process DACL");
    Ok(())
}

fn module_names(process_id: u32) -> Result<Vec<String>, String> {
    let snapshot =
        unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, process_id) }
            .map_err(|error| format!("module snapshot failed for PID {}: {}", process_id, error))?;

    let mut entry = MODULEENTRY32W::default();
    entry.dwSize = std::mem::size_of::<MODULEENTRY32W>() as u32;
    let mut names = Vec::new();

    unsafe {
        if Module32FirstW(snapshot, &mut entry).is_ok() {
            loop {
                let end = entry
                    .szModule
                    .iter()
                    .position(|character| *character == 0)
                    .unwrap_or(entry.szModule.len());
                names.push(String::from_utf16_lossy(&entry.szModule[..end]));

                if Module32NextW(snapshot, &mut entry).is_err() {
                    break;
                }
            }
        }

        let _ = CloseHandle(snapshot);
    }

    Ok(names)
}

fn suspicious_module(name: &str) -> bool {
    let normalized = name.to_ascii_lowercase();
    SUSPICIOUS_MODULE_MARKERS
        .iter()
        .any(|marker| normalized.contains(marker))
}

/// Start a best-effort monitor. It deliberately opens only synchronization and
/// termination rights, which remain available after the memory/injection DACL.
pub fn start_monitor(process_id: u32) {
    thread::spawn(move || loop {
        let monitor_handle = match unsafe {
            OpenProcess(PROCESS_SYNCHRONIZE | PROCESS_TERMINATE, false, process_id)
        } {
            Ok(handle) => handle,
            Err(error) => {
                log::debug!(
                    "[ProcessGuard] Monitor could not open PID {}: {}",
                    process_id,
                    error
                );
                return;
            }
        };

        if unsafe { WaitForSingleObject(monitor_handle, 0) }.0 == 0 {
            unsafe {
                let _ = CloseHandle(monitor_handle);
            }
            return;
        }

        match module_names(process_id) {
            Ok(names) => {
                if let Some(module) = names.iter().find(|name| suspicious_module(name)) {
                    log::error!(
                        "[ProcessGuard] Suspicious game module detected: PID={} module={}",
                        process_id,
                        module
                    );
                    unsafe {
                        let _ = TerminateProcess(monitor_handle, 0xACCE);
                        let _ = CloseHandle(monitor_handle);
                    }
                    return;
                }
            }
            Err(error) => {
                log::debug!("[ProcessGuard] Module monitor skipped: {}", error);
            }
        }

        unsafe {
            let _ = CloseHandle(monitor_handle);
        }
        thread::sleep(Duration::from_secs(1));
    });
}
