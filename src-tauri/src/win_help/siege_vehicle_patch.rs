//! Runtime adjustment for the DAoC siege-vehicle proximity check.
//!
//! This changes only the running game1127.dll process. The client file on
//! disk is never modified.

use super::patcher;

const MODULE_NAME: &str = "game1127.dll";
const IMAGE_BASE: usize = 0x0040_0000;

// 0042F6AC: test al, al
// 0042F6AE: jne 0042F70C
//
// Keep this conditional branch intact. The old RAM fix changed it to an
// unconditional JMP, which disabled the vehicle-removal safety path and let
// rams pass through closed geometry.
const VEHICLE_REMOVAL_BRANCH_VA: usize = 0x0042_F6AE;
const EXPECTED_BRANCH: [u8; 2] = [0x75, 0x5C];
const LEGACY_BYPASS_BRANCH: [u8; 2] = [0xEB, 0x5C];

// 0042F66F: fadd dword ptr [00967624]
// 0042F68D: fadd dword ptr [00967624]
//
// The referenced float is 256.0. These are the two extra proximity margins
// used by IsPositionNearAndPathClear. Removing both instructions keeps the
// check and its kick-out behavior, but makes the check less strict so a ram
// can move from an opened outer door toward the next door.
const POSITION_SAMPLE_OFFSETS_VA: [usize; 2] = [0x0042_F66F, 0x0042_F68D];
const EXPECTED_SAMPLE_OFFSET: [u8; 6] = [0xD8, 0x05, 0x24, 0x76, 0x96, 0x00];
const RELAXED_SAMPLE_OFFSET: [u8; 6] = [0x90; 6];

#[derive(Debug, Clone, Copy)]
pub struct SiegeVehiclePatchResult {
    pub module_base: usize,
    pub branch_restored: bool,
    pub sample_offsets_relaxed: usize,
}

fn bytes_to_hex(bytes: &[u8]) -> String {
    bytes
        .iter()
        .map(|byte| format!("{byte:02X}"))
        .collect::<Vec<_>>()
        .join(" ")
}

fn va_to_rva(virtual_address: usize) -> usize {
    virtual_address - IMAGE_BASE
}

fn describe_bytes(bytes: &[u8]) -> String {
    bytes_to_hex(bytes)
}

/// Installs the siege-vehicle proximity adjustment in the running client.
pub fn apply_siege_vehicle_patch(process_id: u32) -> Result<SiegeVehiclePatchResult, String> {
    if process_id == 0 {
        return Err("DAoC is not running".to_string());
    }

    // A suspended process may not enumerate its main image yet. Fall back to
    // the fixed image base used by this game build during initial launch.
    let module_base =
        patcher::get_module_base_address(process_id, MODULE_NAME).unwrap_or(IMAGE_BASE);
    let branch_address = module_base + va_to_rva(VEHICLE_REMOVAL_BRANCH_VA);

    // Preflight both locations before writing either one. This prevents a
    // partially applied patch when the client build is not the one we expect.
    let current_branch = patcher::read_memory(process_id, branch_address, EXPECTED_BRANCH.len())?;
    let mut sample_offsets_to_patch = Vec::new();

    let branch_restored = match current_branch.as_slice() {
        bytes if bytes == EXPECTED_BRANCH => false,
        bytes if bytes == LEGACY_BYPASS_BRANCH => true,
        bytes => {
            return Err(format!(
                "vehicle-removal branch at 0x{VEHICLE_REMOVAL_BRANCH_VA:X} did not match expected bytes. expected=[{}] legacy=[{}] current=[{}]",
                bytes_to_hex(&EXPECTED_BRANCH),
                bytes_to_hex(&LEGACY_BYPASS_BRANCH),
                describe_bytes(bytes)
            ));
        }
    };

    for virtual_address in POSITION_SAMPLE_OFFSETS_VA {
        let address = module_base + va_to_rva(virtual_address);
        let current = patcher::read_memory(process_id, address, EXPECTED_SAMPLE_OFFSET.len())?;
        match current.as_slice() {
            bytes if bytes == EXPECTED_SAMPLE_OFFSET => sample_offsets_to_patch.push(address),
            bytes if bytes == RELAXED_SAMPLE_OFFSET => {}
            bytes => {
                return Err(format!(
                    "vehicle proximity sample at 0x{virtual_address:X} did not match expected bytes. expected=[{}] relaxed=[{}] current=[{}]",
                    bytes_to_hex(&EXPECTED_SAMPLE_OFFSET),
                    bytes_to_hex(&RELAXED_SAMPLE_OFFSET),
                    describe_bytes(bytes)
                ));
            }
        }
    }

    if branch_restored {
        patcher::write_memory(process_id, branch_address, &EXPECTED_BRANCH)
            .map_err(|error| format!("failed to restore vehicle-removal branch: {error}"))?;
    }

    for address in &sample_offsets_to_patch {
        patcher::write_memory(process_id, *address, &RELAXED_SAMPLE_OFFSET)
            .map_err(|error| format!("failed to relax vehicle proximity sample: {error}"))?;
    }

    let result = SiegeVehiclePatchResult {
        module_base,
        branch_restored,
        sample_offsets_relaxed: sample_offsets_to_patch.len(),
    };
    log::info!(
        "[SiegeVehiclePatch] applied at module base 0x{:X}: branch_restored={} sample_offsets_relaxed={}",
        result.module_base,
        result.branch_restored,
        result.sample_offsets_relaxed
    );
    Ok(result)
}
