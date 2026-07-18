//! src/main.rs
use crate::commands::set_daoc_pid;

use crate::win_help::nameplate_patch::NameplateDistanceOptions;
use crate::win_help::patcher;
use crate::{DAOCProcessId, APP_HANDLE};

use anyhow::Result;

use serde::Deserialize;
use std::collections::HashMap;

use std::os::windows::ffi::OsStrExt;
use std::path::Path;

use std::thread;
use std::time::{Duration, Instant};

use tauri::{AppHandle, State};
use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Threading::{
    CreateProcessW, ResumeThread, WaitForSingleObject, PROCESS_CREATION_FLAGS, PROCESS_INFORMATION,
    STARTUPINFOW,
};

pub struct DaocArgs {
    /// Full path to the game1127.dll file.
    pub game_path: String,

    /// Server IP address.
    pub ip: String,

    /// Server port.
    pub port: u16,

    /// Account name.
    pub account: String,

    pub password: String,

    /// (Optional) Character name.
    pub character: Option<String>,

    /// (Optional) Realm name.
    pub realm: Option<String>,

    pub char_patch: Vec<String>,
    pub button_patch: Vec<String>,
    pub nameplate_distance_patch: Option<NameplateDistanceOptions>,
}

#[derive(Deserialize)]
struct MemPatches {
    patch: Vec<String>,
}

struct Patch {
    offset: usize,
    op: Vec<u8>,
    description: String,
}

const CLASSIC_ICONS_RUNTIME_SOURCE: usize = 0x4FB6F2;
const CLASSIC_ICONS_RUNTIME_CAVE: usize = 0x5DFB05;
const CLASSIC_ICONS_OPTIONS_SOURCE: usize = 0x55F4FB;
const CLASSIC_ICONS_OPTIONS_CAVE: usize = 0x5DFB20;
const TRAINER_MOVE_CLOSE_BRANCH_OFFSET: usize = 0x3850F;
const TRAINER_MOVE_CLOSE_BRANCH_EXPECTED: u8 = 0x74;
const TRAINER_MOVE_CLOSE_BRANCH_PATCHED: u8 = 0xEB;

fn bytes_to_hex(bytes: &[u8]) -> String {
    bytes
        .iter()
        .map(|byte| format!("{:02X}", byte))
        .collect::<Vec<_>>()
        .join(" ")
}

fn write_checked_memory_patch(
    process_id: u32,
    address: usize,
    expected: &[u8],
    patch: &[u8],
    label: &str,
) -> Result<(), String> {
    let current = patcher::read_memory(process_id, address, expected.len())?;
    if current == patch {
        log::debug!(
            "[ClassicIconsDefaultPatch] {} already applied at 0x{:X}",
            label,
            address
        );
        return Ok(());
    }
    if current != expected {
        return Err(format!(
            "{} bytes at 0x{:X} did not match expected. expected=[{}] current=[{}]",
            label,
            address,
            bytes_to_hex(expected),
            bytes_to_hex(&current)
        ));
    }

    patcher::write_memory(process_id, address, patch)
        .map_err(|e| format!("Failed to write {} at 0x{:X}: {}", label, address, e))
}

fn apply_trainer_window_move_patch(process_id: u32, base_address: usize) -> Result<(), String> {
    let target_address = base_address + TRAINER_MOVE_CLOSE_BRANCH_OFFSET;
    let expected = [TRAINER_MOVE_CLOSE_BRANCH_EXPECTED];
    let patch = [TRAINER_MOVE_CLOSE_BRANCH_PATCHED];
    let current = patcher::read_memory(process_id, target_address, expected.len())?;

    if current.as_slice() == patch.as_slice() {
        log::debug!(
            "[TrainerMovePatch] already applied at 0x{:X}",
            target_address
        );
        return Ok(());
    }

    if current.as_slice() != expected.as_slice() {
        return Err(format!(
            "trainer move-close branch at 0x{:X} did not match expected. expected=[{}] current=[{}]",
            target_address,
            bytes_to_hex(&expected),
            bytes_to_hex(&current)
        ));
    }

    patcher::write_memory(process_id, target_address, &patch).map_err(|e| {
        format!(
            "Failed to write trainer move-close branch patch at 0x{:X}: {}",
            target_address, e
        )
    })?;

    log::info!(
        "[TrainerMovePatch] Applied trainer window movement patch at 0x{:X}",
        target_address
    );
    Ok(())
}

