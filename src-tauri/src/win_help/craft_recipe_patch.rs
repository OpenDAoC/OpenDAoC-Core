use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::Debug::{
    FlushInstructionCache, ReadProcessMemory, WriteProcessMemory,
};
use windows::Win32::System::Memory::{
    VirtualAllocEx, VirtualProtectEx, MEM_COMMIT, MEM_RESERVE, PAGE_EXECUTE_READWRITE,
    PAGE_PROTECTION_FLAGS,
};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_ALL_ACCESS};

const CRAFT_RECIPE_ADD_VA: usize = 0x0043_5886;
const CRAFT_RECIPE_LEA_VA: usize = 0x0043_5889;
const CRAFT_RECIPE_RESUME_VA: usize = 0x0043_588F;
const ADD_EXPECTED: [u8; 3] = [0x83, 0xC7, 0x1E];
const LEA_EXPECTED: [u8; 6] = [0x8D, 0x9E, 0x1C, 0x17, 0x00, 0x00];

struct ProcessHandle(HANDLE);

impl Drop for ProcessHandle {
    fn drop(&mut self) {
        let _ = unsafe { CloseHandle(self.0) };
    }
}

fn read_memory(handle: HANDLE, address: usize, length: usize) -> Result<Vec<u8>, String> {
    let mut bytes = vec![0; length];
    let mut bytes_read = 0usize;
    unsafe {
        ReadProcessMemory(
            handle,
            address as *const _,
            bytes.as_mut_ptr() as *mut _,
            length,
            Some(&mut bytes_read),
        )
        .map_err(|error| format!("ReadProcessMemory failed at 0x{address:X}: {error}"))?;
    }

    if bytes_read != length {
        return Err(format!(
            "ReadProcessMemory short read at 0x{address:X}: {bytes_read}/{length}"
        ));
    }
    Ok(bytes)
}

fn write_memory(handle: HANDLE, address: usize, bytes: &[u8]) -> Result<(), String> {
    let mut old_protection = PAGE_PROTECTION_FLAGS(0);
    unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            bytes.len(),
            PAGE_EXECUTE_READWRITE,
            &mut old_protection,
        )
        .map_err(|error| format!("VirtualProtectEx failed at 0x{address:X}: {error}"))?;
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
    let mut ignored_protection = PAGE_PROTECTION_FLAGS(0);
    let restore_result = unsafe {
        VirtualProtectEx(
            handle,
            address as *const _,
            bytes.len(),
            old_protection,
            &mut ignored_protection,
        )
    };

    write_result.map_err(|error| format!("WriteProcessMemory failed at 0x{address:X}: {error}"))?;
    restore_result
        .map_err(|error| format!("VirtualProtectEx restore failed at 0x{address:X}: {error}"))?;
    if bytes_written != bytes.len() {
        return Err(format!(
            "WriteProcessMemory short write at 0x{address:X}: {bytes_written}/{}",
            bytes.len()
        ));
    }
    Ok(())
}

fn rel32(from_next: usize, to: usize) -> Result<[u8; 4], String> {
    let displacement = (to as i64) - (from_next as i64);
    let displacement = i32::try_from(displacement)
        .map_err(|_| format!("jump from 0x{from_next:X} to 0x{to:X} is out of rel32 range"))?;
    Ok(displacement.to_le_bytes())
}

fn build_cave(cave_address: usize, resume_address: usize) -> Result<Vec<u8>, String> {
    let mut code = vec![
        0x81, 0xC7, 0xC8, 0x00, 0x00, 0x00, // add edi, 200
        0x8D, 0x9E, 0x1C, 0x17, 0x00, 0x00, // lea ebx, [esi + 0x171c]
    ];
    code.push(0xE9);
    code.extend_from_slice(&rel32(cave_address + code.len() + 4, resume_address)?);
    Ok(code)
}

fn build_lea_patch(cave_address: usize) -> Result<[u8; 6], String> {
    let mut patch = [0x90; LEA_EXPECTED.len()];
    patch[0] = 0xE9;
    patch[1..5].copy_from_slice(&rel32(CRAFT_RECIPE_LEA_VA + 5, cave_address)?);
    Ok(patch)
}

