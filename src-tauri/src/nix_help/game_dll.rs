//! Linux/Wine DAoC launch support.
use crate::commands::set_daoc_pid;
use crate::nix_help::patcher;
use crate::{DAOCProcessId, APP_HANDLE};

use nix::sys::signal::{kill, Signal};
use nix::unistd::Pid;
use std::collections::HashMap;
use std::env;
use std::ffi::OsStr;
use std::path::PathBuf;
use std::process::{Child, Command, Stdio};
use std::thread;
use std::time::{Duration, Instant};
use sysinfo::{Process, System};
use tauri::{AppHandle, State};

const DAOC_PROCESS_NAME: &str = "game1127.dll";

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
    pub nameplate_distance_patch: Option<()>,
    pub custom_command: Option<String>,
}

pub fn app_handle<'a>() -> &'a AppHandle {
    APP_HANDLE.get().unwrap()
}

fn command_exists(command: &str) -> bool {
    if let Some(paths) = env::var_os("PATH") {
        for path in env::split_paths(&paths) {
            if path.join(command).is_file() {
                return true;
            }
        }
    }

    false
}

fn resolve_game_runner() -> Result<String, String> {
    if let Ok(runner) = env::var("BT_LAUNCHER_GAME_RUNNER") {
        let trimmed = runner.trim();
        if !trimmed.is_empty() {
            return Ok(trimmed.to_string());
        }
    }

    if command_exists("umu-run") {
        return Ok("umu-run".to_string());
    }

    if command_exists("wine") {
        return Ok("wine".to_string());
    }

    Err(
        "No Linux game runner found. Install umu-run or wine, or set BT_LAUNCHER_GAME_RUNNER."
            .to_string(),
    )
}

fn spawn_custom_command(args: &DaocArgs) -> Result<Child, Box<dyn std::error::Error>> {
    let custom_command = args
        .custom_command
        .as_deref()
        .map(str::trim)
        .filter(|command| !command.is_empty())
        .ok_or("Custom Linux game command is empty")?;

    log::info!(
        "[LinuxGame] Starting DAoC with custom shell command: {}",
        custom_command
    );

    let mut command = Command::new("sh");
    command
        .arg("-lc")
        .arg(custom_command)
        .env("BT_DAOC_GAME_PATH", &args.game_path)
        .env("BT_DAOC_SERVER_IP", &args.ip)
        .env("BT_DAOC_SERVER_PORT", args.port.to_string())
        .env("BT_DAOC_ACCOUNT", &args.account)
        .env("BT_DAOC_PASSWORD", &args.password)
        .env("BT_DAOC_CHARACTER", args.character.as_deref().unwrap_or(""))
        .env("BT_DAOC_REALM", args.realm.as_deref().unwrap_or(""))
        .stdout(Stdio::null())
        .stderr(Stdio::null());

    let game_path = PathBuf::from(&args.game_path);
    if let Some(parent) = game_path.parent() {
        command.current_dir(parent);
    }

    Ok(command.spawn().map_err(|err| {
        format!(
            "Failed to start DAoC with custom Linux command `{}`: {}",
            custom_command, err
        )
    })?)
}

fn spawn_game_runner(runner: &str, args: &DaocArgs) -> Result<Child, Box<dyn std::error::Error>> {
    log::info!(
        "[LinuxGame] Starting DAoC with runner={} game_path={} ip={} port={} account={}",
        runner,
        args.game_path,
        args.ip,
        args.port,
        args.account
    );

    let mut command = Command::new(runner);
    command
        .arg(&args.game_path)
        .arg(&args.ip)
        .arg(args.port.to_string())
        .arg("42")
        .arg(&args.account)
        .arg(&args.password)
        .arg(args.character.as_deref().unwrap_or(""))
        .arg(args.realm.as_deref().unwrap_or(""))
        .stdout(Stdio::null())
        .stderr(Stdio::null());

    let game_path = PathBuf::from(&args.game_path);
    if let Some(parent) = game_path.parent() {
        command.current_dir(parent);
    }

    Ok(command.spawn().map_err(|err| {
        format!(
            "Failed to start DAoC with runner `{}` and game path `{}`: {}",
            runner, args.game_path, err
        )
    })?)
}

fn wait_for_game_pid(
    daoc_state: State<DAOCProcessId>,
    runner_pid: u32,
    timeout: Duration,
) -> Result<u32, String> {
    let start = Instant::now();
    let mut sys = System::new_all();

    while start.elapsed() < timeout {
        sys.refresh_all();
        for process in sys.processes_by_exact_name(OsStr::new(DAOC_PROCESS_NAME)) {
            let game_pid = process.pid().as_u32();
            log::info!(
                "[LinuxGame] Found game process pid={} name={}",
                process.pid(),
                process.name().to_string_lossy()
            );
            set_daoc_pid(daoc_state.clone(), game_pid);
            return Ok(game_pid);
        }

        for process in sys.processes().values() {
            let pid = process.pid().as_u32();
            if pid == runner_pid {
                continue;
            }

            if process_mentions_daoc(process) {
                log::warn!(
                    "[LinuxGame] Falling back to DAoC process match by command line: pid={} name={}",
                    process.pid(),
                    process.name().to_string_lossy()
                );
                set_daoc_pid(daoc_state.clone(), pid);
                return Ok(pid);
            }
        }

        thread::sleep(Duration::from_millis(100));
    }

    Err(format!(
        "Timed out after {}s waiting for {} to start under Wine/umu",
        timeout.as_secs(),
        DAOC_PROCESS_NAME
    ))
}