fn apply_classic_icons_default_patch(process_id: u32) -> Result<(), String> {
    const RUNTIME_SOURCE_EXPECTED: [u8; 6] = [0x57, 0x57, 0x8D, 0x45, 0xF0, 0x50];
    const RUNTIME_SOURCE_PATCH: [u8; 6] = [0xE9, 0x0E, 0x44, 0x0E, 0x00, 0x90];
    const RUNTIME_CAVE_EXPECTED: [u8; 12] = [0xCC; 12];
    const RUNTIME_CAVE_PATCH: [u8; 12] = [
        0x57, 0x6A, 0x01, 0x8D, 0x45, 0xF0, 0x50, 0xE9, 0xE7, 0xBB, 0xF1, 0xFF,
    ];

    const OPTIONS_SOURCE_EXPECTED: [u8; 7] = [0x33, 0xC0, 0x50, 0x50, 0x89, 0x45, 0xE8];
    const OPTIONS_SOURCE_PATCH: [u8; 7] = [0xE9, 0x20, 0x06, 0x08, 0x00, 0x90, 0x90];
    const OPTIONS_CAVE_EXPECTED: [u8; 13] = [0xCC; 13];
    const OPTIONS_CAVE_PATCH: [u8; 13] = [
        0x33, 0xC0, 0x50, 0x6A, 0x01, 0x89, 0x45, 0xE8, 0xE9, 0xD5, 0xF9, 0xF7, 0xFF,
    ];

    write_checked_memory_patch(
        process_id,
        CLASSIC_ICONS_RUNTIME_CAVE,
        &RUNTIME_CAVE_EXPECTED,
        &RUNTIME_CAVE_PATCH,
        "runtime cave stub",
    )?;
    write_checked_memory_patch(
        process_id,
        CLASSIC_ICONS_RUNTIME_SOURCE,
        &RUNTIME_SOURCE_EXPECTED,
        &RUNTIME_SOURCE_PATCH,
        "runtime default trampoline",
    )?;
    write_checked_memory_patch(
        process_id,
        CLASSIC_ICONS_OPTIONS_CAVE,
        &OPTIONS_CAVE_EXPECTED,
        &OPTIONS_CAVE_PATCH,
        "options cave stub",
    )?;
    write_checked_memory_patch(
        process_id,
        CLASSIC_ICONS_OPTIONS_SOURCE,
        &OPTIONS_SOURCE_EXPECTED,
        &OPTIONS_SOURCE_PATCH,
        "options default trampoline",
    )?;

    log::info!(
        "[ClassicIconsDefaultPatch] ClassicIcons missing-key default patched to 1 for pid={}",
        process_id
    );
    Ok(())
}

fn app_handle<'a>() -> &'a AppHandle {
    APP_HANDLE.get().unwrap()
}

