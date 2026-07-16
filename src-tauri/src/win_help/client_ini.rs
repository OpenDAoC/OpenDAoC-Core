//! Save and reload the DAoC character INI without leaving the game.
//!
//! The 1.127 client keeps the UI/profile loader inside game1127.dll. These
//! helpers execute the verified save/load entry points in the 32-bit client so
//! spec swaps can rotate quickbar files while the character remains in-world.

use std::path::Path;

use windows::core::BOOL;
use windows::Win32::Foundation::{CloseHandle, HANDLE, HWND, LPARAM};
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};
use windows::Win32::System::Memory::{
    VirtualAllocEx, VirtualFreeEx, MEM_COMMIT, MEM_RELEASE, MEM_RESERVE, PAGE_EXECUTE_READWRITE,
};
use windows::Win32::System::Threading::{
    CreateRemoteThread, GetExitCodeThread, OpenProcess, WaitForSingleObject, PROCESS_CREATE_THREAD,
    PROCESS_QUERY_INFORMATION, PROCESS_VM_OPERATION, PROCESS_VM_READ, PROCESS_VM_WRITE,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindowThreadProcessId, IsWindowVisible,
};

const MODULE_NAME: &str = "game1127.dll";
const IMAGE_BASE: usize = 0x0040_0000;
const UI_SINGLETON_VA: usize = 0x0104_C2BC;
const SAVE_CHARACTER_INI_VA: usize = 0x004C_1844;
const RELOAD_CHARACTER_INI_WRAPPER_VA: usize = 0x0047_E632;
const DISPATCHER_MODULE_NAME: &str = "specini_dispatch_v2.dll";
const DISPATCHER_EXPORT_NAME: &str = "ScheduleProfileReload";
const REMOTE_ALLOCATION_SIZE: usize = 0x1000;
const REMOTE_CHARACTER_OFFSET: usize = 0x100;
const REMOTE_CALL_TIMEOUT_MS: u32 = 10_000;

#[derive(Clone, Copy, Debug)]
enum IniCall {
    Save,
    Reload,
}

struct ProcessHandle(HANDLE);

impl Drop for ProcessHandle {
    fn drop(&mut self) {
        let _ = unsafe { CloseHandle(self.0) };
    }
}

struct RemoteAllocation {
    process: HANDLE,
    address: *mut core::ffi::c_void,
    release_on_drop: bool,
}

#[repr(C)]
struct ProfileReloadRequest {
    ui_thread_id: u32,
    window_handle: u32,
    character_name: [u8; 64],
}

struct WindowSearch {
    process_id: u32,
    window: HWND,
}

impl Drop for RemoteAllocation {
    fn drop(&mut self) {
        if self.release_on_drop && !self.address.is_null() {
            let _ = unsafe { VirtualFreeEx(self.process, self.address, 0, MEM_RELEASE) };
        }
    }
}

fn va_to_rva(va: usize) -> usize {
    va - IMAGE_BASE
}

fn read_memory(handle: HANDLE, address: usize, length: usize) -> Result<Vec<u8>, String> {
    let mut bytes = vec![0u8; length];
    let mut bytes_read = 0usize;
    unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            bytes.as_mut_ptr() as *mut _,
            length,
            Some(&mut bytes_read),
        )
        .map_err(|error| format!("ReadProcessMemory failed at {address:#x}: {error}"))?;
    }

    if bytes_read != length {
        return Err(format!(
            "ReadProcessMemory short read at {address:#x}: {bytes_read}/{length}"
        ));
    }

    Ok(bytes)
}

fn write_memory(
    handle: HANDLE,
    address: *mut core::ffi::c_void,
    bytes: &[u8],
) -> Result<(), String> {
    let mut bytes_written = 0usize;
    unsafe {
        WriteProcessMemory(
            handle,
            address,
            bytes.as_ptr() as *const _,
            bytes.len(),
            Some(&mut bytes_written),
        )
        .map_err(|error| format!("WriteProcessMemory failed: {error}"))?;
    }

    if bytes_written != bytes.len() {
        return Err(format!(
            "WriteProcessMemory short write: {bytes_written}/{}",
            bytes.len()
        ));
    }

    Ok(())
}

fn push_u32(code: &mut Vec<u8>, value: u32) {
    code.extend_from_slice(&value.to_le_bytes());
}

