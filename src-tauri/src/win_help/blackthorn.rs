//! LoadLibrary-based injection of blackthorn.dll into the DAoC client process.
//!
//! blackthorn.dll is x86 and targets the 32-bit DAoC client process.
//! The DLL auto-installs its Winsock recv hook from DllMain; the launcher only
//! needs to call LoadLibraryW inside the target process and confirm it succeeded.
//!
//! Data flow (server → DLL):
//!   The server embeds relic-pad mappings inside a normal keep/guild name Pascal
//!   string using the inline marker scheme:
//!     name = name + "\0KRWM1|Pad Name=Relic Name;Other Pad=Other Relic"
//!   blackthorn.dll parses packet 0x49 (WarMapClaimedKeeps) from the TCP stream,
//!   reads the KRWM1 block, and injects the relic name into the warmap info panel.
//!   No extra bytes are appended after the normal keep/tower records in the packet.

use std::ffi::OsStr;
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;

use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Module32FirstW, Module32NextW, MODULEENTRY32W, TH32CS_SNAPMODULE,
    TH32CS_SNAPMODULE32,
};
use windows::Win32::System::Memory::{
    VirtualAllocEx, VirtualFreeEx, MEM_COMMIT, MEM_RELEASE, PAGE_READWRITE,
};
use windows::Win32::System::Threading::{
    CreateRemoteThread, GetExitCodeThread, OpenProcess, WaitForSingleObject, PROCESS_CREATE_THREAD,
    PROCESS_QUERY_INFORMATION, PROCESS_VM_OPERATION, PROCESS_VM_READ, PROCESS_VM_WRITE,
};

/// Arguments passed to the DLL injection routine.
pub struct BlackthornArgs {
    /// Absolute path to `blackthorn.dll`.
    pub dll_path: PathBuf,
}

#[derive(Debug, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct InjectResult {
    pub process_id: u32,
    pub dll_path: String,
    pub status: String,
}

/// Inject `blackthorn.dll` into the running DAoC process via `LoadLibraryW`.
///
/// Logs: PID, target bitness, DLL path, file-exists check, LoadLibrary exit
/// code, module-list verification, and any Win32 errors encountered.
pub fn inject_dll(process_id: u32, args: &BlackthornArgs) -> Result<InjectResult, String> {
    let dll_path_str = args.dll_path.to_string_lossy().to_string();
    let dll_exists = args.dll_path.exists();

    log::info!(
        "[Blackthorn] inject: PID={} dll=\"{}\" exists={}",
        process_id,
        dll_path_str,
        dll_exists,
    );

    if process_id == 0 {
        let err = "[Blackthorn] DAoC process ID is 0".to_string();
        log::error!("{}", err);
        return Err(err);
    }

    if !dll_exists {
        let err = format!("[Blackthorn] DLL not found at \"{}\"", dll_path_str);
        log::error!("{}", err);
        return Err(err);
    }

    let dll_name = args
        .dll_path
        .file_name()
        .map(|name| name.to_string_lossy().to_lowercase())
        .unwrap_or_else(|| "blackthorn.dll".into());
    if let Ok(base) = find_module_base_in_process(process_id, &dll_name) {
        let status = format!("already loaded at {base:#x}");
        log::info!("[Blackthorn] pid={} {}", process_id, status);
        return Ok(InjectResult {
            process_id,
            dll_path: dll_path_str,
            status,
        });
    }

    // Open with the minimum rights needed for remote-thread injection.
    let access = PROCESS_CREATE_THREAD
        | PROCESS_QUERY_INFORMATION
        | PROCESS_VM_OPERATION
        | PROCESS_VM_WRITE
        | PROCESS_VM_READ;
    let handle = unsafe {
        OpenProcess(access, false, process_id).map_err(|e| {
            let msg = format!("[Blackthorn] OpenProcess(PID={}) failed: {}", process_id, e);
            log::error!("{}", msg);
            msg
        })?
    };

    // Log target process bitness. DAoC is always x86; confirmed at runtime by
    // the PE32 magic check inside find_loadlibraryw_va.
    log::info!("[Blackthorn] PID={} arch=x86 (32-bit target)", process_id);

    let inject_result = do_inject(handle, process_id, &dll_path_str);
    unsafe {
        let _ = CloseHandle(handle);
    }

    match inject_result {
        Ok(status) => {
            log::info!(
                "[Blackthorn] pid={} dll=\"{}\" status={}",
                process_id,
                dll_path_str,
                status
            );
            Ok(InjectResult {
                process_id,
                dll_path: dll_path_str,
                status,
            })
        }
        Err(err) => {
            log::error!(
                "[Blackthorn] Injection failed: pid={} dll=\"{}\" err={}",
                process_id,
                dll_path_str,
                err
            );
            Err(err)
        }
    }
}

