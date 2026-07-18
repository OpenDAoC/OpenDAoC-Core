use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};
use windows::Win32::System::Memory::{
    VirtualProtectEx, PAGE_EXECUTE_READWRITE, PAGE_PROTECTION_FLAGS,
};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_ALL_ACCESS};

const MODULE_NAME: &str = "game1127.dll";
const IMAGE_BASE: usize = 0x0040_0000;
const HOOK_VA: usize = 0x0048_8EA1;
const CAVE_VA: usize = 0x005D_FBAE;
const PLAYER_CONST_VA: usize = 0x005D_FBE8;
const MONSTER_CONST_VA: usize = 0x005D_FBEC;
const TABLE_BASE_REF_VA: usize = 0x0048_9891;
const TABLE_COUNT_REF_VA: usize = 0x0048_98A5;
const NAMEPLATE_ENTRY_STRIDE: usize = 0x0334;
const NAMEPLATE_FLAGS_OFFSET: usize = 0x0028;
const NAMEPLATE_ROOT_OBJECT_OFFSET: usize = 0x0000;
const NAMEPLATE_MONSTER_FLAG: u32 = 0x0004;
const NAMEPLATE_CACHE_CHILD_OFFSET: usize = 0x0118;
const RANGE_ARRAY_PTR_OFFSET: usize = 0x0028;
const RANGE_SLOT0_MONSTER_OFFSET: usize = 0x0004;
const CALL_TARGET_VA: usize = 0x0047_42AB;
const RETURN_VA: usize = 0x0048_8EC0;

pub const FIXED_PLAYER_NAMEPLATE_RANGE: f32 = 1200.0;

const STOLEN_BYTES: [u8; 31] = [
    0xD9, 0x45, 0x28, 0x51, 0xD8, 0x0D, 0xAC, 0x78, 0x96, 0x00, 0x51, 0xD9, 0x5C, 0x24, 0x04, 0xD9,
    0x05, 0x84, 0x76, 0x96, 0x00, 0xD9, 0x1C, 0x24, 0x6A, 0x00, 0xE8, 0xEB, 0xB3, 0xFE, 0xFF,
];

#[derive(Debug, Clone, Copy)]
pub struct NameplateDistanceOptions {
    pub player_range: f32,
    pub monster_range: f32,
}

impl Default for NameplateDistanceOptions {
    fn default() -> Self {
        Self {
            player_range: FIXED_PLAYER_NAMEPLATE_RANGE,
            monster_range: 1200.0,
        }
    }
}

#[derive(Debug, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NameplatePatchResult {
    pub process_id: u32,
    pub module_base: usize,
    pub hook_address: usize,
    pub cave_address: usize,
    pub status: String,
    pub player_range: f32,
    pub monster_range: f32,
    pub refreshed_monster_entries: usize,
}

struct ProcessHandle {
    handle: HANDLE,
    owned: bool,
}

impl Drop for ProcessHandle {
    fn drop(&mut self) {
        if self.owned {
            let _ = unsafe { CloseHandle(self.handle) };
        }
    }
}

fn va_to_rva(va: usize) -> usize {
    va - IMAGE_BASE
}

fn rel32(from_va: usize, to_va: usize) -> [u8; 4] {
    ((to_va as isize) - ((from_va + 5) as isize)).to_le_bytes()[..4]
        .try_into()
        .expect("rel32 must be four bytes")
}

fn push_jmp_rel32(bytes: &mut Vec<u8>, from_va: usize, to_va: usize) {
    bytes.push(0xE9);
    bytes.extend_from_slice(&rel32(from_va, to_va));
}

fn push_call_rel32(bytes: &mut Vec<u8>, from_va: usize, to_va: usize) {
    bytes.push(0xE8);
    bytes.extend_from_slice(&rel32(from_va, to_va));
}

fn build_hook() -> Vec<u8> {
    let mut hook = Vec::with_capacity(STOLEN_BYTES.len());
    push_jmp_rel32(&mut hook, HOOK_VA, CAVE_VA);
    hook.resize(STOLEN_BYTES.len(), 0x90);
    hook
}