fn build_call_stub(
    action: IniCall,
    character_address: u32,
    ui_singleton: u32,
    target_address: u32,
) -> Vec<u8> {
    let mut code = Vec::with_capacity(32);
    code.extend_from_slice(&[0x9C, 0x60]); // pushfd; pushad
    code.push(0x68); // push character name
    push_u32(&mut code, character_address);

    match action {
        IniCall::Save => {
            code.push(0x68); // push UI manager (first argument)
            push_u32(&mut code, ui_singleton);
            code.push(0xB8); // mov eax, SaveCharacterIni
            push_u32(&mut code, target_address);
            code.extend_from_slice(&[0xFF, 0xD0]); // call eax; callee pops both arguments
        }
        IniCall::Reload => {
            code.push(0xB8); // mov eax, ReloadCharacterIni wrapper
            push_u32(&mut code, target_address);
            code.extend_from_slice(&[0xFF, 0xD0, 0x83, 0xC4, 0x04]); // call eax; add esp, 4
        }
    }

    code.extend_from_slice(&[
        0x61, // popad
        0x9D, // popfd
        0xB8, 0x01, 0x00, 0x00, 0x00, // mov eax, 1 (success)
        0xC2, 0x04, 0x00, // ret 4
    ]);
    code
}

fn validate_entry_points(handle: HANDLE, module_base: usize) -> Result<(), String> {
    let save_address = module_base + va_to_rva(SAVE_CHARACTER_INI_VA);
    let reload_address = module_base + va_to_rva(RELOAD_CHARACTER_INI_WRAPPER_VA);
    let save_prefix = read_memory(handle, save_address, 3)?;
    let reload_prefix = read_memory(handle, reload_address, 7)?;

    if save_prefix != [0x55, 0x8B, 0xEC] {
        return Err(format!(
            "Unsupported game1127.dll: INI save signature mismatch at {save_address:#x}"
        ));
    }
    if reload_prefix[0] != 0xA1 || reload_prefix[5..7] != [0x85, 0xC0] {
        return Err(format!(
            "Unsupported game1127.dll: INI reload signature mismatch at {reload_address:#x}"
        ));
    }

    Ok(())
}

fn call_character_ini(
    process_id: u32,
    character_name: &str,
    action: IniCall,
) -> Result<(), String> {
    if process_id == 0 {
        return Err("DAoC process ID is 0".to_string());
    }
    if character_name.is_empty() || character_name.bytes().any(|byte| byte == 0) {
        return Err("Character name is empty or contains a NUL byte".to_string());
    }
    if !character_name.is_ascii() {
        return Err("Character name must be ASCII for the 1.127 client".to_string());
    }

    let module_base = super::patcher::get_module_base_address(process_id, MODULE_NAME)
        .ok_or_else(|| format!("{MODULE_NAME} module base not found for PID {process_id}"))?;
    let access = PROCESS_CREATE_THREAD
        | PROCESS_QUERY_INFORMATION
        | PROCESS_VM_OPERATION
        | PROCESS_VM_READ
        | PROCESS_VM_WRITE;
    let process = ProcessHandle(
        unsafe { OpenProcess(access, false, process_id) }
            .map_err(|error| format!("OpenProcess failed for PID {process_id}: {error}"))?,
    );

    validate_entry_points(process.0, module_base)?;

    let singleton_address = module_base + va_to_rva(UI_SINGLETON_VA);
    let singleton_bytes = read_memory(process.0, singleton_address, 4)?;
    let ui_singleton = u32::from_le_bytes(singleton_bytes.try_into().unwrap());
    if ui_singleton == 0 {
        return Err("DAoC UI manager is not initialized".to_string());
    }

    let remote_address = unsafe {
        VirtualAllocEx(
            process.0,
            None,
            REMOTE_ALLOCATION_SIZE,
            MEM_COMMIT | MEM_RESERVE,
            PAGE_EXECUTE_READWRITE,
        )
    };
    if remote_address.is_null() {
        return Err("VirtualAllocEx failed for INI call stub".to_string());
    }
    let mut allocation = RemoteAllocation {
        process: process.0,
        address: remote_address,
        release_on_drop: true,
    };

    let mut character_bytes = character_name.as_bytes().to_vec();
    character_bytes.push(0);
    let remote_character =
        (remote_address as usize + REMOTE_CHARACTER_OFFSET) as *mut core::ffi::c_void;
    write_memory(process.0, remote_character, &character_bytes)?;

    let target_address = module_base
        + va_to_rva(match action {
            IniCall::Save => SAVE_CHARACTER_INI_VA,
            IniCall::Reload => RELOAD_CHARACTER_INI_WRAPPER_VA,
        });
    let stub = build_call_stub(
        action,
        remote_character as usize as u32,
        ui_singleton,
        target_address as u32,
    );
    write_memory(process.0, remote_address, &stub)?;

    let thread_fn: unsafe extern "system" fn(*mut core::ffi::c_void) -> u32 =
        unsafe { std::mem::transmute(remote_address) };
    let remote_thread = unsafe {
        CreateRemoteThread(process.0, None, 0, Some(thread_fn), None, 0, None)
            .map_err(|error| format!("CreateRemoteThread failed: {error}"))?
    };

    let wait_result = unsafe { WaitForSingleObject(remote_thread, REMOTE_CALL_TIMEOUT_MS) };
    if wait_result.0 != 0 {
        allocation.release_on_drop = false;
        let _ = unsafe { CloseHandle(remote_thread) };
        return Err(format!(
            "DAoC INI {:?} call timed out (wait result {:#x}); remote memory retained for safety",
            action, wait_result.0
        ));
    }

    let mut exit_code = 0u32;
    let exit_code_result = unsafe { GetExitCodeThread(remote_thread, &mut exit_code) };
    let _ = unsafe { CloseHandle(remote_thread) };
    exit_code_result.map_err(|error| format!("GetExitCodeThread failed: {error}"))?;

    if exit_code != 1 {
        return Err(format!(
            "DAoC INI {:?} call returned unexpected exit code {exit_code:#x}",
            action
        ));
    }

    log::info!(
        "[ClientINI] {:?} completed pid={} character={} moduleBase={:#x}",
        action,
        process_id,
        character_name,
        module_base
    );
    Ok(())
}

