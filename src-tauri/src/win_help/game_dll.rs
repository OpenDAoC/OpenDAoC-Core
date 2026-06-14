//! src/main.rs
use crate::commands::set_daoc_pid;

use crate::win_help::nameplate_patch::NameplateDistanceOptions;
use crate::win_help::patcher;
use crate::{DAOCProcessId, APP_HANDLE};

use anyhow::Result;

use serde::Deserialize;
use std::collections::HashMap;
use std::ffi::OsStr;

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
    pub house_model_mode: String,
    pub nameplate_distance_patch: Option<NameplateDistanceOptions>,
}

fn build_environment_block(house_model_mode: &str) -> Vec<u16> {
    let mut entries: Vec<Vec<u16>> = std::env::vars_os()
        .filter(|(key, _)| {
            !key.to_string_lossy()
                .eq_ignore_ascii_case("BLACKTHORN_HOUSE_MODEL_MODE")
        })
        .map(|(key, value)| {
            let mut entry: Vec<u16> = key.encode_wide().collect();
            entry.push(b'=' as u16);
            entry.extend(value.encode_wide());
            entry.push(0);
            entry
        })
        .collect();

    let mut house_mode_entry: Vec<u16> = OsStr::new("BLACKTHORN_HOUSE_MODEL_MODE")
        .encode_wide()
        .collect();
    house_mode_entry.push(b'=' as u16);
    house_mode_entry.extend(OsStr::new(house_model_mode).encode_wide());
    house_mode_entry.push(0);
    entries.push(house_mode_entry);

    entries.sort_by(|left, right| {
        let left_key = left
            .iter()
            .position(|value| *value == b'=' as u16)
            .map(|idx| &left[..idx])
            .unwrap_or(left.as_slice());
        let right_key = right
            .iter()
            .position(|value| *value == b'=' as u16)
            .map(|idx| &right[..idx])
            .unwrap_or(right.as_slice());
        left_key.cmp(right_key)
    });

    let total_len: usize = entries.iter().map(|entry| entry.len()).sum::<usize>() + 1;
    let mut block = Vec::with_capacity(total_len);
    for entry in entries {
        block.extend(entry);
    }
    block.push(0);
    block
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

    let environment_block = build_environment_block(&args.house_model_mode);
    let env_ptr: Option<*const core::ffi::c_void> =
        Some(environment_block.as_ptr() as *const core::ffi::c_void);
    let create_flags = PROCESS_CREATION_FLAGS(0x0000_0004 | 0x0000_0400); // CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT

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
            env_ptr,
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

    // Start in-process anti-macro hooks. If hook installation fails the
    // suspended DAoC process is terminated so it cannot run unprotected.
    // Disabled
    /*
    if let Err(e) = crate::win_help::antimacro::start(pi.dwProcessId) {
        // Reset PID — the process never actually ran.
        set_daoc_pid(daoc_state, 0);
        unsafe {
            use windows::Win32::System::Threading::TerminateProcess;
            let _ = TerminateProcess(pi.hProcess, 1);
            let _ = CloseHandle(pi.hProcess);
            let _ = CloseHandle(pi.hThread);
        }
        return Err(format!("anti-macro hooks failed — aborting game launch: {}", e).into());
    }
    */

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

    // 4. Resume the main thread to start the game
    log::debug!("Resuming process...");
    unsafe { ResumeThread(pi.hThread) };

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
    log::debug!("DAOC has exited. Goodbye!");

    Ok(())
}

fn apply_char_select_patches(
    process_id: u32,
    ip: String,
    select_patches: Vec<String>,
    button_patches: Vec<String>,
) -> Result<(), String> {
    log::debug!("--- Applying Character Selection Patches ---");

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
    log::debug!("--- Character Selection Patching Complete ---");
    Ok(())
}
