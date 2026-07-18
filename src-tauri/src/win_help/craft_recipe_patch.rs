use super::patcher;

const CRAFT_RECIPE_SOURCE_RVA: usize = 0x0003_5886;
const CRAFT_RECIPE_CAVE_RVA: usize = 0x001E_06F5;

// Original instructions:
//   add edi, 0x1e
//   lea ebx, [esi + 0x171c]
const SOURCE_EXPECTED: [u8; 9] = [0x83, 0xC7, 0x1E, 0x8D, 0x9E, 0x1C, 0x17, 0x00, 0x00];
const SOURCE_PATCH: [u8; 9] = [0xE9, 0x6A, 0xAE, 0x1A, 0x00, 0x90, 0x90, 0x90, 0x90];
const CAVE_EXPECTED: [u8; 17] = [0xCC; 17];
const CAVE_PATCH: [u8; 17] = [
    0x81, 0xC7, 0xC8, 0x00, 0x00, 0x00, // add edi, 200
    0x8D, 0x9E, 0x1C, 0x17, 0x00, 0x00, // lea ebx, [esi + 0x171c]
    0xE9, 0x89, 0x51, 0xE5, 0xFF, // jmp 0x43588f
];

fn bytes_to_hex(bytes: &[u8]) -> String {
    bytes
        .iter()
        .map(|byte| format!("{byte:02X}"))
        .collect::<Vec<_>>()
        .join(" ")
}

fn write_checked_patch(
    process_id: u32,
    address: usize,
    expected: &[u8],
    replacement: &[u8],
    label: &str,
) -> Result<bool, String> {
    let current = patcher::read_memory(process_id, address, expected.len())?;
    if current == replacement {
        return Ok(false);
    }
    if current != expected {
        return Err(format!(
            "{label} bytes at 0x{address:X} did not match expected. expected=[{}] current=[{}]",
            bytes_to_hex(expected),
            bytes_to_hex(&current)
        ));
    }

    patcher::write_memory(process_id, address, replacement)
        .map_err(|error| format!("failed to write {label} at 0x{address:X}: {error}"))?;
    Ok(true)
}

/// Extends the legacy craft window's recipe visibility from skill +30 to skill +200.
pub fn apply_craft_recipe_visibility_patch(
    process_id: u32,
    module_base: usize,
) -> Result<(), String> {
    let cave_address = module_base + CRAFT_RECIPE_CAVE_RVA;
    let source_address = module_base + CRAFT_RECIPE_SOURCE_RVA;

    // Write the cave before redirecting execution to it.
    let cave_written = write_checked_patch(
        process_id,
        cave_address,
        &CAVE_EXPECTED,
        &CAVE_PATCH,
        "craft recipe visibility cave",
    )?;
    let source_written = write_checked_patch(
        process_id,
        source_address,
        &SOURCE_EXPECTED,
        &SOURCE_PATCH,
        "craft recipe visibility trampoline",
    )?;

    let status = if cave_written || source_written {
        "applied"
    } else {
        "already applied"
    };
    log::info!(
        "[CraftRecipePatch] {} skill +30 -> skill +200 at 0x{:X}",
        status,
        source_address
    );
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn trampoline_replays_the_overwritten_instruction_and_returns_after_it() {
        assert_eq!(SOURCE_PATCH[0], 0xE9);
        assert_eq!(&SOURCE_PATCH[5..], &[0x90; 4]);
        assert_eq!(&CAVE_PATCH[..6], &[0x81, 0xC7, 0xC8, 0x00, 0x00, 0x00]);
        assert_eq!(&CAVE_PATCH[6..12], &SOURCE_EXPECTED[3..]);
        assert_eq!(CAVE_PATCH[12], 0xE9);

        let source_delta = i32::from_le_bytes(SOURCE_PATCH[1..5].try_into().unwrap()) as isize;
        let cave_delta = i32::from_le_bytes(CAVE_PATCH[13..17].try_into().unwrap()) as isize;
        assert_eq!(
            CRAFT_RECIPE_SOURCE_RVA as isize + 5 + source_delta,
            CRAFT_RECIPE_CAVE_RVA as isize
        );
        assert_eq!(
            CRAFT_RECIPE_CAVE_RVA as isize + CAVE_PATCH.len() as isize + cave_delta,
            (CRAFT_RECIPE_SOURCE_RVA + SOURCE_EXPECTED.len()) as isize
        );
    }
}