fn build_cave(options: NameplateDistanceOptions) -> Result<Vec<u8>, String> {
    let mut code = Vec::new();

    code.extend_from_slice(&[0x8B, 0x45, 0x08]); // mov eax, [ebp+08] ; nameplate entry
    code.extend_from_slice(&[0xF6, 0x40, 0x28, 0x04]); // test byte [eax+28], 04
    code.extend_from_slice(&[0x75, 0x0B]); // jne monster distance
    code.extend_from_slice(&[0xD9, 0x45, 0x28]); // fld [ebp+28]
    code.extend_from_slice(&[0xD8, 0x0D]); // fmul [player range]
    code.extend_from_slice(&(PLAYER_CONST_VA as u32).to_le_bytes());
    code.extend_from_slice(&[0xEB, 0x06]); // skip monster distance
    code.extend_from_slice(&[0xD9, 0x05]); // fld [monster range]
    code.extend_from_slice(&(MONSTER_CONST_VA as u32).to_le_bytes());
    code.extend_from_slice(&[0x51, 0x51]);
    code.extend_from_slice(&[0xD9, 0x5C, 0x24, 0x04]);
    code.extend_from_slice(&[0xD9, 0x05, 0x84, 0x76, 0x96, 0x00]); // fld 35.0
    code.extend_from_slice(&[0xD9, 0x1C, 0x24]);
    code.extend_from_slice(&[0x6A, 0x00]);
    let call_va = CAVE_VA + code.len();
    push_call_rel32(&mut code, call_va, CALL_TARGET_VA);
    let jump_va = CAVE_VA + code.len();
    push_jmp_rel32(&mut code, jump_va, RETURN_VA);

    let player_const_offset = va_to_rva(PLAYER_CONST_VA) - va_to_rva(CAVE_VA);
    let monster_const_offset = va_to_rva(MONSTER_CONST_VA) - va_to_rva(CAVE_VA);
    if code.len() > player_const_offset {
        return Err("nameplate patch cave code overlaps constants".to_string());
    }

    let mut cave = vec![0xCC; 0x50];
    cave[..code.len()].copy_from_slice(&code);
    cave[player_const_offset..player_const_offset + 4]
        .copy_from_slice(&options.player_range.to_le_bytes());
    cave[monster_const_offset..monster_const_offset + 4]
        .copy_from_slice(&options.monster_range.to_le_bytes());
    Ok(cave)
}

fn read_memory(handle: HANDLE, address: usize, length: usize) -> Result<Vec<u8>, String> {
    let mut buffer = vec![0u8; length];
    let mut bytes_read = 0usize;
    unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            buffer.as_mut_ptr() as *mut _,
            length,
            Some(&mut bytes_read),
        )
        .map_err(|e| format!("ReadProcessMemory failed at {address:#x}: {e}"))?;
    }

    if bytes_read != length {
        return Err(format!(
            "ReadProcessMemory short read at {address:#x}: {bytes_read}/{length}"
        ));
    }
    Ok(buffer)
}

fn write_memory(handle: HANDLE, address: usize, bytes: &[u8]) -> Result<(), String> {
    let mut old_protect = PAGE_PROTECTION_FLAGS(0);
    unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            bytes.len(),
            PAGE_EXECUTE_READWRITE,
            &mut old_protect,
        )
        .map_err(|e| format!("VirtualProtectEx failed at {address:#x}: {e}"))?;
    }

    let mut bytes_written = 0usize;
    let write_result = unsafe {
        WriteProcessMemory(
            handle,
            address as *const _,
            bytes.as_ptr() as *const _,
            bytes.len(),
            Some(&mut bytes_written),
        )
    };

    let mut restored_protect = PAGE_PROTECTION_FLAGS(0);
    let restore_result = unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            bytes.len(),
            old_protect,
            &mut restored_protect,
        )
    };

    write_result.map_err(|e| format!("WriteProcessMemory failed at {address:#x}: {e}"))?;
    restore_result.map_err(|e| format!("VirtualProtectEx restore failed at {address:#x}: {e}"))?;

    if bytes_written != bytes.len() {
        return Err(format!(
            "WriteProcessMemory short write at {address:#x}: {bytes_written}/{}",
            bytes.len()
        ));
    }

    Ok(())
}

fn read_u32(handle: HANDLE, address: usize) -> Result<u32, String> {
    let bytes = read_memory(handle, address, 4)?;
    Ok(u32::from_le_bytes(
        bytes
            .try_into()
            .expect("ReadProcessMemory length was already checked"),
    ))
}

fn try_read_u32(handle: HANDLE, address: usize) -> Option<u32> {
    read_u32(handle, address).ok()
}