/// Extends legacy recipe visibility from craft skill +30 to +200.
///
/// The client has multiple branches that converge at the original `lea ebx, [esi + 0x171c]`.
/// The original +30 is neutralized and that shared instruction becomes the hook entry, so every
/// craft-window path receives the same +200 visibility threshold.
pub fn apply_craft_recipe_visibility_patch(process_id: u32) -> Result<(), String> {
    let handle = unsafe { OpenProcess(PROCESS_ALL_ACCESS, false, process_id) }
        .map_err(|error| format!("OpenProcess failed for PID {process_id}: {error}"))?;
    let handle = ProcessHandle(handle);

    let add_bytes = read_memory(handle.0, CRAFT_RECIPE_ADD_VA, ADD_EXPECTED.len())?;
    if add_bytes != ADD_EXPECTED {
        return Err(format!(
            "craft recipe visibility add at 0x{CRAFT_RECIPE_ADD_VA:X} did not match the supported client build"
        ));
    }
    let lea_bytes = read_memory(handle.0, CRAFT_RECIPE_LEA_VA, LEA_EXPECTED.len())?;
    if lea_bytes != LEA_EXPECTED {
        return Err(format!(
            "craft recipe visibility shared lea at 0x{CRAFT_RECIPE_LEA_VA:X} did not match the supported client build"
        ));
    }

    let cave_address = unsafe {
        VirtualAllocEx(
            handle.0,
            None,
            0x1000,
            MEM_COMMIT | MEM_RESERVE,
            PAGE_EXECUTE_READWRITE,
        )
    } as usize;
    if cave_address == 0 {
        return Err("VirtualAllocEx failed for craft recipe visibility cave".to_string());
    }

    let cave = build_cave(cave_address, CRAFT_RECIPE_RESUME_VA)?;
    let lea_patch = build_lea_patch(cave_address)?;
    write_memory(handle.0, cave_address, &cave)?;
    write_memory(handle.0, CRAFT_RECIPE_ADD_VA, &[0x90; ADD_EXPECTED.len()])?;
    write_memory(handle.0, CRAFT_RECIPE_LEA_VA, &lea_patch)?;
    unsafe {
        FlushInstructionCache(handle.0, Some(cave_address as *const _), cave.len())
            .map_err(|error| format!("FlushInstructionCache cave failed: {error}"))?;
        FlushInstructionCache(
            handle.0,
            Some(CRAFT_RECIPE_ADD_VA as *const _),
            ADD_EXPECTED.len() + lea_patch.len(),
        )
        .map_err(|error| format!("FlushInstructionCache failed: {error}"))?;
    }

    log::info!(
        "[CraftRecipePatch] applied skill +30 -> skill +200 at 0x{:X}; cave=0x{:X}",
        CRAFT_RECIPE_LEA_VA,
        cave_address
    );
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn generated_jump_uses_the_shared_lea_entry_and_replays_it_in_the_cave() {
        let source = CRAFT_RECIPE_LEA_VA;
        let cave = 0x0270_0000;
        let source_patch = build_lea_patch(cave).unwrap();
        let cave_patch = build_cave(cave, CRAFT_RECIPE_RESUME_VA).unwrap();

        assert_eq!(&cave_patch[..6], &[0x81, 0xC7, 0xC8, 0x00, 0x00, 0x00]);
        assert_eq!(&cave_patch[6..12], &LEA_EXPECTED);
        let source_delta = i32::from_le_bytes(source_patch[1..5].try_into().unwrap()) as isize;
        assert_eq!(source as isize + 5 + source_delta, cave as isize);
        let resume_delta = i32::from_le_bytes(cave_patch[13..17].try_into().unwrap()) as isize;
        assert_eq!(
            cave as isize + 17 + resume_delta,
            CRAFT_RECIPE_RESUME_VA as isize
        );
    }
}
