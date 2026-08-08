use super::patcher;
use std::collections::HashMap;

/// Finds the base address and size of a specific module in the target process.
use windows::Win32::System::Threading::{
    OpenProcess, PROCESS_ALL_ACCESS, PROCESS_QUERY_INFORMATION, PROCESS_VM_READ,
};
// ... other imports are the same
use windows::core::PCWSTR;
use windows::Win32::Foundation::{CloseHandle, HANDLE, HMODULE};
use windows::Win32::System::Diagnostics::Debug::ReadProcessMemory;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Module32FirstW, Module32NextW, MODULEENTRY32W, TH32CS_SNAPMODULE,
    TH32CS_SNAPMODULE32,
};

use windows::Win32::System::Memory::{VirtualQueryEx, MEMORY_BASIC_INFORMATION};

#[derive(Debug)]
pub enum ScannerError {
    WinApi(windows::core::Error),
    ModuleNotFound(String),
    PatternParseError(String),
    SignatureNotFound,
    MemoryReadError(String),
}

impl From<windows::core::Error> for ScannerError {
    fn from(err: windows::core::Error) -> Self {
        ScannerError::WinApi(err)
    }
}

/// Represents a parsed memory signature pattern.
#[derive(Debug, Clone)]
pub struct Signature {
    pub name: String,
    pub module: String,
    pub pattern: Vec<Option<u8>>,
    pub offset: isize,
    pub count: usize,
}

/// Parses a raw string from a config/INI format into a Signature struct.
pub fn parse_signature(
    name: &str,
    config: &HashMap<&str, &str>,
) -> Result<Signature, ScannerError> {
    let module = config
        .get("module")
        .ok_or_else(|| ScannerError::PatternParseError("Missing 'module' key".to_string()))?
        .to_string();
    let pattern_str = config
        .get("pattern")
        .ok_or_else(|| ScannerError::PatternParseError("Missing 'pattern' key".to_string()))?;
    let offset = config
        .get("offset")
        .unwrap_or(&"0")
        .parse::<isize>()
        .map_err(|_| ScannerError::PatternParseError("Invalid 'offset' value".to_string()))?;
    let count = config
        .get("count")
        .unwrap_or(&"0")
        .parse::<usize>()
        .map_err(|_| ScannerError::PatternParseError("Invalid 'count' value".to_string()))?;

    let pattern = pattern_str
        .chars()
        .collect::<Vec<char>>()
        .chunks(2)
        .map(|chunk| {
            let s = String::from_iter(chunk);
            if s.contains('?') {
                Ok(None)
            } else {
                u8::from_str_radix(&s, 16).map(Some).map_err(|_| {
                    ScannerError::PatternParseError(format!("Invalid hex byte: {}", s))
                })
            }
        })
        .collect::<Result<Vec<Option<u8>>, _>>()?;

    Ok(Signature {
        name: name.to_string(),
        module,
        pattern,
        offset,
        count,
    })
}

// ... (Signature struct and ScannerError enum are unchanged) ...

/// Finds the base address and size of a module in the target process.
fn get_module_info(process_id: u32, module_name: &str) -> Result<(usize, usize), ScannerError> {
    // TH32CS_SNAPMODULE32 requires a process ID of 0 when called from a 32-bit process
    // to inspect a 32-bit process, but it's safer to pass the pid.
    let snapshot =
        unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, process_id) }?;
    let mut me32 = MODULEENTRY32W::default();
    me32.dwSize = std::mem::size_of::<MODULEENTRY32W>() as u32;

    if unsafe { Module32FirstW(snapshot, &mut me32) }.is_ok() {
        loop {
            // Check if the module belongs to the target process
            if me32.th32ProcessID == process_id {
                let name = String::from_utf16_lossy(&me32.szModule)
                    .trim_end_matches('\0')
                    .to_string();
                if name.eq_ignore_ascii_case(module_name) {
                    unsafe { CloseHandle(snapshot)? };
                    return Ok((me32.modBaseAddr as usize, me32.modBaseSize as usize));
                }
            }
            if unsafe { Module32NextW(snapshot, &mut me32) }.is_err() {
                break;
            }
        }
    }
    unsafe { CloseHandle(snapshot)? };
    Err(ScannerError::ModuleNotFound(module_name.to_string()))
}

