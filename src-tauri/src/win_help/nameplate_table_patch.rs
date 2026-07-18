use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};
use windows::Win32::System::Memory::{
    VirtualAllocEx, VirtualProtectEx, MEM_COMMIT, MEM_RESERVE, PAGE_EXECUTE_READWRITE,
    PAGE_PROTECTION_FLAGS, PAGE_READWRITE,
};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_ALL_ACCESS};

const IMAGE_BASE: usize = 0x0040_0000;

const OLD_TABLE_BASE: u32 = 0x0209_0D30;
const OLD_TABLE_COUNT: u32 = 0x015E;
const OLD_TABLE_STRIDE: u32 = 0x0334;
const OLD_TABLE_END: u32 = OLD_TABLE_BASE + OLD_TABLE_COUNT * OLD_TABLE_STRIDE;

const NEW_TABLE_COUNT: u32 = 0x0400;
const NEW_TABLE_BYTES: usize = NEW_TABLE_COUNT as usize * OLD_TABLE_STRIDE as usize;

#[derive(Debug, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NameplateTablePatchResult {
    pub process_id: u32,
    pub module_base: usize,
    pub table_base: u32,
    pub table_count: u32,
    pub usable_slots: u32,
    pub patches_written: usize,
    pub status: String,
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

#[derive(Clone, Copy)]
struct DwordPatch {
    va: usize,
    expected: u32,
    replacement: u32,
    label: &'static str,
}

fn va_to_rva(va: usize) -> usize {
    va - IMAGE_BASE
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

fn patch_u32(handle: HANDLE, address: usize, patch: DwordPatch) -> Result<bool, String> {
    let current = read_u32(handle, address)?;
    if current == patch.replacement {
        return Ok(false);
    }

    if current != patch.expected {
        return Err(format!(
            "unexpected {} value at {:#x}: expected {:#x}, found {:#x}",
            patch.label, patch.va, patch.expected, current
        ));
    }

    write_memory(handle, address, &patch.replacement.to_le_bytes())?;
    Ok(true)
}

fn dword_patches(new_table_base: u32) -> Vec<DwordPatch> {
    let mut patches = Vec::new();
    let new_table_end = new_table_base + NEW_TABLE_COUNT * OLD_TABLE_STRIDE;

    let old_base_refs = [
        0x0048_9891,
        0x0048_98B2,
        0x0048_9967,
        0x0048_99A9,
        0x0048_99CF,
        0x0048_99F1,
        0x0048_9A12,
        0x0048_9A3A,
        0x0048_9AB0,
        0x0079_7499,
        0x0079_A980,
    ];
    patches.extend(old_base_refs.map(|va| DwordPatch {
        va,
        expected: OLD_TABLE_BASE,
        replacement: new_table_base,
        label: "nameplate table base",
    }));

    let old_slot_one_refs = [0x0048_97F8, 0x0048_98C5];
    patches.extend(old_slot_one_refs.map(|va| DwordPatch {
        va,
        expected: OLD_TABLE_BASE + OLD_TABLE_STRIDE,
        replacement: new_table_base + OLD_TABLE_STRIDE,
        label: "nameplate table slot-one base",
    }));

    patches.push(DwordPatch {
        va: 0x0048_97D7,
        expected: OLD_TABLE_BASE + OLD_TABLE_STRIDE + 0x10,
        replacement: new_table_base + OLD_TABLE_STRIDE + 0x10,
        label: "nameplate table slot-one plus 0x10",
    });

    patches.push(DwordPatch {
        va: 0x0048_9920,
        expected: OLD_TABLE_BASE + 2 * OLD_TABLE_STRIDE - 4,
        replacement: new_table_base + 2 * OLD_TABLE_STRIDE - 4,
        label: "nameplate table slot-two cursor",
    });

    let old_end_refs = [0x0048_9816, 0x0048_98D6];
    patches.extend(old_end_refs.map(|va| DwordPatch {
        va,
        expected: OLD_TABLE_END,
        replacement: new_table_end,
        label: "nameplate table end",
    }));

    patches.push(DwordPatch {
        va: 0x0048_97EE,
        expected: OLD_TABLE_END + 0x10,
        replacement: new_table_end + 0x10,
        label: "nameplate table end plus 0x10",
    });

    patches.push(DwordPatch {
        va: 0x0048_9949,
        expected: OLD_TABLE_END + 0x330,
        replacement: new_table_end + 0x330,
        label: "nameplate table end plus 0x330",
    });

    let old_base_plus_0x28_refs = [
        0x0048_9839,
        0x0048_984D,
        0x0048_9861,
        0x0048_9875,
        0x0048_9A7C,
        0x0048_9A96,
    ];
    patches.extend(old_base_plus_0x28_refs.map(|va| DwordPatch {
        va,
        expected: OLD_TABLE_BASE + 0x28,
        replacement: new_table_base + 0x28,
        label: "nameplate table base plus 0x28",
    }));

    let old_count_refs = [
        0x0048_98A5,
        0x0048_9957,
        0x0048_999B,
        0x0048_99B9,
        0x0048_99DF,
        0x0048_9A04,
        0x0048_9A27,
        0x0048_9A6B,
        0x0048_9A88,
        0x0079_748F,
        0x0079_A976,
    ];
    patches.extend(old_count_refs.map(|va| DwordPatch {
        va,
        expected: OLD_TABLE_COUNT,
        replacement: NEW_TABLE_COUNT,
        label: "nameplate table count",
    }));

    patches
}

pub fn apply_nameplate_table_patch(process_id: u32) -> Result<NameplateTablePatchResult, String> {
    if process_id == 0 {
        return Err("DAoC is not running".to_string());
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

    let module_base = IMAGE_BASE;

    let allocation = unsafe {
        VirtualAllocEx(
            handle.handle,
            None,
            NEW_TABLE_BYTES,
            MEM_COMMIT | MEM_RESERVE,
            PAGE_READWRITE,
        )
    };
    if allocation.is_null() {
        return Err(format!(
            "VirtualAllocEx failed for {NEW_TABLE_BYTES:#x} byte nameplate table"
        ));
    }
    let new_table_base = allocation as usize;
    let new_table_base_u32 = u32::try_from(new_table_base).map_err(|_| {
        format!("nameplate table allocation address is above 32-bit range: {new_table_base:#x}")
    })?;

    let mut patches_written = 0usize;
    for patch in dword_patches(new_table_base_u32) {
        let address = module_base + va_to_rva(patch.va);
        if patch_u32(handle.handle, address, patch)? {
            patches_written += 1;
        }
    }

    let status = if patches_written == 0 {
        "already installed"
    } else {
        "installed"
    };

    Ok(NameplateTablePatchResult {
        process_id,
        module_base,
        table_base: new_table_base_u32,
        table_count: NEW_TABLE_COUNT,
        usable_slots: NEW_TABLE_COUNT - 1,
        patches_written,
        status: status.to_string(),
    })
}