pub fn save_character_ini(process_id: u32, character_name: &str) -> Result<(), String> {
    call_character_ini(process_id, character_name, IniCall::Save)
}

pub fn reload_character_ini(process_id: u32, character_name: &str) -> Result<(), String> {
    call_character_ini(process_id, character_name, IniCall::Reload)
}

unsafe extern "system" fn find_game_window(window: HWND, value: LPARAM) -> BOOL {
    let search = unsafe { &mut *(value.0 as *mut WindowSearch) };
    let mut process_id = 0;
    unsafe { GetWindowThreadProcessId(window, Some(&mut process_id)) };

    if process_id == search.process_id && unsafe { IsWindowVisible(window).as_bool() } {
        search.window = window;
        return BOOL(0);
    }

    BOOL(1)
}

fn get_game_window_and_thread(process_id: u32) -> Result<(HWND, u32), String> {
    let mut search = WindowSearch {
        process_id,
        window: HWND::default(),
    };
    // EnumWindows returns FALSE when the callback asks it to stop. The
    // windows crate represents that as an Err even when GetLastError is 0,
    // so inspect the window selected by the callback before treating it as a
    // real enumeration failure.
    let enumeration_result = unsafe {
        EnumWindows(
            Some(find_game_window),
            LPARAM((&mut search as *mut WindowSearch) as isize),
        )
    };

    if search.window.0.is_null() {
        if let Err(error) = enumeration_result {
            return Err(format!("EnumWindows failed: {error}"));
        }
        return Err(format!(
            "Could not find a visible DAoC game window for PID {process_id}"
        ));
    }

    let ui_thread_id = unsafe { GetWindowThreadProcessId(search.window, None) };
    if ui_thread_id == 0 {
        return Err(format!(
            "Could not get the UI thread for DAoC game window (PID {process_id})"
        ));
    }

    Ok((search.window, ui_thread_id))
}

fn read_u16(bytes: &[u8], offset: usize) -> Result<u16, String> {
    let value = bytes
        .get(offset..offset + 2)
        .ok_or_else(|| "Dispatcher DLL has a truncated PE header".to_string())?;
    Ok(u16::from_le_bytes(value.try_into().unwrap()))
}

fn read_u32(bytes: &[u8], offset: usize) -> Result<u32, String> {
    let value = bytes
        .get(offset..offset + 4)
        .ok_or_else(|| "Dispatcher DLL has a truncated PE header".to_string())?;
    Ok(u32::from_le_bytes(value.try_into().unwrap()))
}