fn do_inject(handle: HANDLE, process_id: u32, dll_path: &str) -> Result<String, String> {
    // Resolve the 32-bit LoadLibraryW VA in the target process.
    // The DAoC client is a 32-bit WOW64 process; we enumerate its module list
    // and walk the kernel32.dll PE export table so this is correct regardless
    // of whether the launcher itself is 32-bit or 64-bit.
    let load_library_va = find_loadlibraryw_va(handle, process_id)?;

    // Encode the DLL path as a null-terminated UTF-16 string.
    let dll_wide: Vec<u16> = OsStr::new(dll_path).encode_wide().chain(Some(0)).collect();
    let dll_bytes = dll_wide.len() * std::mem::size_of::<u16>();

    // Allocate memory in the target process for the path string.
    let remote_buf = unsafe { VirtualAllocEx(handle, None, dll_bytes, MEM_COMMIT, PAGE_READWRITE) };
    if remote_buf.is_null() {
        return Err("[Blackthorn] VirtualAllocEx failed".to_string());
    }

    // Write the path into the target process.
    let write_result = unsafe {
        WriteProcessMemory(
            handle,
            remote_buf,
            dll_wide.as_ptr() as *const _,
            dll_bytes,
            None,
        )
    };
    if let Err(e) = write_result {
        unsafe {
            let _ = VirtualFreeEx(handle, remote_buf, 0, MEM_RELEASE);
        }
        return Err(format!("[Blackthorn] WriteProcessMemory failed: {}", e));
    }

    // Create a remote thread that calls LoadLibraryW(dll_path).
    // SAFETY: load_library_va is the 32-bit VA of LoadLibraryW inside the
    //         32-bit DAoC process. CreateRemoteThread on a WOW64 target
    //         treats lpStartAddress as a 32-bit function pointer.
    let thread_fn: unsafe extern "system" fn(*mut core::ffi::c_void) -> u32 =
        unsafe { std::mem::transmute(load_library_va as usize) };

    let remote_thread = unsafe {
        CreateRemoteThread(handle, None, 0, Some(thread_fn), Some(remote_buf), 0, None).map_err(
            |e| {
                let _ = unsafe { VirtualFreeEx(handle, remote_buf, 0, MEM_RELEASE) };
                format!("[Blackthorn] CreateRemoteThread failed: {}", e)
            },
        )?
    };

    // Wait up to 15 seconds for LoadLibraryW (and DllMain) to complete.
    let wait_result = unsafe { WaitForSingleObject(remote_thread, 15_000) };
    if wait_result.0 != 0 {
        log::warn!(
            "[Blackthorn] WaitForSingleObject returned {:#x}",
            wait_result.0
        );
    }

    // Read the LoadLibrary return value. Non-zero = HMODULE (success); 0 = failure.
    let mut exit_code: u32 = 0;
    if let Err(e) = unsafe { GetExitCodeThread(remote_thread, &mut exit_code) } {
        log::warn!("[Blackthorn] GetExitCodeThread failed: {}", e);
    }
    log::info!(
        "[Blackthorn] LoadLibrary remote thread exit code: {:#x} ({})",
        exit_code,
        if exit_code != 0 {
            "non-zero = HMODULE, success"
        } else {
            "zero = NULL, LoadLibrary FAILED"
        },
    );

    unsafe {
        let _ = CloseHandle(remote_thread);
        let _ = VirtualFreeEx(handle, remote_buf, 0, MEM_RELEASE);
    }

    if exit_code == 0 {
        return Err(
            "[Blackthorn] LoadLibraryW returned NULL — DLL refused to load (check DllMain)"
                .to_string(),
        );
    }

    // Verify blackthorn.dll appears in the target process module list.
    let dll_name = std::path::Path::new(dll_path)
        .file_name()
        .map(|n| n.to_string_lossy().to_lowercase())
        .unwrap_or_else(|| "blackthorn.dll".into());

    let in_module_list = match find_module_base_in_process(process_id, &dll_name) {
        Ok(base) => {
            log::info!(
                "[Blackthorn] {} confirmed in module list at base {:#x}",
                dll_name,
                base
            );
            true
        }
        Err(e) => {
            log::warn!("[Blackthorn] module-list check: {}", e);
            false
        }
    };

    Ok(format!(
        "LoadLibrary={:#x} in_module_list={}",
        exit_code, in_module_list
    ))
}