/// Scans the target process for a given signature and resolves the pointer address.
pub fn scan(process_id: u32, signature: &Signature) -> Result<usize, ScannerError> {
    let (handle, owns_handle) = if let Some(handle) = patcher::trusted_process_handle(process_id) {
        (handle, false)
    } else {
        (
            unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id)? },
            true,
        )
    };
    let (module_base, module_size) = get_module_info(process_id, &signature.module)?;

    // ... (rest of the scanning logic is unchanged, using `handle`) ...
    let mut buffer = vec![0u8; module_size];
    unsafe {
        ReadProcessMemory(
            handle,
            module_base as *const _,
            buffer.as_mut_ptr() as *mut _,
            module_size,
            None,
        )?;
    }

    let matches: Vec<usize> = buffer
        .windows(signature.pattern.len())
        .enumerate()
        .filter_map(|(i, window)| {
            let is_match = signature
                .pattern
                .iter()
                .zip(window.iter())
                .all(|(sig_byte, data_byte)| sig_byte.map_or(true, |b| b == *data_byte));
            if is_match {
                Some(i)
            } else {
                None
            }
        })
        .collect();

    if matches.is_empty() {
        return Err(ScannerError::SignatureNotFound);
    }

    let match_index = signature.count.min(matches.len() - 1);
    let pattern_address = module_base + matches[match_index];
    let mut ptr_buffer = [0u8; std::mem::size_of::<usize>()];
    let read_address = (pattern_address as isize + signature.offset) as usize;
    unsafe {
        ReadProcessMemory(
            handle,
            read_address as *const _,
            ptr_buffer.as_mut_ptr() as *mut _,
            ptr_buffer.len(),
            None,
        )?;
    }

    let resolved_ptr = u32::from_le_bytes(ptr_buffer[..4].try_into().unwrap()) as usize;

    if owns_handle {
        unsafe { CloseHandle(handle)? };
    }
    Ok(resolved_ptr)
}

/// Scans for a pattern and returns the address of the match itself (for finding functions).
pub fn scan_for_function(process_id: u32, signature: &Signature) -> Result<usize, ScannerError> {
    let (handle, owns_handle) = if let Some(handle) = patcher::trusted_process_handle(process_id) {
        (handle, false)
    } else {
        (
            unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id)? },
            true,
        )
    };
    let (module_base, module_size) = get_module_info(process_id, &signature.module)?;

    // ... (rest of the scanning logic is unchanged, using `handle`) ...
    let mut buffer = vec![0u8; module_size];
    unsafe {
        ReadProcessMemory(
            handle,
            module_base as *const _,
            buffer.as_mut_ptr() as *mut _,
            module_size,
            None,
        )?;
    }

    let matches: Vec<usize> = buffer
        .windows(signature.pattern.len())
        .enumerate()
        .filter_map(|(i, window)| {
            let is_match = signature
                .pattern
                .iter()
                .zip(window.iter())
                .all(|(sig_byte, data_byte)| sig_byte.map_or(true, |b| b == *data_byte));
            if is_match {
                Some(i)
            } else {
                None
            }
        })
        .collect();

    if matches.is_empty() {
        return Err(ScannerError::SignatureNotFound);
    }

    let match_index = signature.count.min(matches.len() - 1);
    let pattern_address = module_base + matches[match_index];
    let function_address = (pattern_address as isize + signature.offset) as usize;

    if owns_handle {
        unsafe { CloseHandle(handle)? };
    }
    Ok(function_address)
}