fn rva_to_offset(
    bytes: &[u8],
    section_table: usize,
    section_count: usize,
    rva: u32,
) -> Result<usize, String> {
    for index in 0..section_count {
        let section = section_table + index * 40;
        let virtual_size = read_u32(bytes, section + 8)?;
        let virtual_address = read_u32(bytes, section + 12)?;
        let raw_size = read_u32(bytes, section + 16)?;
        let raw_offset = read_u32(bytes, section + 20)?;
        let section_size = virtual_size.max(raw_size);

        if rva >= virtual_address && rva < virtual_address.saturating_add(section_size) {
            return Ok(raw_offset as usize + (rva - virtual_address) as usize);
        }
    }

    Err(format!(
        "Dispatcher DLL RVA {rva:#x} is not in a PE section"
    ))
}

fn c_string_at(bytes: &[u8], offset: usize) -> Result<&str, String> {
    let tail = bytes
        .get(offset..)
        .ok_or_else(|| "Dispatcher DLL export name is out of range".to_string())?;
    let end = tail
        .iter()
        .position(|byte| *byte == 0)
        .ok_or_else(|| "Dispatcher DLL export name is unterminated".to_string())?;
    std::str::from_utf8(&tail[..end])
        .map_err(|_| "Dispatcher DLL export name is not ASCII".to_string())
}

fn dispatcher_export_rva(dispatcher_path: &Path) -> Result<u32, String> {
    let bytes = std::fs::read(dispatcher_path).map_err(|error| {
        format!(
            "Could not read dispatcher DLL {}: {error}",
            dispatcher_path.display()
        )
    })?;
    if bytes.get(0..2) != Some(b"MZ") {
        return Err("Dispatcher DLL is missing its MZ header".to_string());
    }

    let pe = read_u32(&bytes, 0x3c)? as usize;
    if bytes.get(pe..pe + 4) != Some(b"PE\0\0") {
        return Err("Dispatcher DLL is missing its PE header".to_string());
    }
    let section_count = read_u16(&bytes, pe + 6)? as usize;
    let optional_size = read_u16(&bytes, pe + 20)? as usize;
    let optional = pe + 24;
    if read_u16(&bytes, optional)? != 0x10b {
        return Err("Dispatcher DLL must be a 32-bit PE image".to_string());
    }

    let export_rva = read_u32(&bytes, optional + 96)?;
    if export_rva == 0 {
        return Err("Dispatcher DLL does not have an export table".to_string());
    }
    let section_table = optional + optional_size;
    let export = rva_to_offset(&bytes, section_table, section_count, export_rva)?;
    let name_count = read_u32(&bytes, export + 24)? as usize;
    let functions_rva = read_u32(&bytes, export + 28)?;
    let names_rva = read_u32(&bytes, export + 32)?;
    let ordinals_rva = read_u32(&bytes, export + 36)?;
    let names = rva_to_offset(&bytes, section_table, section_count, names_rva)?;
    let ordinals = rva_to_offset(&bytes, section_table, section_count, ordinals_rva)?;
    let functions = rva_to_offset(&bytes, section_table, section_count, functions_rva)?;

    for index in 0..name_count {
        let name_rva = read_u32(&bytes, names + index * 4)?;
        let name = c_string_at(
            &bytes,
            rva_to_offset(&bytes, section_table, section_count, name_rva)?,
        )?;
        if name == DISPATCHER_EXPORT_NAME
            || name == "ScheduleProfileReload@4"
            || name == "_ScheduleProfileReload@4"
        {
            let ordinal = read_u16(&bytes, ordinals + index * 2)? as usize;
            return read_u32(&bytes, functions + ordinal * 4);
        }
    }

    Err(format!(
        "Dispatcher DLL does not export {DISPATCHER_EXPORT_NAME}"
    ))
}

