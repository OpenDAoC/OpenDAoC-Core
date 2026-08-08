//! Runtime patch for the DAoC vehicle-removal safety branch.
//!
//! This changes only the running game1127.dll process. The client file on
//! disk is never modified.

use super::patcher;

const MODULE_NAME: &str = "game1127.dll";
const IMAGE_BASE: usize = 0x0040_0000;

// 0042F6AC: test al, al
// 0042F6AE: jne 0042F70C
//
// The jump currently enters the forced-removal message/dismount block when
// IsPositionNearAndPathClear returns false. Make it unconditional so the
// client continues through the normal position-update path instead.
const VEHICLE_REMOVAL_BRANCH_VA: usize = 0x0042_F6AE;
const EXPECTED_BRANCH: [u8; 2] = [0x75, 0x5C];
const PATCHED_BRANCH: [u8; 2] = [0xEB, 0x5C];

fn bytes_to_hex(bytes: &[u8]) -> String {
    bytes
        .iter()
        .map(|byte| format!("{byte:02X}"))
        .collect::<Vec<_>>()
        .join(" ")
}

/// Installs the vehicle-removal bypass in the running client process.
pub fn apply_siege_vehicle_patch(process_id: u32) -> Result<usize, String> {
    if process_id == 0 {
        return Err("DAoC is not running".to_string());
    }

    // The patch is installed while the main process is suspended. ToolHelp and PSAPI may not enumerate the suspended main image yet, but this client is linked at the fixed PE image base used by the other startup patches.
    let module_base = IMAGE_BASE;

    let target_address = module_base + (VEHICLE_REMOVAL_BRANCH_VA - IMAGE_BASE);
    let current = patcher::read_memory(process_id, target_address, EXPECTED_BRANCH.len())?;

    if current.as_slice() == PATCHED_BRANCH.as_slice() {
        log::debug!(
            "[SiegeVehiclePatch] already installed at 0x{target_address:X} for pid={process_id}"
        );
        return Ok(target_address);
    }

    if current.as_slice() != EXPECTED_BRANCH.as_slice() {
        return Err(format!(
            "vehicle-removal branch at 0x{VEHICLE_REMOVAL_BRANCH_VA:X} did not match expected bytes. expected=[{}] current=[{}]",
            bytes_to_hex(&EXPECTED_BRANCH),
            bytes_to_hex(&current)
        ));
    }

    patcher::write_memory(process_id, target_address, &PATCHED_BRANCH)
        .map_err(|error| format!("failed to patch vehicle-removal branch: {error}"))?;

    log::info!(
        "[SiegeVehiclePatch] installed runtime vehicle-removal bypass at 0x{target_address:X} for pid={process_id}"
    );
    Ok(target_address)
}