fn refresh_existing_monster_nameplates(
    handle: HANDLE,
    module_base: usize,
    monster_range: f32,
) -> Result<usize, String> {
    let table_base = read_u32(handle, module_base + va_to_rva(TABLE_BASE_REF_VA))? as usize;
    let table_count = read_u32(handle, module_base + va_to_rva(TABLE_COUNT_REF_VA))? as usize;

    if table_base == 0 || table_count <= 1 {
        return Ok(0);
    }

    let range_bytes = monster_range.to_le_bytes();
    let mut refreshed = 0usize;

    for index in 1..table_count {
        let entry = table_base + index * NAMEPLATE_ENTRY_STRIDE;
        let Some(flags) = try_read_u32(handle, entry + NAMEPLATE_FLAGS_OFFSET) else {
            continue;
        };
        if (flags & NAMEPLATE_MONSTER_FLAG) == 0 {
            continue;
        }

        let Some(root_object_ptr) = try_read_u32(handle, entry + NAMEPLATE_ROOT_OBJECT_OFFSET)
        else {
            continue;
        };
        if root_object_ptr == 0 {
            continue;
        }

        let Some(cache_child_ptr) = try_read_u32(
            handle,
            root_object_ptr as usize + NAMEPLATE_CACHE_CHILD_OFFSET,
        ) else {
            continue;
        };
        if cache_child_ptr == 0 {
            continue;
        }

        let Some(range_array_ptr) =
            try_read_u32(handle, cache_child_ptr as usize + RANGE_ARRAY_PTR_OFFSET)
        else {
            continue;
        };
        if range_array_ptr == 0 {
            continue;
        }

        let range_address = range_array_ptr as usize + RANGE_SLOT0_MONSTER_OFFSET;
        if read_memory(handle, range_address, 4).is_err() {
            continue;
        }

        write_memory(handle, range_address, &range_bytes)?;
        refreshed += 1;
    }

    Ok(refreshed)
}

pub fn apply_nameplate_distance_patch(
    process_id: u32,
    options: NameplateDistanceOptions,
) -> Result<NameplatePatchResult, String> {
    let options = NameplateDistanceOptions {
        player_range: FIXED_PLAYER_NAMEPLATE_RANGE,
        monster_range: options.monster_range,
    };

    if process_id == 0 {
        return Err("DAoC is not running".to_string());
    }

    if !options.player_range.is_finite() || options.player_range <= 0.0 {
        return Err("player_range must be a positive finite number".to_string());
    }
    if !options.monster_range.is_finite() || options.monster_range <= 0.0 {
        return Err("monster_range must be a positive finite number".to_string());
    }

    let module_base = super::patcher::get_module_base_address(process_id, MODULE_NAME)
        .ok_or_else(|| format!("{MODULE_NAME} module base not found for PID {process_id}"))?;
    if module_base != IMAGE_BASE {
        return Err(format!(
            "{MODULE_NAME} loaded at {module_base:#x}; expected {IMAGE_BASE:#x}"
        ));
    }

    let handle = if let Some(handle) = super::patcher::trusted_process_handle(process_id) {
        ProcessHandle {
            handle,
            owned: false,
        }
    } else {
        let handle = unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id) }
            .map_err(|e| format!("OpenProcess failed for PID {process_id}: {e}"))?;
        ProcessHandle {
            handle,
            owned: true,
        }
    };

    let hook = build_hook();
    let cave = build_cave(options)?;
    let hook_address = module_base + va_to_rva(HOOK_VA);
    let cave_address = module_base + va_to_rva(CAVE_VA);
    let current_hook = read_memory(handle.handle, hook_address, STOLEN_BYTES.len())?;

    let status = if current_hook == STOLEN_BYTES {
        "installed hook"
    } else if current_hook == hook {
        "refreshed existing hook"
    } else {
        return Err(format!(
            "unexpected nameplate hook bytes at {HOOK_VA:#x}: {}",
            current_hook
                .iter()
                .map(|byte| format!("{byte:02x}"))
                .collect::<Vec<_>>()
                .join(" ")
        ));
    };

    write_memory(handle.handle, cave_address, &cave)?;
    write_memory(handle.handle, hook_address, &hook)?;
    let refreshed_monster_entries =
        refresh_existing_monster_nameplates(handle.handle, module_base, options.monster_range)?;

    Ok(NameplatePatchResult {
        process_id,
        module_base,
        hook_address,
        cave_address,
        status: if refreshed_monster_entries > 0 {
            format!("{status}; refreshed {refreshed_monster_entries} live monster nameplates")
        } else {
            status.to_string()
        },
        player_range: options.player_range,
        monster_range: options.monster_range,
        refreshed_monster_entries,
    })
}
