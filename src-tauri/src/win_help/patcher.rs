//! src/patcher.rs
use std::collections::HashMap;
use std::ffi::c_void;
use std::sync::{Mutex, OnceLock};
use windows::Win32::Foundation::{CloseHandle, HANDLE, HMODULE};
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Module32FirstW, Module32NextW, MODULEENTRY32W, TH32CS_SNAPMODULE,
    TH32CS_SNAPMODULE32,
};
use windows::Win32::System::Memory::{
    VirtualProtectEx, PAGE_EXECUTE_READWRITE, PAGE_PROTECTION_FLAGS,
};
use windows::Win32::System::ProcessStatus::{
    EnumProcessModulesEx, GetModuleBaseNameW, LIST_MODULES_32BIT,
};
use windows::Win32::System::Threading::{
    OpenProcess, PROCESS_ALL_ACCESS, PROCESS_QUERY_INFORMATION, PROCESS_VM_READ,
};

#[derive(Debug)]
pub enum PatcherError {
    Memory(String),
    SignatureNotFound,
    MultipleSignaturesFound,
}

#[derive(Debug, Clone, Default)]
pub struct Patch {
    pub name: String,
    pub start: usize,
    pub end: usize,
    pub signature: Vec<Option<u8>>,
    pub changes: HashMap<usize, u8>,
    pub found_at: Option<usize>,
}

static TRUSTED_GAME_HANDLE: OnceLock<Mutex<Option<(u32, isize)>>> = OnceLock::new();

fn trusted_game_handle_state() -> &'static Mutex<Option<(u32, isize)>> {
    TRUSTED_GAME_HANDLE.get_or_init(|| Mutex::new(None))
}

/// Register the original CreateProcess handle before the game process DACL is
/// applied. Existing handles remain valid after a DACL change.
pub(crate) fn set_trusted_process_handle(process_id: u32, handle: HANDLE) {
    if let Ok(mut trusted) = trusted_game_handle_state().lock() {
        *trusted = Some((process_id, handle.0 as isize));
    }
}

pub(crate) fn clear_trusted_process_handle(process_id: u32) {
    if let Ok(mut trusted) = trusted_game_handle_state().lock() {
        if trusted.as_ref().is_some_and(|(pid, _)| *pid == process_id) {
            *trusted = None;
        }
    }
}

pub(crate) fn trusted_process_handle(process_id: u32) -> Option<HANDLE> {
    let trusted = trusted_game_handle_state().lock().ok()?;
    let (pid, raw_handle) = trusted.as_ref().copied()?;
    if pid != process_id {
        return None;
    }

    Some(HANDLE(raw_handle as *mut c_void))
}
pub struct MemorySegment {
    process_handle: HANDLE,
    start_address: usize,
    data: Vec<u8>,
}

impl MemorySegment {
    pub fn new(process_handle: HANDLE, start: usize, length: usize) -> Result<Self, PatcherError> {
        let mut data = vec![0u8; length];
        let mut bytes_read = 0;
        unsafe {
            ReadProcessMemory(
                process_handle,
                start as *const _,
                data.as_mut_ptr() as *mut _,
                length,
                Some(&mut bytes_read),
            )
            .map_err(|e| PatcherError::Memory(format!("ReadProcessMemory failed: {}", e)))?;
        }

        if bytes_read != length {
            return Err(PatcherError::Memory(format!(
                "Could not read all requested memory. Wanted {}, got {}",
                length, bytes_read
            )));
        }

        Ok(Self {
            process_handle,
            start_address: start,
            data,
        })
    }

    pub fn matching_signature_address(
        &self,
        signature: &[Option<u8>],
    ) -> Result<usize, PatcherError> {
        let addresses: Vec<usize> = find_signature(&self.data, signature).collect();
        match addresses.len() {
            0 => Err(PatcherError::SignatureNotFound),
            1 => Ok(addresses[0]),
            _ => Err(PatcherError::MultipleSignaturesFound),
        }
    }
}

impl Drop for MemorySegment {
    fn drop(&mut self) {
        let mut bytes_written = 0;
        unsafe {
            let _ = WriteProcessMemory(
                self.process_handle,
                self.start_address as *const _,
                self.data.as_ptr() as *const _,
                self.data.len(),
                Some(&mut bytes_written),
            );
        }
    }
}

impl std::ops::Index<usize> for MemorySegment {
    type Output = u8;
    fn index(&self, index: usize) -> &Self::Output {
        &self.data[index]
    }
}

impl std::ops::IndexMut<usize> for MemorySegment {
    fn index_mut(&mut self, index: usize) -> &mut Self::Output {
        &mut self.data[index]
    }
}

pub fn apply(process_handle: HANDLE, patch: &mut Patch) -> Result<usize, PatcherError> {
    let mut offset = 0;
    if !patch.signature.is_empty() {
        let memory = MemorySegment::new(process_handle, patch.start, patch.end - patch.start)?;
        offset = memory.matching_signature_address(&patch.signature)?;
        patch.found_at = Some(offset);
    }

    let change_keys: Vec<usize> = patch.changes.keys().cloned().collect();
    if let (Some(min_offset), Some(max_offset)) =
        (change_keys.iter().min(), change_keys.iter().max())
    {
        let patch_start_addr = patch.start + offset + min_offset;
        let patch_len = max_offset - min_offset + 1;

        if patch_len > 0 {
            let mut mem_to_patch = MemorySegment::new(process_handle, patch_start_addr, patch_len)?;
            for (change_offset, value) in &patch.changes {
                let relative_offset = change_offset - min_offset;
                mem_to_patch[relative_offset] = *value;
            }
        }
    }
    Ok(patch.start + offset)
}