pub fn start_daoc(
    args: DaocArgs,
    daoc_state: State<DAOCProcessId>,
) -> Result<(), Box<dyn std::error::Error>> {
    // 1. Prepare process information and arguments
    let path = Path::new(&args.game_path);
    let working_dir = path.parent().unwrap_or_else(|| Path::new("."));

    let mut si = STARTUPINFOW::default();
    si.cb = std::mem::size_of::<STARTUPINFOW>() as u32;
    let mut pi = PROCESS_INFORMATION::default();
    log::debug!(
        "[WinGameDLL] logging into {} with user {} and pass {}",
        args.ip,
        args.account,
        args.password
    );
    let game_args = format!(
        "{} {} 42 {} {} {} {}",
        if args.ip.contains("localhost") {
            "127.0.0.1"
        } else {
            &args.ip
        },
        args.port,
        args.account,
        args.password,
        args.character.as_deref().unwrap_or(""),
        args.realm.as_deref().unwrap_or("")
    );
    let mut command_line: Vec<u16> = format!("\"{}\" {}", args.game_path, game_args)
        .encode_utf16()
        .collect();
    command_line.push(0); // Null terminator

    let working_dir_ws: Vec<u16> = working_dir
        .as_os_str()
        .encode_wide()
        .chain(Some(0))
        .collect();

    let create_flags = PROCESS_CREATION_FLAGS(0x0000_0004); // CREATE_SUSPENDED

    // 2. Create the process in a suspended state
    log::info!("🛡️ Starting DAOC...{}", game_args);
    unsafe {
        CreateProcessW(
            PCWSTR::null(),
            Some(PWSTR::from_raw(command_line.as_mut_ptr())),
            None,
            None,
            false,
            create_flags,
            None,
            PCWSTR(working_dir_ws.as_ptr()),
            &si,
            &mut pi,
        )?;
    }
    log::debug!(
        "Process created with ID: {}. Applying patches...",
        pi.dwProcessId
    );

    set_daoc_pid(daoc_state.clone(), pi.dwProcessId);

    // Keep the original trusted handle because the process DACL below will
    // deny later OpenProcess calls requesting VM read/write or injection
    // rights. Existing handles remain valid, so current runtime patches can
    // continue using this handle through patcher.rs.
    patcher::set_trusted_process_handle(pi.dwProcessId, pi.hProcess);

    // Start the injected-input monitor. This is best-effort only: it should
    // never block the game from launching.
    let _ = crate::win_help::antimacro::start(pi.dwProcessId, &args.account);

    // 3. Define and apply patches
    //let mut patches = HashMap::new();
    let mut disable_encryption = patcher::Patch {
        name: "DisableEncryption".to_string(),
        start: 0x40F000,
        end: 0x414000,
        signature: vec![
            Some(80),
            Some(199),
            Some(5),
            None,
            None,
            None,
            None,
            Some(2),
            Some(0),
            Some(0),
            Some(0),
            Some(232),
            None,
            None,
            None,
            None,
            Some(89),
            Some(199),
            Some(5),
            None,
            None,
            None,
            None,
            Some(3),
            Some(0),
            Some(0),
            Some(0),
        ],
        changes: HashMap::from([(7, 1), (23, 1)]),
        ..Default::default()
    };

    match patcher::apply(pi.hProcess, &mut disable_encryption) {
        Ok(addr) => log::debug!("✅ Patch 'DisableEncryption' applied at 0x{:X}", addr),
        Err(e) => log::error!("❌ Failed to apply patch: {:?}", e),
    }

    if let Err(e) = crate::win_help::game_icon_patch::apply_game_icon_resource_patch(pi.dwProcessId)
    {
        unsafe {
            use windows::Win32::System::Threading::TerminateProcess;
            let _ = TerminateProcess(pi.hProcess, 1);
            let _ = CloseHandle(pi.hProcess);
            let _ = CloseHandle(pi.hThread);
        }
        return Err(format!("game icon patch failed: {e}").into());
    }

    if let Err(e) = apply_classic_icons_default_patch(pi.dwProcessId) {
        log::error!("[ClassicIconsDefaultPatch] Failed to apply patch: {}", e);
        unsafe {
            use windows::Win32::System::Threading::TerminateProcess;
            let _ = TerminateProcess(pi.hProcess, 1);
            let _ = CloseHandle(pi.hProcess);
            let _ = CloseHandle(pi.hThread);
        }
        return Err(format!("classic icons default patch failed: {e}").into());
    }
    match crate::win_help::nameplate_table_patch::apply_nameplate_table_patch(pi.dwProcessId) {
        Ok(result) => log::info!(
            "[NameplateTablePatch] {} table_base={:#x} table_count={} usable_slots={} patches={}",
            result.status,
            result.table_base,
            result.table_count,
            result.usable_slots,
            result.patches_written
        ),
        Err(e) => {
            log::error!("[NameplateTablePatch] Failed to apply patch: {}", e);
            unsafe {
                use windows::Win32::System::Threading::TerminateProcess;
                let _ = TerminateProcess(pi.hProcess, 1);
                let _ = CloseHandle(pi.hProcess);
                let _ = CloseHandle(pi.hThread);
            }
            return Err(format!("nameplate table patch failed: {e}").into());
        }
    }

    if let Err(e) = crate::win_help::siege_vehicle_patch::apply_siege_vehicle_patch(pi.dwProcessId)
    {
        log::error!("[SiegeVehiclePatch] Failed to apply patch: {}", e);
        unsafe {
            use windows::Win32::System::Threading::TerminateProcess;
            let _ = TerminateProcess(pi.hProcess, 1);
            let _ = CloseHandle(pi.hProcess);
            let _ = CloseHandle(pi.hThread);
        }
        return Err(format!("siege vehicle runtime patch failed: {e}").into());
    }
    if let Some(options) = args.nameplate_distance_patch {
        match crate::win_help::nameplate_patch::apply_nameplate_distance_patch(
            pi.dwProcessId,
            options,
        ) {
            Ok(result) => log::info!(
                "[NameplatePatch] {} player_range={} monster_range={}",
                result.status,
                result.player_range,
                result.monster_range
            ),
            Err(e) => log::error!("[NameplatePatch] Failed to apply patch: {}", e),
        }
    }

    if let Err(error) = crate::win_help::process_guard::protect_process(pi.hProcess) {
        log::error!("[ProcessGuard] Failed to protect game process: {}", error);
        unsafe {
            use windows::Win32::System::Threading::TerminateProcess;
            let _ = TerminateProcess(pi.hProcess, 1);
            let _ = CloseHandle(pi.hProcess);
            let _ = CloseHandle(pi.hThread);
        }
        patcher::clear_trusted_process_handle(pi.dwProcessId);
        set_daoc_pid(daoc_state.clone(), 0);
        return Err(format!("game process protection failed: {error}").into());
    }
    crate::win_help::process_guard::start_monitor(pi.dwProcessId);

    // 4. Resume the main thread to start the game
    log::debug!("Resuming process...");
    unsafe { ResumeThread(pi.hThread) };
    crate::win_help::game_icon_patch::spawn_live_window_icon_patch(pi.dwProcessId);

    log::debug!("Applying char patches after game has been resumed.");
    let cloned_pid = pi.dwProcessId.clone();

    if let Err(e) =
        apply_char_select_patches(cloned_pid, args.ip, args.char_patch, args.button_patch)
    {
        log::error!("Failed to apply character select patches: {}", e);
    }

    // 5. Wait for the game to exit and clean up handles
    log::info!("DAOC is running. Waiting for exit...");
    unsafe {
        WaitForSingleObject(pi.hProcess, u32::MAX);
        CloseHandle(pi.hProcess);
        CloseHandle(pi.hThread);
    }
    patcher::clear_trusted_process_handle(pi.dwProcessId);
    log::debug!("DAOC has exited. Goodbye!");

    Ok(())
}