/// Find the 32-bit virtual address of `LoadLibraryW` inside `process_id`.
///
/// Enumerates the process's 32-bit module list to locate `kernel32.dll`,
/// then walks its PE export table via `ReadProcessMemory`.
fn find_loadlibraryw_va(handle: HANDLE, process_id: u32) -> Result<u32, String> {
    let kernel32_base = find_module_base_in_process(process_id, "kernel32.dll")?;

    // --- DOS header (64 bytes) ---
    let dos_hdr = rpm(handle, kernel32_base, 64)?;
    if dos_hdr[0] != b'M' || dos_hdr[1] != b'Z' {
        return Err("[Blackthorn] kernel32.dll: bad MZ signature".to_string());
    }
    let pe_offset = read_u32(&dos_hdr, 60) as usize;

    // --- NT headers: PE signature(4) + FileHeader(20) + enough of OptionalHeader ---
    // For PE32, DataDirectory[0].VirtualAddress is at OptionalHeader offset +96.
    let nt_hdr = rpm(handle, kernel32_base + pe_offset, 4 + 20 + 100)?;
    if &nt_hdr[0..4] != b"PE\0\0" {
        return Err("[Blackthorn] kernel32.dll: bad PE signature".to_string());
    }
    let magic = read_u16(&nt_hdr, 24);
    if magic != 0x010B {
        return Err(format!(
            "[Blackthorn] kernel32.dll: unexpected PE magic {:#06x} (expected 0x010b for PE32)",
            magic
        ));
    }
    let export_dir_rva = read_u32(&nt_hdr, 24 + 96) as usize;
    if export_dir_rva == 0 {
        return Err("[Blackthorn] kernel32.dll has no export directory".to_string());
    }

    // --- Export directory (40 bytes) ---
    let exp_dir = rpm(handle, kernel32_base + export_dir_rva, 40)?;
    let num_functions = read_u32(&exp_dir, 20) as usize;
    let num_names = read_u32(&exp_dir, 24) as usize;
    let funcs_rva = read_u32(&exp_dir, 28) as usize;
    let names_rva = read_u32(&exp_dir, 32) as usize;
    let ords_rva = read_u32(&exp_dir, 36) as usize;

    if num_names == 0 || num_functions == 0 {
        return Err("[Blackthorn] kernel32.dll export directory is empty".to_string());
    }

    // --- Export name/ordinal/function arrays ---
    let name_rvas = rpm(handle, kernel32_base + names_rva, num_names * 4)?;
    let ordinals = rpm(handle, kernel32_base + ords_rva, num_names * 2)?;
    let func_rvas = rpm(handle, kernel32_base + funcs_rva, num_functions * 4)?;

    // --- Search for "LoadLibraryW" ---
    for i in 0..num_names {
        let name_rva = read_u32(&name_rvas, i * 4) as usize;
        let name_bytes = rpm(handle, kernel32_base + name_rva, 64)?;
        let name_end = name_bytes.iter().position(|&b| b == 0).unwrap_or(64);
        let name = match std::str::from_utf8(&name_bytes[..name_end]) {
            Ok(s) => s,
            Err(_) => continue,
        };
        if name == "LoadLibraryW" {
            let ordinal = read_u16(&ordinals, i * 2) as usize;
            if ordinal >= num_functions {
                return Err(format!(
                    "[Blackthorn] LoadLibraryW ordinal {} >= num_functions {}",
                    ordinal, num_functions
                ));
            }
            let func_rva = read_u32(&func_rvas, ordinal * 4) as usize;
            let func_va = kernel32_base + func_rva;
            log::debug!(
                "[Blackthorn] Found LoadLibraryW at VA {:#x} in PID {}",
                func_va,
                process_id
            );
            return Ok(func_va as u32);
        }
    }

    Err("[Blackthorn] LoadLibraryW not found in kernel32.dll exports".to_string())
}