pub fn find_signature<'a>(
    data: &'a [u8],
    signature: &'a [Option<u8>],
) -> impl Iterator<Item = usize> + 'a {
    data.windows(signature.len())
        .enumerate()
        .filter_map(move |(i, window)| {
            let is_match = signature
                .iter()
                .zip(window.iter())
                .all(|(sig_byte, data_byte)| sig_byte.map_or(true, |b| b == *data_byte));
            if is_match {
                Some(i)
            } else {
                None
            }
        })
}

/// Gets the base address of a loaded module in the target process.
pub fn get_module_base_address(process_id: u32, module_name: &str) -> Option<usize> {
    let (handle, owns_handle) = if let Some(handle) = trusted_process_handle(process_id) {
        (handle, false)
    } else {
        let handle = unsafe {
            OpenProcess(
                PROCESS_QUERY_INFORMATION | PROCESS_VM_READ,
                false,
                process_id,
            )
            .ok()?
        };
        (handle, true)
    };
    let mut modules = [HMODULE::default(); 1024];
    let mut bytes_needed = 0;

    // Use EnumProcessModulesEx with the LIST_MODULES_32BIT flag
    if unsafe {
        EnumProcessModulesEx(
            handle,
            modules.as_mut_ptr(),
            std::mem::size_of_val(&modules) as u32,
            &mut bytes_needed,
            LIST_MODULES_32BIT,
        )
    }
    .is_err()
    {
        if owns_handle {
            unsafe { CloseHandle(handle) };
        }
        return None;
    }

    let module_count = bytes_needed as usize / std::mem::size_of::<HMODULE>();

    for &module in modules.iter().take(module_count) {
        let mut name_buffer = [0u16; 256];
        let name_len = unsafe { GetModuleBaseNameW(handle, Some(module), &mut name_buffer) };

        if name_len > 0 {
            let name = String::from_utf16_lossy(&name_buffer[..name_len as usize]);
            if name.eq_ignore_ascii_case(module_name) {
                if owns_handle {
                    unsafe { CloseHandle(handle) };
                }
                return Some(module.0 as usize);
            }
        }
    }

    if owns_handle {
        unsafe { CloseHandle(handle) };
    }
    None
}

/// Directly reads a sequence of bytes from a specific memory address.
pub fn read_memory(process_id: u32, address: usize, length: usize) -> Result<Vec<u8>, String> {
    let (handle, owns_handle) = if let Some(handle) = trusted_process_handle(process_id) {
        (handle, false)
    } else {
        let handle = unsafe {
            OpenProcess(
                PROCESS_QUERY_INFORMATION | PROCESS_VM_READ,
                false,
                process_id,
            )
        }
        .map_err(|e| format!("Failed to open process for reading: {}", e))?;
        (handle, true)
    };
    let mut data = vec![0u8; length];
    let mut bytes_read = 0;
    let read_result = unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            data.as_mut_ptr() as *mut _,
            length,
            Some(&mut bytes_read),
        )
    };
    if owns_handle {
        unsafe { CloseHandle(handle) };
    }

    read_result.map_err(|e| format!("ReadProcessMemory failed: {}", e))?;
    if bytes_read != length {
        return Err(format!(
            "Could not read all requested memory at 0x{:X}. Wanted {}, got {}",
            address, length, bytes_read
        ));
    }

    Ok(data)
}
/// Directly writes a sequence of bytes to a specific memory address.
pub fn write_memory(process_id: u32, address: usize, new_bytes: &[u8]) -> Result<(), String> {
    let (handle, owns_handle) = if let Some(handle) = trusted_process_handle(process_id) {
        (handle, false)
    } else {
        let handle = unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id) }
            .map_err(|e| format!("Failed to open process: {}", e))?;
        (handle, true)
    };

    let mut old_protect = PAGE_PROTECTION_FLAGS(0);

    // Change memory protection to allow writing
    if unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            new_bytes.len(),
            PAGE_EXECUTE_READWRITE,
            &mut old_protect,
        )
    }
    .is_err()
    {
        if owns_handle {
            unsafe { CloseHandle(handle) };
        }
        return Err("Failed to change memory protection".to_string());
    }

    // Write the new bytes
    if unsafe {
        WriteProcessMemory(
            handle,
            address as *const _,
            new_bytes.as_ptr() as *const _,
            new_bytes.len(),
            None,
        )
    }
    .is_err()
    {
        if owns_handle {
            unsafe { CloseHandle(handle) };
        }
        return Err("Failed to write to process memory".to_string());
    }

    // Restore original memory protection
    let mut temp_protect = PAGE_PROTECTION_FLAGS(0);
    unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            new_bytes.len(),
            old_protect,
            &mut temp_protect,
        );
        if owns_handle {
            CloseHandle(handle);
        }
    }

    Ok(())
}