/// Queue the verified client profile loader through DAoC's own UI thread.
///
/// The remote thread here only executes the dispatch DLL's small scheduler.
/// The actual game loader runs from a synchronous WH_CALLWNDPROC hook on the
/// main game window thread, which avoids the UI-thread access violation from
/// direct CreateRemoteThread reload calls.
pub fn schedule_character_ini_reload(
    process_id: u32,
    character_name: &str,
    dispatcher_path: &Path,
) -> Result<(), String> {
    if process_id == 0 {
        return Err("DAoC process ID is 0".to_string());
    }
    if character_name.is_empty() || character_name.len() >= 64 || !character_name.is_ascii() {
        return Err("Character name must be 1-63 ASCII bytes for a live INI reload".to_string());
    }

    let (window, ui_thread_id) = get_game_window_and_thread(process_id)?;
    super::blackthorn::inject_dll(
        process_id,
        &super::blackthorn::BlackthornArgs {
            dll_path: dispatcher_path.to_path_buf(),
        },
    )?;

    let module_base = super::patcher::get_module_base_address(process_id, DISPATCHER_MODULE_NAME)
        .ok_or_else(|| {
        format!("{DISPATCHER_MODULE_NAME} module base not found for PID {process_id}")
    })?;
    let export_rva = dispatcher_export_rva(dispatcher_path)?;
    let entry_point = module_base + export_rva as usize;

    let access = PROCESS_CREATE_THREAD
        | PROCESS_QUERY_INFORMATION
        | PROCESS_VM_OPERATION
        | PROCESS_VM_READ
        | PROCESS_VM_WRITE;
    let process = ProcessHandle(
        unsafe { OpenProcess(access, false, process_id) }
            .map_err(|error| format!("OpenProcess failed for PID {process_id}: {error}"))?,
    );
    let remote_address = unsafe {
        VirtualAllocEx(
            process.0,
            None,
            std::mem::size_of::<ProfileReloadRequest>(),
            MEM_COMMIT | MEM_RESERVE,
            PAGE_EXECUTE_READWRITE,
        )
    };
    if remote_address.is_null() {
        return Err("VirtualAllocEx failed for UI-thread reload request".to_string());
    }
    let allocation = RemoteAllocation {
        process: process.0,
        address: remote_address,
        release_on_drop: true,
    };

    let mut request = ProfileReloadRequest {
        ui_thread_id,
        window_handle: window.0 as usize as u32,
        character_name: [0; 64],
    };
    request.character_name[..character_name.len()].copy_from_slice(character_name.as_bytes());
    let request_bytes = unsafe {
        std::slice::from_raw_parts(
            (&request as *const ProfileReloadRequest).cast::<u8>(),
            std::mem::size_of::<ProfileReloadRequest>(),
        )
    };
    write_memory(process.0, remote_address, request_bytes)?;

    let thread_fn: unsafe extern "system" fn(*mut core::ffi::c_void) -> u32 =
        unsafe { std::mem::transmute(entry_point) };
    let remote_thread = unsafe {
        CreateRemoteThread(
            process.0,
            None,
            0,
            Some(thread_fn),
            Some(remote_address),
            0,
            None,
        )
        .map_err(|error| format!("CreateRemoteThread for UI dispatcher failed: {error}"))?
    };
    let wait_result = unsafe { WaitForSingleObject(remote_thread, REMOTE_CALL_TIMEOUT_MS) };
    if wait_result.0 != 0 {
        let _ = unsafe { CloseHandle(remote_thread) };
        return Err(format!(
            "DAoC UI reload dispatcher timed out (wait result {:#x})",
            wait_result.0
        ));
    }

    let mut exit_code = 0u32;
    let exit_code_result = unsafe { GetExitCodeThread(remote_thread, &mut exit_code) };
    let _ = unsafe { CloseHandle(remote_thread) };
    exit_code_result.map_err(|error| format!("GetExitCodeThread failed: {error}"))?;
    if exit_code != 1 {
        return Err(match exit_code {
            2 => "DAoC UI reload was already queued".to_string(),
            _ => format!("DAoC UI reload dispatcher returned {exit_code:#x}"),
        });
    }

    log::info!(
        "[ClientINI] UI-thread reload completed pid={} character={} window={:#x} thread={}",
        process_id,
        character_name,
        window.0 as usize,
        ui_thread_id
    );
    drop(allocation);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reload_stub_cleans_its_cdecl_character_argument() {
        let stub = build_call_stub(IniCall::Reload, 0x1122_3344, 0x5566_7788, 0x0047_E632);
        assert!(stub.windows(3).any(|bytes| bytes == [0x83, 0xC4, 0x04]));
        assert_eq!(&stub[stub.len() - 3..], &[0xC2, 0x04, 0x00]);
    }

    #[test]
    fn save_stub_passes_character_then_ui_manager() {
        let stub = build_call_stub(IniCall::Save, 0x1122_3344, 0x5566_7788, 0x004C_1844);
        assert_eq!(&stub[2..7], &[0x68, 0x44, 0x33, 0x22, 0x11]);
        assert_eq!(&stub[7..12], &[0x68, 0x88, 0x77, 0x66, 0x55]);
        assert!(!stub.windows(3).any(|bytes| bytes == [0x83, 0xC4, 0x08]));
    }
}