/// Enumerate the 32-bit module list of `process_id` and return the base VA of
/// `target_name`. Uses `TH32CS_SNAPMODULE32` so this works from a 64-bit launcher.
fn find_module_base_in_process(process_id: u32, target_name: &str) -> Result<usize, String> {
    let target_lower = target_name.to_lowercase();

    // Retry loop as recommended by MSDN for TH32CS_SNAPMODULE32 (ERROR_BAD_LENGTH).
    let snap = {
        let mut result = Err(String::new());
        for _ in 0..5 {
            match unsafe {
                CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, process_id)
            } {
                Ok(h) => {
                    result = Ok(h);
                    break;
                }
                Err(e) => {
                    // ERROR_BAD_LENGTH (0x18) — retry as recommended by MSDN.
                    if e.code().0 as u32 == 0x80070018 {
                        std::thread::sleep(std::time::Duration::from_millis(100));
                        continue;
                    }
                    result = Err(format!(
                        "[Blackthorn] CreateToolhelp32Snapshot failed for PID {}: {}",
                        process_id, e
                    ));
                    break;
                }
            }
        }
        result?
    };

    let mut entry: MODULEENTRY32W = unsafe { core::mem::zeroed() };
    entry.dwSize = std::mem::size_of::<MODULEENTRY32W>() as u32;

    let mut found_base: usize = 0;
    unsafe {
        if Module32FirstW(snap, &mut entry).is_ok() {
            loop {
                let end = entry
                    .szModule
                    .iter()
                    .position(|&c| c == 0)
                    .unwrap_or(entry.szModule.len());
                let name = String::from_utf16_lossy(&entry.szModule[..end]).to_lowercase();
                if name == target_lower {
                    found_base = entry.modBaseAddr as usize;
                    break;
                }
                if Module32NextW(snap, &mut entry).is_err() {
                    break;
                }
            }
        }
        let _ = CloseHandle(snap);
    }

    if found_base == 0 {
        Err(format!(
            "[Blackthorn] {} not found in PID {} module list",
            target_name, process_id
        ))
    } else {
        Ok(found_base)
    }
}

/// Read `count` bytes from `address` in the remote process.
fn rpm(handle: HANDLE, address: usize, count: usize) -> Result<Vec<u8>, String> {
    let mut buf = vec![0u8; count];
    let mut bytes_read = 0usize;
    unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            buf.as_mut_ptr() as *mut _,
            count,
            Some(&mut bytes_read),
        )
        .map_err(|e| format!("[Blackthorn] ReadProcessMemory@{:#x}: {}", address, e))?;
    }
    if bytes_read != count {
        return Err(format!(
            "[Blackthorn] ReadProcessMemory short read at {:#x}: {}/{}",
            address, bytes_read, count
        ));
    }
    Ok(buf)
}

fn read_u32(buf: &[u8], offset: usize) -> u32 {
    u32::from_le_bytes(buf[offset..offset + 4].try_into().unwrap())
}

fn read_u16(buf: &[u8], offset: usize) -> u16 {
    u16::from_le_bytes(buf[offset..offset + 2].try_into().unwrap())
}