fn process_mentions_daoc(process: &Process) -> bool {
    if process
        .name()
        .to_string_lossy()
        .eq_ignore_ascii_case(DAOC_PROCESS_NAME)
    {
        return true;
    }

    process.cmd().iter().any(|arg| {
        arg.to_string_lossy()
            .to_ascii_lowercase()
            .contains(DAOC_PROCESS_NAME)
    })
}

fn wait_for_game_process_exit(game_pid: u32) {
    let mut sys = System::new_all();
    loop {
        sys.refresh_all();
        let is_running = sys.processes().keys().any(|pid| pid.as_u32() == game_pid);
        if !is_running {
            break;
        }

        thread::sleep(Duration::from_secs(1));
    }
}

fn parse_patch_offset(kind: &str, patch: &str) -> Result<usize, String> {
    let trimmed = patch.trim();
    let hex_str = trimmed.strip_prefix("0x").unwrap_or(trimmed);
    usize::from_str_radix(hex_str, 16)
        .map_err(|err| format!("Failed to parse {} patch offset '{}': {}", kind, patch, err))
}

pub fn start_daoc(
    args: DaocArgs,
    daoc_state: State<DAOCProcessId>,
) -> Result<(), Box<dyn std::error::Error>> {
    let game_module_name = "game1127.dll";
    let custom_command_enabled = args
        .custom_command
        .as_ref()
        .is_some_and(|command| !command.trim().is_empty());
    let runner = if custom_command_enabled {
        "custom shell command".to_string()
    } else {
        resolve_game_runner()?
    };
    let mut game_process = if custom_command_enabled {
        spawn_custom_command(&args)?
    } else {
        spawn_game_runner(&runner, &args)?
    };
    let runner_pid = Pid::from_raw(game_process.id() as i32);

    log::info!(
        "[LinuxGame] Runner {} started with Linux PID: {}",
        runner,
        runner_pid
    );

    let game_pid = match wait_for_game_pid(
        daoc_state.clone(),
        game_process.id(),
        Duration::from_secs(45),
    ) {
        Ok(pid) => pid,
        Err(err) => {
            let _ = game_process.kill();
            return Err(err.into());
        }
    };

    log::debug!(
        "[LinuxGame] Suspending game process with id {}...",
        game_pid
    );
    let g_pid = Pid::from_raw(game_pid as i32);
    kill(g_pid, Signal::SIGSTOP)
        .map_err(|err| format!("Failed to suspend game process {}: {}", game_pid, err))?;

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
        Ok(addr) => log::info!(
            "[LinuxGame] Patch '{}' applied near 0x{:X}",
            disable_encryption_patch.name,
            addr
        ),
        Err(err) => log::error!("[LinuxGame] DisableEncryption patch failed: {:?}", err),
    }

    log::info!("[LinuxGame] Resuming game process...");
    kill(g_pid, Signal::SIGCONT)
        .map_err(|err| format!("Failed to resume game process {}: {}", game_pid, err))?;

    if let Err(err) = apply_char_select_patches(g_pid, args.char_patch, args.button_patch) {
        log::error!(
            "[LinuxGame] Failed to apply character select patches: {}",
            err
        );
    }

    if custom_command_enabled {
        log::info!("[LinuxGame] Game is running. Waiting for game process to exit...");
        wait_for_game_process_exit(game_pid);
        let _ = game_process.try_wait();
        log::info!("[LinuxGame] Game process exited.");
    } else {
        log::info!("[LinuxGame] Game is running. Waiting for runner process to exit...");
        game_process.wait().map_err(|err| {
            format!(
                "Failed to wait for Linux game runner process {}: {}",
                runner_pid, err
            )
        })?;
        log::info!("[LinuxGame] Game runner exited.");
    }

    Ok(())
}

fn apply_char_select_patches(
    pid: Pid,
    select_patches: Vec<String>,
    button_patches: Vec<String>,
) -> Result<(), String> {
    log::info!("[LinuxGame] Applying character selection patches");

    let module_name = "game1127.dll";
    let start_time = Instant::now();
    let timeout = Duration::from_secs(30);
    let mut base_address = 0;

    while start_time.elapsed() < timeout {
        if let Ok(addr) = patcher::find_module_base(pid, module_name) {
            base_address = addr;
            break;
        }
        log::debug!("[LinuxGame] Waiting for module '{}' to load", module_name);
        thread::sleep(Duration::from_secs(1));
    }

    if base_address == 0 {
        return Err(format!(
            "Timed out waiting for module '{}'. Patches will not be applied.",
            module_name
        ));
    }

    log::info!(
        "[LinuxGame] Found module '{}' at base address 0x{:X}",
        module_name,
        base_address
    );

    let mov_zero = vec![0xC7, 0x45, 0xEC, 0x00, 0x00, 0x00, 0x00];
    let push_5a = vec![0x6A, 0x5A];
    let mut patches: Vec<(usize, Vec<u8>, &'static str)> = Vec::new();

    for patch in select_patches {
        let offset = parse_patch_offset("select", &patch)?;
        patches.push((offset, mov_zero.clone(), "character select"));
    }

    for patch in button_patches {
        let offset = parse_patch_offset("button", &patch)?;
        patches.push((offset, push_5a.clone(), "class button"));
    }

    for (offset, mut bytes, description) in patches {
        let target_address = base_address + offset;
        log::debug!(
            "[LinuxGame] Patching {} at 0x{:X}",
            description,
            target_address
        );
        match patcher::write_memory(pid, target_address, &mut bytes) {
            Ok(_) => log::debug!("[LinuxGame] Patch applied successfully"),
            Err(err) => log::error!("[LinuxGame] Failed to apply patch: {:?}", err),
        }
    }

    Ok(())
}
