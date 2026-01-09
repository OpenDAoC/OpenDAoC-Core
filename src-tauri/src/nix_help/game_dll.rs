//! src/nix_help/game_dll.rs
use crate::commands::{get_daoc_pid, set_daoc_pid};
use crate::nix_help::patcher;
use crate::{DAOCProcessId, APP_HANDLE};

use clap::builder::OsStr;
use nix::sys::signal::{kill, Signal};
use nix::unistd::Pid;
use std::collections::HashMap;
use std::process::{Command, Stdio};
use std::ptr::{null, null_mut};
use std::thread;
use std::time::{Duration, Instant};
use sysinfo::System;
use tauri::{AppHandle, State};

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
}

pub fn app_handle<'a>() -> &'a AppHandle {
    APP_HANDLE.get().unwrap()
}

pub fn start_daoc(
    args: DaocArgs,
    daoc_state: State<DAOCProcessId>,
) -> Result<(), Box<dyn std::error::Error>> {
    let game_module_name = "game1127.dll";

    // 1. Start the game process with Wine
    let mut game_process = Command::new("umu-run")
        .arg(&args.game_path)
        .arg(&args.ip)
        .arg(args.port.to_string())
        .arg("42")
        .arg(&args.account)
        .arg(&args.password)
        .arg(args.character.as_deref().unwrap_or(""))
        .arg(args.realm.as_deref().unwrap_or(""))
        .stdout(Stdio::null())
        .stderr(Stdio::null())
        .spawn()
        .expect("Failed to start game process with Wine.");

    let umu_pid = Pid::from_raw(game_process.id() as i32);
    println!("[Launcher] Umu started with Linux PID: {}", umu_pid);
    
    let mut sys = System::new_all();
    loop {
        sys.refresh_all();
        let mut game_pid    = 0;
        for p in sys.processes_by_exact_name(&OsStr::from("game1127.dll")) {
            log::debug!("{}:{}", p.pid(), p.name().display());
            game_pid = p.pid().as_u32();
            set_daoc_pid(daoc_state.clone(), game_pid);
            break;
        }
        if game_pid != 0 {
            break;
        } 
        thread::sleep(Duration::from_millis(100)); // Give Wine time to load the module
    }
    
    let game_pid = get_daoc_pid(daoc_state);

    // 2. Suspend the game process
    log::debug!("[Launcher] Suspending game process with id {}...", game_pid);
    let g_pid = Pid::from_raw(game_pid as i32);
    kill(g_pid, Signal::SIGSTOP).expect("Failed to suspend process.");

    // 3. Define and apply the DisableEncryption patch
    let disable_encryption_patch = patcher::Patch {
        name: "DisableEncryption".to_string(),
        signature: vec![
            Some(0x50),
            Some(0xC7),
            Some(0x05),
            None,
            None,
            None,
            None,
            Some(0x02),
            Some(0x00),
            Some(0x00),
            Some(0x00),
            Some(0xE8),
            None,
            None,
            None,
            None,
            Some(0x59),
            Some(0xC7),
            Some(0x05),
            None,
            None,
            None,
            None,
            Some(0x03),
            Some(0x00),
            Some(0x00),
            Some(0x00),
        ],
        changes: HashMap::from([(7, 0x01), (23, 0x01)]),
    };

    match patcher::apply(g_pid, game_module_name, &disable_encryption_patch) {
        Ok(addr) => println!(
            "  ✅ Patch '{}' applied successfully near 0x{:X}",
            disable_encryption_patch.name, addr
        ),
        Err(e) => eprintln!("  ❌ Patcher failed: {:?}", e),
    }

    // 4. Resume the game process
    println!("[Launcher] Resuming game process...");
    kill(g_pid, Signal::SIGCONT).expect("Failed to resume process.");

    //apply_char_select_patches(game_pid);

    // 5. Wait for the game to exit
    println!("[Launcher] Game is running. Waiting for it to exit...");
    game_process
        .wait()
        .expect("Failed to wait for game process.");
    println!("[Launcher] Game has exited.");

    Ok(())
}

fn apply_char_select_patches(pid: Pid) {
    println!("--- Applying Character Selection Patches (Linux) ---");

    let module_name = "game1127.dll";
    let start_time = Instant::now();
    let timeout = Duration::from_secs(30);
    let mut base_address = 0;

    // Loop to find the module's base address
    while start_time.elapsed() < timeout {
        if let Ok(addr) = patcher::find_module_base(pid, module_name) {
            base_address = addr;
            break;
        }
        println!("Waiting for module '{}' to load...", module_name);
        thread::sleep(Duration::from_secs(1));
    }

    if base_address == 0 {
        eprintln!(
            "❌ Timed out waiting for module '{}'. Patches will not be applied.",
            module_name
        );
        return;
    }

    println!(
        "Found module '{}' at base address 0x{:X}",
        module_name, base_address
    );

    let mov_zero: [u8; 7] = [0xC7, 0x45, 0xF2, 0x00, 0x00, 0x00, 0x00];
    let mov_esi: [u8; 3] = [0x89, 0x75, 0xEC];

    let patches = vec![
        (0x1B2612, mov_zero.clone(), "Thane Frostalf"),
        (0x1B2638, mov_zero.clone(), "Thane Valkyn"),
        (0x1B28BE, mov_zero.clone(), "Zerker Kobold"),
        (0x1B2BBA, mov_zero.clone(), "SM Frostalf"),
        (0x1B2C76, mov_zero.clone(), "RM Frostalf"),
        (0x1B2DE1, mov_zero.clone(), "Healer Frostalf"),
        (0x1B2EAE, mov_zero.clone(), "SB Frostalf"),
        (0x1B2F7B, mov_zero.clone(), "Hunter Frostalf"),
        (0x1B3042, mov_zero.clone(), "BD Frostalf"),
        (0x1B3102, mov_zero.clone(), "Sham Frostalf"),
        //(0x1B30CD, mov_esi.clone(), "Sham Dwarf"),
    ];

    for (offset, mut bytes, description) in patches {
        let target_address = base_address + offset;
        println!("Patching '{}' at 0x{:X}", description, target_address);
        match patcher::write_memory(pid, target_address, &mut bytes) {
            Ok(_) => println!("  ✅ Patch applied successfully."),
            Err(e) => eprintln!("  ❌ Failed to apply patch: {:?}", e),
        }
    }
    println!("--- Character Selection Patching Complete ---");
}