fn apply_char_select_patches(
    process_id: u32,
    ip: String,
    select_patches: Vec<String>,
    button_patches: Vec<String>,
) -> Result<(), String> {
    log::debug!("--- Applying Post-Launch Client Patches ---");

    let module_name = "game1127.dll";
    let start_time = Instant::now();
    let timeout = Duration::from_secs(30);
    let mut base_address = 0;

    while start_time.elapsed() < timeout {
        if let Some(addr) = patcher::get_module_base_address(process_id, module_name) {
            base_address = addr;
            break;
        }
        log::debug!("Waiting for module '{}' to load...", module_name);
        thread::sleep(Duration::from_secs(1));
    }

    if base_address == 0 {
        return Err(format!(
            "Failed to get base address for module '{}' after {} seconds",
            module_name,
            timeout.as_secs()
        ));
    }

    if let Err(e) = apply_trainer_window_move_patch(process_id, base_address) {
        log::error!("[TrainerMovePatch] Failed to apply patch: {}", e);
    }

    let mov_zero = vec![0xC7, 0x45, 0xEC, 0x00, 0x00, 0x00, 0x00];
    let _mov_esi = vec![0x89, 0x75, 0xEC];
    let push_5a = vec![0x6A, 0x5A]; // push 5A opcode

    let mut patches: Vec<Patch> = vec![];

    for patch in select_patches {
        log::debug!("Original patch string: '{}'", patch);
        let hex_str = patch.strip_prefix("0x").unwrap_or(&patch);
        log::debug!("After strip_prefix: '{}'", hex_str);
        let offset = usize::from_str_radix(hex_str, 16)
            .map_err(|e| format!("Failed to parse patch offset '{}': {}", patch, e))?;
        log::debug!("Parsed offset: 0x{:X}", offset);
        let patch_to_push = Patch {
            op: mov_zero.clone(),
            offset,
            description: "".to_string(),
        };
        patches.push(patch_to_push);
    }

    for patch in button_patches {
        let hex_str = patch.strip_prefix("0x").unwrap_or(&patch);
        let offset = usize::from_str_radix(hex_str, 16)
            .map_err(|e| format!("Failed to parse patch offset '{}': {}", patch, e))?;
        let patch_to_push = Patch {
            op: push_5a.clone(),
            offset,
            description: "".to_string(),
        };
        patches.push(patch_to_push);
    }

    for patch in patches {
        let target_address = base_address + patch.offset;
        log::debug!(
            "Base address: 0x{:X}, Patch offset: 0x{:X}, Target address: 0x{:X}",
            base_address,
            patch.offset,
            target_address
        );
        match patcher::write_memory(process_id, target_address, &patch.op) {
            Ok(_) => log::debug!("  ✅ Patch applied successfully."),
            Err(e) => log::error!("  ❌ Failed to apply patch: {}", e),
        }
    }
    log::debug!("--- Post-Launch Client Patching Complete ---");
    Ok(())
}
