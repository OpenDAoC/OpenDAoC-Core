use ::serde::Serialize;
use anyhow::Error as AnyhowError;
use pathdiff::diff_paths;
use serde_json::json;
#[cfg(windows)]
use std::os::windows::ffi::OsStrExt;
use std::{
    env::{self},
    ffi::OsStr,
    fs::{create_dir_all, File},
    io::Write,
    net::{Ipv4Addr, ToSocketAddrs},
    ops::Deref,
    path::{Path, PathBuf},
    process::Command,
    sync::{
        atomic::{AtomicBool, AtomicI32, AtomicU32, Ordering::Relaxed},
        Arc, Mutex,
    },
    thread,
    time::{Duration, Instant, SystemTime},
};
use tauri::{
    ipc::Channel, menu::Menu, AppHandle, Emitter, Manager, State, WebviewWindow,
    WebviewWindowBuilder, Wry,
};
use tauri_plugin_window_state::{AppHandleExt, StateFlags};

use crate::discord_rpc;
use crate::updater::{
    check_live_client_status, start_combined_client_update, start_game_install,
    ClientFileDownloadEvent, LiveClientStatus,
};
use crate::win_help::windows_client_patcher::patch_custom_ui_regions;
use inputbot::KeybdKey::*;
use sysinfo::{Process, System};
use tokio;

#[cfg(target_os = "windows")]
use mslnk::ShellLink;
use raw_window_handle::{HasWindowHandle, RawWindowHandle};
#[cfg(target_os = "windows")]
use windows::{
    core::{BOOL, BSTR, HSTRING, PCWSTR},
    Win32::Foundation::{HWND, LPARAM, POINT, PROPERTYKEY, RECT, WPARAM},
    Win32::Graphics::Dwm::{DwmSetWindowAttribute, DWMWINDOWATTRIBUTE},
    Win32::System::Com::StructuredStorage::{
        PropVariantClear, PROPVARIANT, PROPVARIANT_0, PROPVARIANT_0_0, PROPVARIANT_0_0_0,
    },
    Win32::System::Com::{CoInitializeEx, CoUninitialize, COINIT_APARTMENTTHREADED},
    Win32::System::Threading::{
        AttachThreadInput, GetCurrentThreadId, GetExitCodeProcess, WaitForSingleObject, INFINITE,
    },
    Win32::System::Variant::VT_BSTR,
    Win32::UI::Shell::{
        PropertiesSystem::{
            IPropertyStore, SHGetPropertyStoreFromParsingName, GETPROPERTYSTOREFLAGS, GPS_READWRITE,
        },
        ShellExecuteExW, SEE_MASK_NOCLOSEPROCESS, SHELLEXECUTEINFOW,
    },
    Win32::UI::WindowsAndMessaging::{
        BringWindowToTop, EnumWindows, GetCursorPos, GetForegroundWindow, GetWindowRect,
        GetWindowThreadProcessId, IsIconic, IsWindowVisible, SendMessageW, SetForegroundWindow,
        ShowWindow, SW_RESTORE, SW_SHOW, SW_SHOWNA, WM_SYSCOMMAND,
    },
};
#[cfg(target_os = "windows")]
use windows::{
    Data::Xml::Dom::XmlDocument,
    UI::Notifications::{ToastNotification, ToastNotificationManager},
    UI::ViewManagement::UISettings,
};
const DWMWA_TRANSITIONS_FORCEDISABLED: u32 = 3;
const TEXT_SCALE_LOCK_INIT_SCRIPT: &str = r#"
(() => {
  const applyTextScaleLock = () => {
    const ensureStyle = () => {
      if (document.getElementById("bt-text-scale-lock")) {
        return;
      }

      const style = document.createElement("style");
      style.id = "bt-text-scale-lock";
      style.textContent = `
        html, body {
          text-size-adjust: none !important;
          -webkit-text-size-adjust: none !important;
        }
      `;
      document.head.appendChild(style);
    };

    if (document.head) {
      ensureStyle();
    } else {
      document.addEventListener("DOMContentLoaded", ensureStyle, { once: true });
    }

    document.documentElement?.style?.setProperty("text-size-adjust", "none");
    document.documentElement?.style?.setProperty("-webkit-text-size-adjust", "none");
    document.body?.style?.setProperty("text-size-adjust", "none");
    document.body?.style?.setProperty("-webkit-text-size-adjust", "none");
  };

  applyTextScaleLock();
  window.addEventListener("pageshow", applyTextScaleLock);
})();
"#;

#[cfg(target_os = "windows")]
fn windows_text_scale_factor() -> f64 {
    UISettings::new()
        .ok()
        .and_then(|settings| settings.TextScaleFactor().ok())
        .map(|factor| factor as f64)
        .filter(|factor| factor.is_finite() && *factor > 0.0)
        .unwrap_or(1.0)
}

#[cfg(not(target_os = "windows"))]
fn windows_text_scale_factor() -> f64 {
    1.0
}

#[tauri::command]
pub fn get_windows_text_scale_factor() -> f64 {
    windows_text_scale_factor()
}

#[cfg(target_os = "windows")]
fn escape_toast_xml(value: &str) -> String {
    value
        .replace('&', "&amp;")
        .replace('"', "&quot;")
        .replace('\'', "&apos;")
        .replace('<', "&lt;")
        .replace('>', "&gt;")
}

#[cfg(target_os = "windows")]
const PKEY_APP_USER_MODEL_ID: PROPERTYKEY = PROPERTYKEY {
    fmtid: windows::core::GUID::from_u128(0x9f4c2855_9f79_4b39_a8d0_e1d42de1d5f3),
    pid: 5,
};

#[cfg(windows)]
const VC_REDIST_INSTALLER_NAME: &str = "VisualCppRedist_AIO_x86_x64.exe";
#[cfg(windows)]
const EMBEDDED_VC_REDIST_INSTALLER: &[u8] =
    include_bytes!("../resources/VisualCppRedist_AIO_x86_x64.exe");

#[cfg(windows)]
fn extract_embedded_vcredist_to_temp() -> Result<PathBuf, String> {
    let temp_root = env::temp_dir().join("BlackthornLauncher");
    create_dir_all(&temp_root).map_err(|e| format!("Failed to create VC++ temp directory: {e}"))?;

    let installer_path = temp_root.join(format!(
        "{}-{}",
        std::process::id(),
        VC_REDIST_INSTALLER_NAME
    ));

    std::fs::write(&installer_path, EMBEDDED_VC_REDIST_INSTALLER)
        .map_err(|e| format!("Failed to extract embedded VC++ installer: {e}"))?;

    Ok(installer_path)
}

#[cfg(windows)]
fn run_elevated_file(file_path: &Path, working_dir: Option<&Path>) -> Result<(), String> {
    shell_launch_file(file_path, working_dir, true, true)
}

#[cfg(windows)]
fn run_vcredist_installer() -> Result<(), String> {
    let installer_path = extract_embedded_vcredist_to_temp()?;

    log::info!(
        "[Prereqs] Launching embedded VC++ installer before updater: {}",
        installer_path.display()
    );
    let launch_result = run_elevated_file(&installer_path, installer_path.parent());
    if let Err(error) = std::fs::remove_file(&installer_path) {
        log::warn!(
            "[Prereqs] Failed to remove extracted VC++ installer '{}': {}",
            installer_path.display(),
            error
        );
    }
    launch_result
}

#[cfg(windows)]
fn vcredist_runtime_files_present() -> bool {
    let windows_dir = match env::var_os("WINDIR") {
        Some(path) => PathBuf::from(path),
        None => return false,
    };

    // The launcher and BTLauncherUpdater are built as x64 in this repo, so the
    // reliable prerequisite signal is the x64 VC runtime in System32. Requiring
    // the x86-side SysWOW64 files caused false negatives on machines where the
    // updater works correctly after the redistributable install.
    let required_dlls = ["msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"];
    let runtime_dir = windows_dir.join("System32");

    required_dlls
        .iter()
        .all(|dll_name| runtime_dir.join(dll_name).is_file())
}

#[cfg(windows)]
pub(crate) fn ensure_vcredist_ready() -> Result<(), String> {
    if vcredist_runtime_files_present() {
        println!("[Prereqs] VC++ runtime check passed. Required x64 runtime DLLs are present.");
        log::info!("[Prereqs] VC++ runtime DLLs detected. Skipping bundled installer.");
        return Ok(());
    }

    println!("[Prereqs] VC++ runtime missing. Launching bundled installer.");
    run_vcredist_installer()
}

//use zip_extensions::zip_extract;

use crate::{
    constants::{
        BUG_WINDOW_NAME, CHARACTER_CUSTOMISER_WINDOW_NAME, CHARACTER_PAGE_WINDOW_NAME,
        CRAFTING_WINDOW_NAME, HIDE_ALL_NAME, INVENTORY_WINDOW_NAME, JOURNAL_WINDOW_NAME,
        LAUNCHER_WINDOW_NAME, MAP_WINDOW_NAME, MARKET_WINDOW_NAME,
    },
    tray::hide_show,
    ActiveBTUIWindows, AppState, ChatBoxUsed, Config, ConfigState, CurrentWindow, DAOCProcessId,
    DownloadProgress, KeybindThread, MouseEnabled, TrayMenu, ZoneBoundsState, APP_HANDLE,
};

#[cfg(target_os = "windows")]
type ChatInputTextAddress = crate::win_help::chat_input::ChatInputTextAddress;

#[cfg(not(target_os = "windows"))]
#[derive(Debug, Clone, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ChatInputTextAddress {
    pub address: u64,
    pub address_hex: String,
    pub encoding: String,
    pub current_text: String,
    pub adapter_address: Option<u64>,
    pub adapter_address_hex: Option<String>,
}

fn linux_display_server() -> Option<&'static str> {
    if env::var_os("WAYLAND_DISPLAY").is_some() {
        return Some("wayland");
    }

    if env::var_os("DISPLAY").is_some() {
        return Some("x11");
    }

    None
}

fn command_exists(command: &str) -> bool {
    #[cfg(windows)]
    let candidates = vec![command.to_string(), format!("{command}.exe")];
    #[cfg(not(windows))]
    let candidates = vec![command.to_string()];

    if let Some(paths) = env::var_os("PATH") {
        for path in env::split_paths(&paths) {
            for candidate_name in &candidates {
                if path.join(candidate_name).is_file() {
                    return true;
                }
            }
        }
    }

    false
}

const DAOC_PROCESS_NAME: &str = "game1127.dll";

fn daoc_process_debug_enabled() -> bool {
    env::var("BT_LAUNCHER_DAOC_PROCESS_DEBUG")
        .map(|value| {
            let value = value.trim().to_ascii_lowercase();
            matches!(value.as_str(), "1" | "true" | "yes" | "on")
        })
        .unwrap_or(false)
}

fn parse_env_bool(value: &str) -> bool {
    matches!(
        value
            .trim()
            .trim_matches('"')
            .trim_matches('\'')
            .to_ascii_lowercase()
            .as_str(),
        "1" | "true" | "yes" | "on"
    )
}

fn read_bool_from_env_file(path: &Path, key: &str) -> Option<bool> {
    let contents = std::fs::read_to_string(path).ok()?;

    for line in contents.lines() {
        let trimmed = line.trim();
        if trimmed.is_empty() || trimmed.starts_with('#') {
            continue;
        }

        let without_export = trimmed.strip_prefix("export ").unwrap_or(trimmed);
        let (current_key, current_value) = without_export.split_once('=')?;
        if current_key.trim() != key {
            continue;
        }

        return Some(parse_env_bool(current_value));
    }

    None
}

fn client_patching_disabled() -> bool {
    for key in ["VITE_SKIP_CLIENT_PATCHING"] {
        if let Ok(value) = env::var(key) {
            if parse_env_bool(&value) {
                return true;
            }
        }
    }

    let mut candidates: Vec<PathBuf> = Vec::new();
    if let Ok(working_dir) = crate::launcher_working_directory() {
        candidates.push(working_dir.join(".env.local"));
    }
    if let Ok(exe_path) = env::current_exe() {
        if let Some(parent) = exe_path.parent() {
            let candidate = parent.join(".env.local");
            if !candidates.iter().any(|existing| existing == &candidate) {
                candidates.push(candidate);
            }
        }
    }

    for candidate in candidates {
        for key in ["VITE_SKIP_CLIENT_PATCHING"] {
            if let Some(disabled) = read_bool_from_env_file(&candidate, key) {
                if disabled {
                    return true;
                }
            }
        }
    }

    false
}

fn process_debug_summary(process: &Process) -> String {
    let exe = process
        .exe()
        .map(|path| path.display().to_string())
        .unwrap_or_else(|| "<unknown>".to_string());
    let cwd = process
        .cwd()
        .map(|path| path.display().to_string())
        .unwrap_or_else(|| "<unknown>".to_string());
    let cmd = process
        .cmd()
        .iter()
        .map(|arg| arg.to_string_lossy().to_string())
        .collect::<Vec<_>>()
        .join(" ");

    format!(
        "name={} exe={} cwd={} cmd={}",
        process.name().to_string_lossy(),
        exe,
        cwd,
        if cmd.is_empty() { "<empty>" } else { &cmd }
    )
}

fn daoc_process_match_reason(process: &Process) -> Option<&'static str> {
    if process
        .name()
        .to_string_lossy()
        .eq_ignore_ascii_case(DAOC_PROCESS_NAME)
    {
        return Some("process name matched game1127.dll");
    }

    if let Some(exe_name) = process.exe().and_then(|path| path.file_name()) {
        if exe_name
            .to_string_lossy()
            .eq_ignore_ascii_case(DAOC_PROCESS_NAME)
        {
            return Some("process exe filename matched game1127.dll");
        }
    }

    None
}

fn find_daoc_process_id(sys: &System) -> Option<u32> {
    let debug_enabled = daoc_process_debug_enabled();
    let mut scanned_processes = 0usize;

    for (pid, process) in sys.processes() {
        scanned_processes += 1;
        if let Some(reason) = daoc_process_match_reason(process) {
            log::info!(
                "[ProcessDetector] DAoC process candidate matched pid={} reason={} {}",
                pid.as_u32(),
                reason,
                process_debug_summary(process)
            );
            return Some(pid.as_u32());
        }
    }

    if debug_enabled {
        log::debug!(
            "[ProcessDetector] No DAoC process found after scanning {} processes",
            scanned_processes
        );
    }

    None
}

fn is_camelot_process_name(value: &str) -> bool {
    value.eq_ignore_ascii_case("camelot.exe") || value.eq_ignore_ascii_case("camelot.bin")
}

fn camelot_process_running(sys: &System) -> bool {
    sys.processes().values().any(|process| {
        if is_camelot_process_name(&process.name().to_string_lossy()) {
            return true;
        }

        process
            .exe()
            .and_then(|path| path.file_name())
            .map(|file_name| is_camelot_process_name(&file_name.to_string_lossy()))
            .unwrap_or(false)
    })
}

fn shell_quote(value: &str) -> String {
    format!("'{}'", value.replace('\'', "'\\''"))
}

fn redacted_launch_args(args: &[String]) -> Vec<String> {
    args.iter()
        .enumerate()
        .map(|(index, arg)| {
            if index == 3 {
                format!("<redacted:{} chars>", arg.chars().count())
            } else {
                arg.clone()
            }
        })
        .collect()
}

#[cfg(target_os = "linux")]
fn build_linux_manual_launch_command(args: &[String], redact_secret: bool) -> String {
    let runner = env::var("BT_LAUNCHER_GAME_RUNNER")
        .ok()
        .filter(|runner| !runner.trim().is_empty())
        .or_else(|| command_exists("umu-run").then(|| "umu-run".to_string()))
        .or_else(|| command_exists("wine").then(|| "wine".to_string()))
        .unwrap_or_else(|| "<umu-run-or-wine>".to_string());

    let mut parts = vec![runner];
    parts.extend(args.iter().enumerate().map(|(index, arg)| {
        if redact_secret && index == 3 {
            shell_quote("<password-or-otp-redacted>")
        } else {
            shell_quote(arg)
        }
    }));
    parts.join(" ")
}

#[cfg(target_os = "linux")]
fn wait_for_manual_game_pid(
    daoc_state: State<DAOCProcessId>,
    timeout: Duration,
) -> Result<u32, String> {
    log::info!(
        "[LinuxLaunch] Waiting for manually-started DAoC process timeout={}s",
        timeout.as_secs()
    );
    let started_at = std::time::Instant::now();
    let mut sys = System::new_all();
    let mut next_progress_log = Duration::from_secs(5);

    while started_at.elapsed() < timeout {
        sys.refresh_all();
        if let Some(pid) = find_daoc_process_id(&sys) {
            set_daoc_pid(daoc_state.clone(), pid);
            log::info!(
                "[LinuxLaunch] Manual DAoC process detected pid={} after {}s",
                pid,
                started_at.elapsed().as_secs()
            );
            return Ok(pid);
        }

        if started_at.elapsed() >= next_progress_log {
            log::info!(
                "[LinuxLaunch] Still waiting for game1127.dll after {}s",
                started_at.elapsed().as_secs()
            );
            next_progress_log += Duration::from_secs(5);
        }
        thread::sleep(Duration::from_millis(500));
    }

    Err(format!(
        "Timed out after {}s waiting for game1127.dll to start.",
        timeout.as_secs()
    ))
}

#[derive(serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub struct LinuxRuntimeStatus {
    is_linux: bool,
    display_server: Option<String>,
    x11_available: bool,
    wayland_detected: bool,
    umu_run_available: bool,
    wine_available: bool,
    selected_game_runner: Option<String>,
}

#[tauri::command]
pub fn get_linux_runtime_status() -> LinuxRuntimeStatus {
    #[cfg(target_os = "linux")]
    {
        let selected_game_runner = env::var("BT_LAUNCHER_GAME_RUNNER")
            .ok()
            .filter(|runner| !runner.trim().is_empty());
        log::info!(
            "[LinuxRuntime] status requested display_server={:?} x11_available={} wayland_detected={} umu_run_available={} wine_available={} selected_game_runner={:?}",
            linux_display_server(),
            env::var_os("DISPLAY").is_some(),
            env::var_os("WAYLAND_DISPLAY").is_some(),
            command_exists("umu-run"),
            command_exists("wine"),
            selected_game_runner
        );
        let display_server = linux_display_server().map(str::to_string);
        return LinuxRuntimeStatus {
            is_linux: true,
            display_server,
            x11_available: env::var_os("DISPLAY").is_some(),
            wayland_detected: env::var_os("WAYLAND_DISPLAY").is_some(),
            umu_run_available: command_exists("umu-run"),
            wine_available: command_exists("wine"),
            selected_game_runner,
        };
    }

    #[cfg(not(target_os = "linux"))]
    {
        LinuxRuntimeStatus {
            is_linux: false,
            display_server: None,
            x11_available: false,
            wayland_detected: false,
            umu_run_available: false,
            wine_available: false,
            selected_game_runner: None,
        }
    }
}

#[cfg(windows)]
use crate::win_help::{
    game,
    game_dll::{start_daoc, DaocArgs},
    game_state,
    hwid::get_hwid_id,
    nameplate_patch,
    window_listener::{is_process_foreground, set_foreground, set_foreground_hook},
};
#[cfg(windows)]
use winreg::{enums::HKEY_CURRENT_USER, RegKey};

#[cfg(target_os = "linux")]
use crate::nix_help::{
    game_dll::{start_daoc, DaocArgs},
    hwid::get_hwid_id,
    window_listener::{set_foreground, set_foreground_hook},
};

#[cfg(windows)]
fn install_foreground_hook() {
    set_foreground_hook();
}

#[cfg(target_os = "linux")]
fn install_foreground_hook() {
    if let Err(err) = set_foreground_hook() {
        log::error!(
            "[Commands] Failed to install Linux foreground hook: {}",
            err
        );
    }
}

#[cfg(windows)]
fn focus_game_window(pid: u32) {
    set_foreground(pid);
}

#[cfg(windows)]
fn should_suppress_minimenu_toggle_request(app: &AppHandle, force_show: bool) -> bool {
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());

    // Never show the toggle when the game isn't running, even for a forceShow
    // request. A show request that lands after the game has exited would
    // otherwise resurrect the toggle over the launcher while every other
    // overlay stays hidden.
    if pid == 0 {
        return true;
    }

    // Game is running: an explicit forceShow request may show the toggle even
    // while the game window is not yet foreground (e.g. during startup).
    if force_show {
        return false;
    }

    !is_process_foreground(pid)
}

#[cfg(not(windows))]
fn should_suppress_minimenu_toggle_request(_app: &AppHandle, _force_show: bool) -> bool {
    false
}

#[cfg(target_os = "windows")]
fn show_window_without_activating(win: &WebviewWindow) {
    if let Ok(hwnd) = win.hwnd() {
        unsafe {
            let _ = ShowWindow(HWND(hwnd.0), SW_SHOWNA);
        }
    } else {
        let _ = win.show();
    }
}

#[cfg(not(target_os = "windows"))]
fn show_window_without_activating(win: &WebviewWindow) {
    let _ = win.show();
}

#[cfg(target_os = "linux")]
fn focus_game_window(pid: u32) {
    if let Err(err) = set_foreground(pid) {
        log::warn!("[Commands] Failed to focus DAoC window: {}", err);
    }
}

fn spawn_foreground_hook_when_game_ready(app: AppHandle, timeout: Duration) {
    thread::spawn(move || {
        let started_at = std::time::Instant::now();
        let mut daoc_pid = get_daoc_pid(app.state::<DAOCProcessId>());
        while daoc_pid == 0 {
            if started_at.elapsed() > timeout {
                log::warn!(
                    "[Commands] Timed out waiting for DAoC PID before installing foreground hook"
                );
                return;
            }
            thread::sleep(Duration::from_millis(500));
            daoc_pid = get_daoc_pid(app.state::<DAOCProcessId>());
        }
        install_foreground_hook();
    });
}

#[tauri::command]
pub async fn run_updater(window: WebviewWindow) -> Result<(), String> {
    let exe_dir = crate::launcher_working_directory()
        .map_err(|_| "Launcher update could not be started.".to_string())?;

    #[cfg(target_os = "linux")]
    let updater = exe_dir.join("BTLauncherUpdater");
    #[cfg(windows)]
    let updater = exe_dir.join("BTLauncherUpdater.exe");

    Command::new(&updater)
        .current_dir(&exe_dir)
        .spawn()
        .map_err(|_| "Launcher update could not be started.".to_string())?;

    window
        .close()
        .map_err(|e| format!("Failed to close window: {}", e))?;
    Ok(())
}

#[tauri::command]
pub async fn resolve_hostname_to_ipv4(host: String) -> Result<String, String> {
    let host = host.trim();
    if host.is_empty() {
        return Err("host is empty".to_string());
    }

    if host.parse::<Ipv4Addr>().is_ok() {
        return Ok(host.to_string());
    }

    let mut resolved = (host, 0)
        .to_socket_addrs()
        .map_err(|err| format!("failed to resolve host `{host}`: {err}"))?;

    if let Some(ipv4) = resolved.find_map(|addr| match addr.ip() {
        std::net::IpAddr::V4(ip) => Some(ip),
        std::net::IpAddr::V6(_) => None,
    }) {
        return Ok(ipv4.to_string());
    }

    Err(format!("no IPv4 address found for host `{host}`"))
}

#[cfg(any())]
async fn write_text_file(window: WebviewWindow, game_path: String, _content: String) {
    let app = window.app_handle();
    println!("game_path: {}", game_path);
    //let mut file = File::create(&file_path);
    //let file = File::open(&file_path);
    //file.expect("REASON").write_all(&content)

    /* works
    let zip_path = PathBuf::from("D:/games/opendaoc4/frontiers/NIFS/archive.zip");
    let dest_dir = PathBuf::from("D:/games/opendaoc4/frontiers/NIFS");
    zip_extract(&zip_path, &dest_dir);*/
    // Open the zip file
    /*
        let file = File::open(&zip_path)?;
        let reader = BufReader::new(file);

        // Create a ZipArchive
        let mut archive = ZipArchive::new(reader)?;

        // Extract the archive to the destination directory
        archive.extract(&dest_dir);
    */

    //file.expect("REASON").write_all(b"babb, world!!!");
    download_files_from_patchlist(app, game_path).await.unwrap()
}

// #[tauri::command]
// pub fn dotnet_request(request: &str) -> String {
//     tauri_dotnet_bridge_host::process_request(request)
// }

#[tauri::command]
pub fn get_exe_path() -> String {
    let exe_path = std::env::current_exe();
    match exe_path {
        Ok(exe_path) => {
            let exe_path_str = exe_path.to_str().unwrap();
            exe_path_str.to_string()
        }
        Err(_) => "error".to_string(),
    }
}

#[tauri::command]
pub fn get_token(state: State<AppState>) -> String {
    let token = state.token.lock().unwrap();
    token.clone()
}

#[tauri::command]
pub fn set_token(val: &str, state: State<AppState>) {
    let mut token = state.token.lock().unwrap();
    *token = val.to_string();

    #[cfg(windows)]
    crate::win_help::antimacro::set_current_bt_token(val);
}

#[tauri::command]
pub fn set_launcher_account_name(account_name: &str) {
    #[cfg(windows)]
    crate::win_help::antimacro::set_current_account_name(account_name);
}

#[tauri::command]
pub fn get_daoc_active(state: State<AppState>) -> bool {
    let active = state.daoc_window_has_focus.lock().unwrap();
    active.clone()
}

#[tauri::command]
pub fn set_daoc_active(val: &bool, state: State<AppState>) {
    let mut active = state.daoc_window_has_focus.lock().unwrap();
    *active = *val
}

#[tauri::command]
pub fn get_btui_active(state: State<AppState>) -> bool {
    let active = state.bt_window_has_focus.lock().unwrap();
    active.clone()
}

#[tauri::command]
pub fn set_btui_active(val: &bool, state: State<AppState>) {
    let mut active = state.bt_window_has_focus.lock().unwrap();
    *active = *val
}

#[tauri::command]
pub fn is_daoc_foreground(state: State<DAOCProcessId>) -> bool {
    #[cfg(target_os = "windows")]
    {
        let pid = get_daoc_pid(state);
        // Window titles are not unique. A browser tab or an Explorer folder
        // can contain "Dark Age of Camelot", so only the tracked game PID can
        // identify the real game window.
        return pid != 0 && is_process_foreground(pid);
    }

    #[cfg(not(target_os = "windows"))]
    {
        let pid = get_daoc_pid(state);
        is_process_foreground(pid)
    }
}
#[tauri::command]
pub fn get_active_windows(state: State<ActiveBTUIWindows>) -> Vec<String> {
    let token = state.0.lock().unwrap();
    token.clone()
}

#[tauri::command]
pub fn set_active_windows(val: Vec<String>, state: State<ActiveBTUIWindows>) {
    let mut token = state.0.lock().unwrap();
    *token = val
}

#[tauri::command]
pub fn get_config(state: State<ConfigState>) -> Config {
    let config = state.0.lock().unwrap();
    config.clone()
}

#[cfg(windows)]
pub(crate) fn shell_launch_file(
    file_path: &Path,
    working_dir: Option<&Path>,
    elevate: bool,
    wait: bool,
) -> Result<(), String> {
    let to_wide = |value: &OsStr| {
        value
            .encode_wide()
            .chain(std::iter::once(0))
            .collect::<Vec<u16>>()
    };
    let file_wide = to_wide(file_path.as_os_str());
    let verb_wide = to_wide(OsStr::new(if elevate { "runas" } else { "open" }));
    let dir_wide = working_dir.map(|path| to_wide(path.as_os_str()));
    let mut exec_info = SHELLEXECUTEINFOW {
        cbSize: std::mem::size_of::<SHELLEXECUTEINFOW>() as u32,
        fMask: if wait {
            SEE_MASK_NOCLOSEPROCESS
        } else {
            Default::default()
        },
        lpVerb: PCWSTR(verb_wide.as_ptr()),
        lpFile: PCWSTR(file_wide.as_ptr()),
        lpDirectory: dir_wide
            .as_ref()
            .map_or(PCWSTR::null(), |value| PCWSTR(value.as_ptr())),
        nShow: SW_SHOW.0,
        ..Default::default()
    };

    unsafe {
        ShellExecuteExW(&mut exec_info).map_err(|e| format!("Failed to launch process: {e}"))?;

        if wait {
            let process = exec_info.hProcess;
            WaitForSingleObject(process, INFINITE);
            let mut exit_code: u32 = 0;
            GetExitCodeProcess(process, &mut exit_code)
                .map_err(|e| format!("Failed to read process exit code: {e}"))?;
            let _ = windows::Win32::Foundation::CloseHandle(process);

            if exit_code != 0 {
                return Err(format!(
                    "Process did not complete successfully. Exit code: {exit_code}"
                ));
            }
        }
    }

    Ok(())
}

pub fn get_keep_btui_visible_on_blur(state: State<ConfigState>) -> bool {
    let config = state.0.lock().unwrap();
    config.ui_options.keep_btui_visible_on_blur
}

#[tauri::command]
pub fn set_config(val: Config, state: State<ConfigState>) {
    #[cfg(target_os = "linux")]
    log::info!(
        "[Config] Updating runtime config game_path={} log_level={} linux_launch_mode={} custom_command_set={} btui_window_mode={}",
        val.game_path,
        val.dev_options.log_level,
        val.ui_options.linux_game_launch_mode,
        !val.ui_options.linux_game_custom_command.trim().is_empty(),
        val.ui_options.btui_window_mode
    );
    let mut config = state.0.lock().unwrap();
    *config = val;
}

#[tauri::command]
pub fn get_launcher_config_path() -> Result<String, String> {
    let exe_path = env::current_exe()
        .map_err(|err| format!("Failed to resolve launcher executable path: {}", err))?;
    let exe_dir = exe_path
        .parent()
        .ok_or_else(|| "Failed to resolve launcher executable directory".to_string())?;
    Ok(crate::launcher_config_path(exe_dir).display().to_string())
}

#[tauri::command]
pub fn open_window(win: WebviewWindow, open: String) {
    let app = win.app_handle();
    log::debug!("[Commands] Attempting to show {}", open);
    match open.as_str() {
        "Map" => {
            log::debug!("[Commands] Showing map window");
            hide_show(MAP_WINDOW_NAME, &app);
        }
        "Craft" => {
            log::debug!("[Commands] Showing crafting window");
            hide_show(CRAFTING_WINDOW_NAME, &app);
        }
        "MarketExplorer" => {
            log::debug!("[Commands] Showing crafting window");
            hide_show(MARKET_WINDOW_NAME, &app);
        }
        "Inventory" => {
            log::debug!("[Commands] Showing inventory window");
            hide_show(INVENTORY_WINDOW_NAME, &app);
        }
        "Patterns" | "Pattern" => {
            log::debug!("[Commands] Showing patterns window");
            hide_show("patterns", &app);
        }
        "Journal" => {
            log::debug!("[Commands] Showing crafting window");
            hide_show(MAP_WINDOW_NAME, &app);
        }
        "Launcher" => {
            log::debug!("[Commands] Showing crafting window");
            hide_show(LAUNCHER_WINDOW_NAME, &app);
        }
        "Bug" => {
            log::debug!("[Commands] Showing crafting window");
            hide_show(BUG_WINDOW_NAME, &app);
        }
        "Enhance" => {
            log::debug!("[Commands] Showing enhance window");
            hide_show(CRAFTING_WINDOW_NAME, &app);
        }
        "Template" => {
            log::debug!("[Commands] Showing template builder (crafting window tab)");
            hide_show(CRAFTING_WINDOW_NAME, &app);
        }
        "KeepReforge" | "Reforge" => {
            log::debug!("[Commands] Showing keep forge (crafting window tab)");
            hide_show(CRAFTING_WINDOW_NAME, &app);
        }
        "CharacterCustomiser" => {
            log::debug!("[Commands] Showing character customiser window");
            hide_show(CHARACTER_CUSTOMISER_WINDOW_NAME, &app);
        }
        "CharacterPage" => {
            log::debug!("[Commands] Showing character page window");
            hide_show(CHARACTER_PAGE_WINDOW_NAME, &app);
        }
        "None" => {
            log::debug!("[Commands] hiding all windows called from {}", win.label());
            hide_show(HIDE_ALL_NAME, &app);
        }
        _ => {
            log::debug!("[Commands] Showing default window");
            hide_show(LAUNCHER_WINDOW_NAME, &app);
        }
    }
}

#[derive(serde::Deserialize)]
pub struct OpenWindowDto {
    #[serde(rename = "WindowName")]
    window_name: String,
}

#[derive(Debug, serde::Deserialize)]
pub struct OpenWindowExtra {
    scale: Option<f64>,
    payload: Option<serde_json::Value>,
    #[serde(rename = "forceShow")]
    force_show: Option<bool>,
}

#[derive(serde::Deserialize, Debug)]
pub struct WindowPosConfig {
    x: f64,
    y: f64,
    windowScale: f64,
}

fn build_window_storage_script(
    tab_name: Option<&str>,
    payload: Option<&serde_json::Value>,
) -> String {
    let mut script = String::new();

    if let Some(tab) = tab_name {
        let tab_json = serde_json::to_string(tab).unwrap_or_else(|_| "\"Craft\"".to_string());
        script.push_str(&format!(
            "localStorage.setItem('Tab', JSON.stringify({{ tab: {} }}));window.dispatchEvent(new CustomEvent('btui-tab-updated', {{ detail: {{ tab: {} }} }}));",
            tab_json, tab_json
        ));
    }

    if let Some(data) = payload {
        let payload_json = data.to_string();
        // localStorage is SHARED across all same-origin BTUI webview windows, so
        // the global 'WindowExtraData' key is clobbered when several windows open
        // at once (e.g. PatchNotes + Tips + BTMenu on login). Stash the payload in
        // a per-window JS global as well — each webview has its own `window`
        // object, so this copy cannot be overwritten by another window's open.
        script.push_str(&format!(
            "window.__btuiWindowExtraData = {};localStorage.setItem('WindowExtraData', JSON.stringify({}));window.dispatchEvent(new CustomEvent('btui-window-extra-data', {{ detail: {} }}));",
            payload_json, payload_json, payload_json
        ));
    } else {
        script.push_str(
            "window.__btuiWindowExtraData = null;localStorage.removeItem('WindowExtraData');window.dispatchEvent(new CustomEvent('btui-window-extra-data'));",
        );
    }

    script
}

fn build_floating_ui_batch_script(payload: &serde_json::Value) -> String {
    let payload_json = payload.to_string();
    format!(
        "window.setTimeout(() => {{ window.dispatchEvent(new CustomEvent('floating-ui-batch', {{ detail: {} }})); }}, 0);",
        payload_json
    )
}

#[cfg(target_os = "windows")]
struct WindowSearch {
    process_id: u32,
    hwnd: Option<HWND>,
}

#[cfg(target_os = "windows")]
extern "system" fn enum_window_for_process(hwnd: HWND, lparam: LPARAM) -> BOOL {
    let search = unsafe { &mut *(lparam.0 as *mut WindowSearch) };
    let mut window_process_id = 0u32;
    unsafe { GetWindowThreadProcessId(hwnd, Some(&mut window_process_id)) };

    if window_process_id == search.process_id && unsafe { IsWindowVisible(hwnd) }.as_bool() {
        search.hwnd = Some(hwnd);
        return BOOL(0);
    }

    BOOL(1)
}

#[cfg(target_os = "windows")]
fn find_visible_window_for_process(process_id: u32) -> Option<HWND> {
    if process_id == 0 {
        return None;
    }

    let mut search = WindowSearch {
        process_id,
        hwnd: None,
    };

    unsafe {
        let _ = EnumWindows(
            Some(enum_window_for_process),
            LPARAM(&mut search as *mut _ as isize),
        );
    }

    search.hwnd
}

#[cfg(target_os = "windows")]
fn get_process_window_rect(process_id: u32) -> Option<(f64, f64, f64, f64)> {
    let hwnd = find_visible_window_for_process(process_id)?;
    let mut rect = RECT::default();

    unsafe {
        GetWindowRect(hwnd, &mut rect).ok()?;
    }

    Some((
        rect.left as f64,
        rect.top as f64,
        (rect.right - rect.left).max(0) as f64,
        (rect.bottom - rect.top).max(0) as f64,
    ))
}

fn compute_floating_ui_position(
    app: &AppHandle,
    final_width: f64,
    final_height: f64,
) -> Option<(f64, f64)> {
    #[cfg(target_os = "windows")]
    {
        let pid = get_daoc_pid(app.state::<DAOCProcessId>());
        if let Some((game_x, game_y, game_width, game_height)) = get_process_window_rect(pid) {
            return Some((
                game_x + ((game_width - final_width) / 2.0).max(0.0),
                game_y + (game_height * 0.55 - final_height / 2.0).max(0.0),
            ));
        }
    }

    if let Ok(Some(monitor)) = app.primary_monitor() {
        let monitor_scale = monitor.scale_factor();
        let monitor_pos = monitor.position();
        let monitor_size = monitor.size();
        let monitor_x = monitor_pos.x as f64 / monitor_scale;
        let monitor_y = monitor_pos.y as f64 / monitor_scale;
        let monitor_width = monitor_size.width as f64 / monitor_scale;
        let monitor_height = monitor_size.height as f64 / monitor_scale;

        return Some((
            monitor_x + ((monitor_width - final_width) / 2.0).max(0.0),
            monitor_y + ((monitor_height - final_height) / 2.0).max(0.0),
        ));
    }

    None
}

fn compute_centered_monitor_position(
    app: &AppHandle,
    final_width: f64,
    final_height: f64,
) -> Option<(f64, f64)> {
    if let Ok(Some(monitor)) = app.primary_monitor() {
        let monitor_scale = monitor.scale_factor();
        let monitor_pos = monitor.position();
        let monitor_size = monitor.size();
        let monitor_x = monitor_pos.x as f64 / monitor_scale;
        let monitor_y = monitor_pos.y as f64 / monitor_scale;
        let monitor_width = monitor_size.width as f64 / monitor_scale;
        let monitor_height = monitor_size.height as f64 / monitor_scale;

        return Some((
            monitor_x + ((monitor_width - final_width) / 2.0).max(0.0),
            monitor_y + ((monitor_height - final_height) / 2.0).max(0.0),
        ));
    }

    None
}

fn compute_bt_menu_position(
    app: &AppHandle,
    final_width: f64,
    final_height: f64,
) -> Option<(f64, f64)> {
    const INSET: f64 = 100.0;

    #[cfg(target_os = "windows")]
    {
        let pid = get_daoc_pid(app.state::<DAOCProcessId>());
        if let Some((game_x, game_y, game_width, game_height)) = get_process_window_rect(pid) {
            return Some((
                game_x + (game_width - final_width - INSET).max(0.0),
                game_y + (game_height - final_height - INSET).max(0.0),
            ));
        }
    }

    if let Ok(Some(monitor)) = app.primary_monitor() {
        let monitor_scale = monitor.scale_factor();
        let monitor_pos = monitor.position();
        let monitor_size = monitor.size();
        let monitor_x = monitor_pos.x as f64 / monitor_scale;
        let monitor_y = monitor_pos.y as f64 / monitor_scale;
        let monitor_width = monitor_size.width as f64 / monitor_scale;
        let monitor_height = monitor_size.height as f64 / monitor_scale;

        return Some((
            monitor_x + (monitor_width - final_width - INSET).max(0.0),
            monitor_y + (monitor_height - final_height - INSET).max(0.0),
        ));
    }

    None
}

/// Reads a window's persisted position (written by the frontend) if one exists.
/// Both the BTMenu re-show path and the window-creation path use this so a
/// position the user has dragged the menu to survives re-shows and restarts.
fn read_saved_window_position(app: &AppHandle, type_str: &str) -> Option<WindowPosConfig> {
    #[cfg(target_os = "linux")]
    let data_dir = app.path().app_local_data_dir().ok()?;
    #[cfg(not(target_os = "linux"))]
    let data_dir = app.path().resource_dir().ok()?;

    let file_path = data_dir.join("data").join(format!("window_{}", type_str));
    let content = std::fs::read_to_string(file_path).ok()?;
    serde_json::from_str::<WindowPosConfig>(&content).ok()
}

fn resolve_floating_ui_position(
    app: &AppHandle,
    final_width: f64,
    final_height: f64,
) -> Option<(f64, f64)> {
    if let Some(position) = get_config(app.state::<ConfigState>())
        .ui_options
        .floating_ui_position
    {
        return Some((position.x, position.y));
    }

    compute_floating_ui_position(app, final_width, final_height)
}

fn resolve_floating_ui_position_editor_position(
    app: &AppHandle,
    final_width: f64,
    final_height: f64,
) -> Option<(f64, f64)> {
    if let Some(position) = get_config(app.state::<ConfigState>())
        .ui_options
        .floating_ui_position
    {
        return Some((position.x, position.y));
    }

    compute_centered_monitor_position(app, final_width, final_height)
}

async fn show_floating_ui_window(app: &AppHandle, win: &WebviewWindow) {
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    #[cfg(target_os = "windows")]
    if pid == 0 || !is_process_foreground(pid) {
        // Do not surface or re-focus the game when the user has switched to
        // another application. Background floating UI events should stay quiet.
        let _ = win.hide();
        return;
    }

    let _ = win.set_always_on_top(true);
    let _ = win.set_ignore_cursor_events(true);
    show_window_without_activating(win);
    #[cfg(target_os = "windows")]
    if let Ok(hwnd) = win.hwnd() {
        unsafe {
            crate::win_help::overlay_focus::apply_noactivate(hwnd.0 as isize);
        }
    }
    tokio::time::sleep(Duration::from_millis(10)).await;
    focus_game_window(pid);
}

/// The effect windows at their default layout — 16 icons across, 3 rows deep,
/// 32px cells with 2px between them. The frontend resizes the window to
/// whatever the player has actually configured as soon as it mounts; these are
/// what the window is created at, and so what its default placement is worked
/// out from. Kept in step with `DEFAULT_EFFECTS_*` in effectsLayout.ts.
const EFFECTS_WINDOW_WIDTH: f64 = 16.0 * 32.0 + 15.0 * 2.0;
const EFFECTS_WINDOW_HEIGHT: f64 = 3.0 * 32.0 + 2.0 * 2.0;

/// Space between the two stacked effect windows. Enough that a full buff bar
/// never runs into the debuff bar under it, and little enough that they read as
/// one block.
const EFFECTS_WINDOW_GAP: f64 = 4.0;

#[tauri::command]
pub async fn open_webview_window(
    app: AppHandle,
    dto: OpenWindowDto,
    extra_data: Option<OpenWindowExtra>,
) -> Result<(), String> {
    let mut window_name_label = dto.window_name.clone();
    let mut url = String::new();
    let mut width: f64 = 470.0;
    let mut height: f64 = 785.0;
    let mut type_str = "Intro";
    let mut init_script = String::new();
    let mut tab_name: Option<&str> = None;

    // Match logic from OpenWindowHandler.ts
    match dto.window_name.as_str() {
        "Items" => {
            url = "/btui/itemdatabase".to_string();
            type_str = "ItemDatabase";
            width = 1568.0;
            height = 650.0;
        }
        "MarketExplorer" => {
            url = "/btui/auctionhouse".to_string();
            type_str = "AuctionHouse";
            width = 948.0;
            height = 630.0;
        }
        "Inventory" => {
            url = "/btui/inventory".to_string();
            type_str = "Inventory";
            width = 462.0;
            height = 790.0;
        }
        "Patterns" | "Pattern" => {
            url = "/btui/patterns".to_string();
            type_str = "Patterns";
            width = 461.0;
            height = 680.0;
            window_name_label = "Patterns".to_string();
        }
        "PatchNotes" => {
            url = "/btui/patchnotes".to_string();
            type_str = "PatchNotes";
            width = 600.0;
            height = 700.0;
            window_name_label = "PatchNotes".to_string();
        }
        "Merchant" => {
            url = "/btui/merchant".to_string();
            type_str = "Merchant";
            width = 548.0;
            height = 704.0;
        }
        "LootChest" => {
            url = "/btui/lootchest".to_string();
            type_str = "LootChest";
            width = 486.0;
            height = 560.0;
            window_name_label = "LootChest".to_string();
        }
        "LootRoll" => {
            url = "/btui/lootroll".to_string();
            type_str = "LootRoll";
            width = 432.0;
            height = 144.0;
            window_name_label = "LootRoll".to_string();
        }
        // The template builder and the keep forge are tabs of the crafting
        // window, not windows of their own; older servers still ask for them by
        // name.
        "Craft" | "Enhance" | "Template" | "KeepReforge" | "Reforge" => {
            url = "/btui/craft".to_string();
            width = 650.0;
            type_str = "Craft";
            tab_name = Some(match dto.window_name.as_str() {
                "Enhance" => "Enhance",
                "Template" => "Template",
                "KeepReforge" | "Reforge" => "KeepReforge",
                _ => "Craft",
            });
            window_name_label = "Craft".to_string();
        }
        "LFG" => {
            url = "/btui/lfg".to_string();
            width = 850.0;
            height = 580.0;
            type_str = "LFG";
            window_name_label = "LFG".to_string();
        }
        "Group" => {
            url = "/btui/group".to_string();
            width = 870.0;
            height = 580.0;
            type_str = "Group";
            window_name_label = "Group".to_string();
        }
        "GuildFinder" => {
            url = "/btui/guildfinder".to_string();
            width = 850.0;
            height = 580.0;
            type_str = "GuildFinder";
            window_name_label = "GuildFinder".to_string();
        }
        "Guild" => {
            url = "/btui/guild".to_string();
            width = 943.0;
            height = 620.0;
            type_str = "Guild";
            window_name_label = "Guild".to_string();
        }
        "RealmWar" => {
            url = "/btui/realmwar".to_string();
            width = 1180.0;
            height = 760.0;
            type_str = "RealmWar";
            window_name_label = "RealmWar".to_string();
        }
        "GmNpc" | "GMNpc" | "GameNPC" => {
            log::info!(
                "[WindowHandler] routing GM NPC window request with payload={:?}",
                extra_data.as_ref().and_then(|extra| extra.payload.as_ref())
            );
            url = "/btui/gmnpc".to_string();
            width = 980.0;
            height = 660.0;
            type_str = "GmNpc";
            window_name_label = "GmNpc".to_string();
        }
        "Chat" => {
            url = "/btui/chat".to_string();
            width = 640.0;
            height = 420.0;
            type_str = "Chat";
            window_name_label = "Chat".to_string();
        }
        "CommandCenter" | "Command Centre" | "Commands" => {
            url = "/btui/commandcenter".to_string();
            width = 850.0;
            height = 580.0;
            type_str = "CommandCenter";
            window_name_label = "CommandCenter".to_string();
        }
        "KeyBindings" | "Keybindings" | "Keys" => {
            url = "/btui/keybindings".to_string();
            width = 900.0;
            height = 650.0;
            type_str = "KeyBindings";
            window_name_label = "KeyBindings".to_string();
        }
        "InGameSettings" | "Settings" => {
            url = "/btui/ingamesettings".to_string();
            width = 900.0;
            height = 620.0;
            type_str = "InGameSettings";
            window_name_label = "InGameSettings".to_string();
        }
        "Customise" => {
            url = "/btui/charactercustomiser".to_string();
            type_str = "CharacterCustomiser";
            width = 520.0;
            height = 390.0;
        }
        "CharacterPage" => {
            url = "/btui/character".to_string();
            type_str = "CharacterPage";
            width = 760.0;
            height = 500.0;
            window_name_label = "characterpage".to_string();
        }
        "Bug" => {
            url = "/btui/bugs".to_string();
            width = 650.0;
            type_str = "Craft";
        }
        "Feedback" => {
            url = "/btui/feedback".to_string();
            width = 461.0;
            height = 790.0;
            type_str = "MiniMenu";
            window_name_label = "Feedback".to_string();
        }
        "Journal" | "Map" => {
            url = "/btui/map".to_string();
            type_str = "Map";
            width = 1000.0;
            height = 657.0;
            window_name_label = "Map".to_string();
        }
        "QuestLog" => {
            url = "/btui/questlog".to_string();
            type_str = "QuestLog";
            width = 275.0;
            height = 310.0;
            window_name_label = "QuestLog".to_string();
        }
        "Form" | "BTForm" => {
            url = "/btui/form".to_string();
            type_str = "BTForm";
            width = 520.0;
            height = 430.0;
            window_name_label = "Form".to_string();
        }
        "RealmWarMap" => {
            url = "/btui/map".to_string();
            type_str = "Map";
            width = 1000.0;
            height = 657.0;
            window_name_label = "Map".to_string();
            init_script
                .push_str("localStorage.setItem('Map', JSON.stringify({ map: 'Frontiers' }));");
        }
        "Basic" => {
            url = "/btui/basic".to_string();
        }
        "Sequences" => {
            url = "/btui/sequences".to_string();
            type_str = "Sequences";
        }
        "Menu" => {
            url = "/btui/menu".to_string();
            type_str = "Menu";
            width = 430.0;
            height = 84.0;
        }
        "BTMenu" => {
            url = "/btui/menu?variant=bt".to_string();
            type_str = "BTMenu";
            width = 430.0;
            height = 84.0;
            window_name_label = "BTMenu".to_string();
        }
        "MiniMenuToggle" => {
            // Keep old game-server /bto requests working without bringing
            // back the retired parked B button.
            url = "/btui/menu?variant=bt".to_string();
            type_str = "BTMenu";
            width = 430.0;
            height = 84.0;
            window_name_label = "BTMenu".to_string();
        }
        "MiniMenu" => {
            url = "/btui/minimenu".to_string();
            type_str = "MiniMenu";
            width = 320.0;
            height = 320.0;
            window_name_label = "MiniMenu".to_string();
        }
        "RealmHonor" => {
            url = "/btui/realmhonormenu".to_string();
            type_str = "RealmHonor";
            width = 1000.0;
            height = 657.0;
        }
        "Loyalty" | "RealmLoyalty" => {
            url = "/btui/loyalty".to_string();
            type_str = "Loyalty";
            width = 720.0;
            height = 520.0;
            window_name_label = "Loyalty".to_string();
        }
        "Tips" => {
            url = "/btui/tips".to_string();
            type_str = "Tips";
            width = 780.0;
            height = 300.0;
            window_name_label = "Tips".to_string();
        }
        // Two windows over one effect list, so buffs and debuffs can be parked
        // in different places on screen.
        "PositiveEffects" => {
            url = "/btui/positiveeffects".to_string();
            type_str = "PositiveEffects";
            width = EFFECTS_WINDOW_WIDTH;
            height = EFFECTS_WINDOW_HEIGHT;
            window_name_label = "PositiveEffects".to_string();
        }
        "NegativeEffects" => {
            url = "/btui/negativeeffects".to_string();
            type_str = "NegativeEffects";
            width = EFFECTS_WINDOW_WIDTH;
            height = EFFECTS_WINDOW_HEIGHT;
            window_name_label = "NegativeEffects".to_string();
        }
        "FloatingUI" | "FloatingUi" => {
            url = "/btui/floating-ui".to_string();
            type_str = "FloatingUi";
            width = 520.0;
            height = 256.0;
            window_name_label = "FloatingUI".to_string();
        }
        "FloatingUiPositionEditor" => {
            url = "/btui/floating-ui-position-editor".to_string();
            type_str = "FloatingUiPositionEditor";
            // The editor is the same size as the real floating UI.  It is
            // moved as a native window; the frontend must not need a
            // fullscreen canvas to represent the target position.
            width = 520.0;
            height = 256.0;
            window_name_label = "FloatingUiPositionEditor".to_string();
        }
        "TooltipOverlay" => {
            // Transparent, permanently click-through window spanning the whole
            // primary monitor. BTUI windows are native windows sized exactly to
            // their frame, so tooltips cannot overflow them; instead they emit
            // hover events and this overlay renders the tooltip at screen
            // coordinates, above and outside the source window.
            url = "/btui/tooltip-overlay".to_string();
            type_str = "TooltipOverlay";
            window_name_label = "TooltipOverlay".to_string();
            if let Ok(Some(monitor)) = app.primary_monitor() {
                let monitor_scale = monitor.scale_factor();
                width = monitor.size().width as f64 / monitor_scale;
                height = monitor.size().height as f64 / monitor_scale;
            } else {
                width = 1920.0;
                height = 1080.0;
            }
        }
        "None" => {
            return Ok(());
        }
        _ => {
            let message = format!(
                "Internal launcher error: no BTUI route registered for server window '{}'",
                dto.window_name
            );
            log::error!("[WindowHandler] {}", message);
            return Err(message);
        }
    }

    // Floating UI messages use their dedicated batch event below.  Persisting
    // the same payload as WindowExtraData would make the frontend receive it
    // once through btui-window-extra-data and once through floating-ui-batch.
    if type_str != "FloatingUi" {
        init_script.push_str(&build_window_storage_script(
            tab_name,
            extra_data.as_ref().and_then(|extra| extra.payload.as_ref()),
        ));
    }

    log::info!("[WindowHandler] open_webview_window called with label: {}, url: {}, type: {}, extra_data: {:?}", window_name_label, url, type_str, extra_data);
    let label_lower = window_name_label.to_lowercase();
    let force_show = extra_data
        .as_ref()
        .and_then(|extra| extra.force_show)
        .unwrap_or(false);

    if type_str == "MiniMenuToggle" && should_suppress_minimenu_toggle_request(&app, force_show) {
        log::info!("[WindowHandler] suppressing MiniMenuToggle show while DAoC is not foreground");
        if let Some(win) = app.get_webview_window(&label_lower) {
            let _ = win.hide();
        }
        return Ok(());
    }

    // Check if window exists
    if let Some(win) = app.get_webview_window(&label_lower) {
        let is_visible = win.is_visible().unwrap_or(false);

        if type_str == "TooltipOverlay" {
            // Already running; hover events drive its content. Re-show in case
            // it was hidden, without ever activating it.
            let _ = win.set_always_on_top(true);
            let _ = win.set_ignore_cursor_events(true);
            show_window_without_activating(&win);
            return Ok(());
        }

        if type_str == "FloatingUi" && is_visible {
            if let Some((x, y)) = resolve_floating_ui_position(&app, width, height) {
                let _ = win.set_position(tauri::LogicalPosition::new(x, y));
            }
            if let Some(payload) = extra_data.as_ref().and_then(|extra| extra.payload.as_ref()) {
                let event_script = build_floating_ui_batch_script(payload);
                let _ = win.eval(&event_script);
            }
            show_floating_ui_window(&app, &win).await;
            return Ok(());
        }

        let is_plain_toggle_request = matches!(
            dto.window_name.as_str(),
            "Map" | "Craft" | "Group" | "Inventory" | "Items" | "MiniMenu"
        ) && extra_data.is_none()
            && !force_show;
        if is_plain_toggle_request && is_visible {
            log::info!(
                "[WindowHandler] hiding visible {} window for toggle request",
                window_name_label
            );
            let _ = win.hide();
            set_current_window(app.state::<CurrentWindow>(), 0);

            let pid = get_daoc_pid(app.state::<DAOCProcessId>());
            focus_game_window(pid);
            return Ok(());
        }

        let mut scale = 1.0;
        if let Some(extra) = &extra_data {
            if let Some(s) = extra.scale {
                if s >= 50.0 && s <= 150.0 {
                    scale = s / 100.0;
                    log::info!("[WindowHandler] Sending scale update to window: {}", scale);
                }
            }
        }

        let floating_payload = extra_data
            .as_ref()
            .and_then(|extra| extra.payload.as_ref())
            .cloned();

        if type_str != "FloatingUi" {
            let storage_script = build_window_storage_script(
                tab_name,
                extra_data.as_ref().and_then(|extra| extra.payload.as_ref()),
            );
            if !storage_script.is_empty() {
                let _ = win.eval(&storage_script);
            }
        }

        if type_str == "FloatingUi" {
            if let Some((x, y)) = resolve_floating_ui_position(&app, width * scale, height * scale)
            {
                let _ = win.set_position(tauri::LogicalPosition::new(x, y));
            }
            show_floating_ui_window(&app, &win).await;
            if let Some(payload) = floating_payload {
                let event_script = build_floating_ui_batch_script(&payload);
                let _ = win.eval(&event_script);
            }
            return Ok(());
        }

        if type_str == "FloatingUiPositionEditor" {
            if let Some((x, y)) = resolve_floating_ui_position_editor_position(&app, width, height)
            {
                let _ = win.set_position(tauri::LogicalPosition::new(x, y));
            }
            let _ = win.set_ignore_cursor_events(false);
            let _ = win.show();
            #[cfg(target_os = "windows")]
            if let Ok(hwnd) = win.hwnd() {
                unsafe {
                    crate::win_help::overlay_focus::make_interactive(hwnd.0 as isize);
                }
            }
            let _ = win.set_focus();
            return Ok(());
        }

        // NOTE: BTMenu is intentionally NOT repositioned here on re-show. The
        // window already exists with a valid position (from creation, the
        // window-state plugin's restore, or a prior user drag), so re-snapping
        // it to the game corner every time it is shown would defeat position
        // persistence across logout/login and hide/show. The default corner
        // placement happens once, in the window-creation path below.

        // Disable animations FIRST before any other window operations
        #[cfg(target_os = "windows")]
        {
            if let Ok(hwnd) = win.hwnd() {
                let _ = unsafe {
                    use std::mem::size_of;
                    use windows::Win32::Foundation::HWND;
                    use windows::Win32::Graphics::Dwm::DwmSetWindowAttribute;
                    use windows::Win32::Graphics::Dwm::DWMWA_TRANSITIONS_FORCEDISABLED;
                    let value: i32 = 1;
                    let _ = DwmSetWindowAttribute(
                        HWND(hwnd.0),
                        DWMWA_TRANSITIONS_FORCEDISABLED,
                        &value as *const i32 as *const _,
                        size_of::<i32>() as u32,
                    );
                };
            }
        }

        // Small delay to allow event loop to process
        tokio::time::sleep(Duration::from_millis(10)).await;

        // Show the window via Tauri's API so its internal visibility state stays
        // correct — WebView2 only delivers mouse events to windows Tauri tracks
        // as visible.
        //
        // hide_btui_window uses win.hide() (not minimize), so win.unminimize()
        // would silently do nothing here (it only restores minimized windows).
        // win.show() handles both the hidden-by-hide() case and the genuinely
        // minimized case.
        //
        // This momentarily activates the BTUI window.  The WinEvent hook in
        // window_listener immediately detects the BTUI title gaining focus, sees
        // that input-mode is NOT active, and calls set_foreground(game_pid) to
        // hand keyboard focus back to the game within milliseconds.
        // The explicit set_foreground below is a belt-and-suspenders fallback.
        let _ = win.show();

        // Re-apply WS_EX_NOACTIVATE immediately after showing.
        // Tauri's show() calls ShowWindow(SW_SHOW) which programmatically
        // activates the window regardless of WS_EX_NOACTIVATE (that style only
        // blocks user-click activation, not ShowWindow).  The WinEvent hook will
        // detect the activation and return keyboard focus to the game.  But we
        // must also ensure WS_EX_NOACTIVATE is set BEFORE the user can click the
        // window — on reopen, the style may have been cleared by Tauri or
        // WebView2 during the hide/show cycle, so we re-apply it here directly
        // in native code rather than relying on the frontend IPC roundtrip.
        #[cfg(target_os = "windows")]
        if let Ok(hwnd) = win.hwnd() {
            unsafe {
                crate::win_help::overlay_focus::apply_noactivate(hwnd.0 as isize);
            }
        }

        // Small delay before emitting events
        tokio::time::sleep(Duration::from_millis(10)).await;

        // Notify the frontend so it can update React state (isClosed, etc.).
        // The frontend must NOT call show()/setAlwaysOnTop() in response — those
        // would re-activate the overlay AFTER the game has already regained focus.
        if scale != 1.0 {
            let _ = win.emit("update-scale", serde_json::json!({ "scale": scale }));
        }
        let _ = win.emit(
            "force_show",
            serde_json::json!({
                "url": url,
                "windowName": window_name_label,
            }),
        );

        // Small delay before the explicit safety-net focus restore.
        tokio::time::sleep(Duration::from_millis(10)).await;

        // Return keyboard focus to the game.  The WinEvent hook will usually
        // have already done this, but call it again here to be safe.
        let pid = get_daoc_pid(app.state::<DAOCProcessId>());
        focus_game_window(pid);

        return Ok(());
    }

    // Window creation logic
    let mut pos = WindowPosConfig {
        x: 100.0,
        y: 100.0,
        windowScale: 1.0,
    };
    let mut loaded_saved_position = false;

    if let Some(parsed) = read_saved_window_position(&app, type_str) {
        pos = parsed;
        loaded_saved_position = true;
        log::info!("Read saved window position {:?}", pos);
    }

    if let Some(extra) = &extra_data {
        if let Some(s) = extra.scale {
            if s >= 50.0 && s <= 150.0 {
                pos.windowScale = s / 100.0;
                log::info!("[WindowHandler] Using command scale: {}", s);
            }
        }
    }

    // Calculate dimensions
    let final_width = width * pos.windowScale;
    let final_height = height * pos.windowScale;
    let url_with_param = format!(
        "{}{}windowScale={}",
        url,
        if url.contains('?') { "&" } else { "?" },
        pos.windowScale
    );

    if type_str == "LootRoll" && !loaded_saved_position {
        if let Ok(Some(monitor)) = app.primary_monitor() {
            let monitor_scale = monitor.scale_factor();
            let monitor_pos = monitor.position();
            let monitor_size = monitor.size();
            let monitor_x = monitor_pos.x as f64 / monitor_scale;
            let monitor_y = monitor_pos.y as f64 / monitor_scale;
            let monitor_width = monitor_size.width as f64 / monitor_scale;
            let monitor_height = monitor_size.height as f64 / monitor_scale;

            pos.x = monitor_x + ((monitor_width - final_width) / 2.0).max(0.0);
            pos.y = monitor_y + ((monitor_height - final_height) / 2.0).max(0.0);
        }
    }

    if type_str == "Tips" && !loaded_saved_position {
        if let Ok(Some(monitor)) = app.primary_monitor() {
            let monitor_scale = monitor.scale_factor();
            let monitor_pos = monitor.position();
            let monitor_size = monitor.size();
            let monitor_x = monitor_pos.x as f64 / monitor_scale;
            let monitor_y = monitor_pos.y as f64 / monitor_scale;
            let monitor_width = monitor_size.width as f64 / monitor_scale;
            let monitor_height = monitor_size.height as f64 / monitor_scale;

            // Centered horizontally, roughly three-quarters of the way toward
            // the top of the screen (window centered around the 1/4 height mark).
            pos.x = monitor_x + ((monitor_width - final_width) / 2.0).max(0.0);
            pos.y = monitor_y + (monitor_height * 0.25 - final_height / 2.0).max(0.0);
        }
    }

    // The two bars are stacked across the top middle of the screen, buffs above
    // debuffs, with the debuff bar starting below where a full buff bar ends so
    // the two never run into each other however many effects are up. Only ever
    // the starting point: anywhere the player drags them to is a saved position
    // and wins from then on.
    if (type_str == "PositiveEffects" || type_str == "NegativeEffects") && !loaded_saved_position {
        if let Ok(Some(monitor)) = app.primary_monitor() {
            let monitor_scale = monitor.scale_factor();
            let monitor_pos = monitor.position();
            let monitor_size = monitor.size();
            let monitor_x = monitor_pos.x as f64 / monitor_scale;
            let monitor_y = monitor_pos.y as f64 / monitor_scale;
            let monitor_width = monitor_size.width as f64 / monitor_scale;

            pos.x = monitor_x + ((monitor_width - final_width) / 2.0).max(0.0);
            pos.y = monitor_y
                + if type_str == "PositiveEffects" {
                    0.0
                } else {
                    final_height + EFFECTS_WINDOW_GAP * pos.windowScale
                };
        }
    }

    if type_str == "FloatingUi" {
        if let Some((x, y)) = resolve_floating_ui_position(&app, final_width, final_height) {
            pos.x = x;
            pos.y = y;
        }
    }

    if type_str == "TooltipOverlay" {
        // Pin the overlay to the primary monitor's origin so screen-space
        // tooltip coordinates map 1:1 onto its client area.
        if let Ok(Some(monitor)) = app.primary_monitor() {
            let monitor_scale = monitor.scale_factor();
            pos.x = monitor.position().x as f64 / monitor_scale;
            pos.y = monitor.position().y as f64 / monitor_scale;
        } else {
            pos.x = 0.0;
            pos.y = 0.0;
        }
    }

    if type_str == "FloatingUiPositionEditor" {
        // Open the editor at the saved position when one exists.  Otherwise
        // center it on the user's monitor so it is easy to grab immediately.
        if let Some((x, y)) =
            resolve_floating_ui_position_editor_position(&app, final_width, final_height)
        {
            pos.x = x;
            pos.y = y;
        }
    }

    if type_str == "BTMenu" && !loaded_saved_position {
        if let Some((x, y)) = compute_bt_menu_position(&app, final_width, final_height) {
            pos.x = x;
            pos.y = y;
        }
    }

    // Create window as HIDDEN initially to avoid event loop warnings
    let window_title = if type_str == "FloatingUiPositionEditor" {
        "Floating UI Position Editor".to_string()
    } else {
        format!("BTUI - {}", window_name_label)
    };

    let mut builder = WebviewWindowBuilder::new(
        &app,
        &label_lower,
        tauri::WebviewUrl::App(url_with_param.into()),
    )
    .title(window_title)
    .inner_size(final_width, final_height)
    .position(pos.x, pos.y)
    .visible(false) // Start HIDDEN to configure before showing
    .disable_drag_drop_handler(); // Required: allows HTML5 drag-and-drop within the webview on Windows

    #[cfg(target_os = "windows")]
    {
        builder = builder
            .always_on_top(true)
            .skip_taskbar(true)
            .transparent(true)
            .decorations(false)
            .resizable(false)
            .shadow(false);
    }

    #[cfg(not(target_os = "windows"))]
    {
        let config = get_config(app.state::<ConfigState>());
        let experimental_x11_overlay = config.ui_options.btui_window_mode == "x11Overlay"
            && linux_display_server() == Some("x11");

        if experimental_x11_overlay {
            log::info!(
                "[WindowHandler] Using experimental Linux X11 overlay mode for {}",
                window_name_label
            );
            builder = builder
                .always_on_top(true)
                .skip_taskbar(true)
                .transparent(true)
                .decorations(false)
                .resizable(false)
                .shadow(false);
        } else {
            if config.ui_options.btui_window_mode == "x11Overlay" {
                log::warn!(
                    "[WindowHandler] Linux X11 overlay mode requested but X11 is unavailable; falling back to companion window mode"
                );
            }
            builder = builder
                .always_on_top(false)
                .skip_taskbar(false)
                .transparent(false)
                .decorations(true)
                .resizable(true)
                .shadow(true);
        }
    }

    if type_str == "FloatingUiPositionEditor" {
        builder = builder
            .always_on_top(true)
            .skip_taskbar(true)
            .transparent(false)
            // Keep the editor borderless so it behaves like the overlay.
            .decorations(false)
            .resizable(false);
    }

    let combined_init_script = if init_script.is_empty() {
        TEXT_SCALE_LOCK_INIT_SCRIPT.to_string()
    } else {
        format!("{TEXT_SCALE_LOCK_INIT_SCRIPT}\n{init_script}")
    };

    builder = builder.initialization_script(&combined_init_script);

    match builder.build() {
        Ok(win) => {
            log::info!("[WindowHandler] Window created: {}", window_name_label);

            if type_str == "FloatingUiPositionEditor" {
                let _ = win.set_always_on_top(true);
                let _ = win.show();
                // Apply this after show as well: the Windows overlay style can
                // be re-applied while WebView2 is being initialized.
                let _ = win.set_ignore_cursor_events(false);
                #[cfg(target_os = "windows")]
                if let Ok(hwnd) = win.hwnd() {
                    unsafe {
                        crate::win_help::overlay_focus::make_interactive(hwnd.0 as isize);
                    }
                }
                let _ = win.set_focus();
                return Ok(());
            }

            if type_str == "TooltipOverlay" {
                let _ = win.set_position(tauri::LogicalPosition::new(pos.x, pos.y));
                let _ = win.set_always_on_top(true);
                let _ = win.set_ignore_cursor_events(true);
                show_window_without_activating(&win);
                #[cfg(target_os = "windows")]
                if let Ok(hwnd) = win.hwnd() {
                    unsafe {
                        crate::win_help::overlay_focus::apply_noactivate(hwnd.0 as isize);
                    }
                }
                return Ok(());
            }

            if type_str == "FloatingUi" {
                let _ = win.set_position(tauri::LogicalPosition::new(pos.x, pos.y));
                show_floating_ui_window(&app, &win).await;
                if let Some(payload) = extra_data.as_ref().and_then(|extra| extra.payload.as_ref())
                {
                    let event_script = build_floating_ui_batch_script(payload);
                    let _ = win.eval(&event_script);
                }
            }

            // Disable animations BEFORE showing the window
            #[cfg(target_os = "windows")]
            {
                if let Ok(hwnd) = win.hwnd() {
                    let _ = unsafe {
                        use std::mem::size_of;
                        use windows::Win32::Foundation::HWND;
                        use windows::Win32::Graphics::Dwm::DwmSetWindowAttribute;
                        use windows::Win32::Graphics::Dwm::DWMWA_TRANSITIONS_FORCEDISABLED;
                        let value: i32 = 1;
                        let _ = DwmSetWindowAttribute(
                            HWND(hwnd.0),
                            DWMWA_TRANSITIONS_FORCEDISABLED,
                            &value as *const i32 as *const _,
                            size_of::<i32>() as u32,
                        );
                    };
                }
            }

            // Apply WS_EX_NOACTIVATE so that mouse clicks on this BTUI overlay
            // never steal keyboard focus or audio priority from the game.
            // NOTE: we do NOT apply it here at creation time. WebView2's Chromium
            // compositor requires WM_ACTIVATE to initialise its rendering pipeline.
            // Applying WS_EX_NOACTIVATE before the window is ever shown would
            // prevent WM_ACTIVATE from being delivered, leaving a blank window.
            // Instead the frontend calls `apply_btui_noactivate` right after
            // `getCurrentWebviewWindow().show()` so WebView2 has already started
            // compositing before we suppress future activations.

            // Do NOT call win.show() here for normal BTUI windows. BTUIWindow
            // (frontend) calls getCurrentWebviewWindow().show() after it has
            // set the correct window size from localStorage. Showing early
            // would cause the window to flash from the default 1000×657
            // creation size to the user's saved scale before hiding again.
            // FloatingUi is the exception and is shown above with
            // SW_SHOWNA / no-activate behavior.

            if type_str == "FloatingUi" {
                return Ok(());
            }

            // Hand focus back to the game once the window has been created.
            let pid = get_daoc_pid(app.state::<DAOCProcessId>());
            focus_game_window(pid);
        }
        Err(e) => {
            log::error!(
                "[WindowHandler] got error opening {}: {}",
                window_name_label,
                e
            );
        }
    }

    Ok(())
}

#[tauri::command]
pub fn start_shift_drag(window: WebviewWindow) -> Result<bool, String> {
    #[cfg(target_os = "windows")]
    {
        use windows::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON, VK_SHIFT};

        let shift_held = unsafe { GetAsyncKeyState(i32::from(VK_SHIFT.0)) } < 0;
        log::info!(
            "[ShiftDrag] requested by {} shift_held={}",
            window.label(),
            shift_held
        );

        if shift_held {
            // Tell the foreground hook to stand down: the move is a modal loop
            // that dies the moment focus goes back to the game.
            crate::win_help::overlay_focus::begin_drag_mode();

            // Balance the count here rather than from the watchdog: if the drag
            // never starts there is no watchdog, and a second decrement would
            // end drag mode for some other drag that is still running.
            if let Err(error) = window.start_dragging() {
                crate::win_help::overlay_focus::end_drag_mode();
                return Err(format!("Failed to start Shift-drag: {error}"));
            }

            // The modal loop gives us no completion callback, so watch the
            // mouse button instead and stand the hook back up on release.
            let pid = get_daoc_pid(window.app_handle().state::<DAOCProcessId>());
            std::thread::spawn(move || {
                let deadline = std::time::Instant::now() + std::time::Duration::from_secs(30);
                while unsafe { GetAsyncKeyState(i32::from(VK_LBUTTON.0)) } < 0 {
                    if std::time::Instant::now() > deadline {
                        log::warn!("[ShiftDrag] release watch timed out; ending drag mode");
                        break;
                    }
                    std::thread::sleep(std::time::Duration::from_millis(40));
                }
                crate::win_help::overlay_focus::end_drag_mode();
                focus_game_window(pid);
                log::info!("[ShiftDrag] drag finished; focus returned to game");
            });

            return Ok(true);
        }
    }

    Ok(false)
}

// Start a native window drag for a BTUI overlay from a UI handle (the move
// corner), no Shift key required.
//
// Same reasoning as [`start_shift_drag`]: BTUI overlays carry
// `WS_EX_NOACTIVATE` and the window listener returns focus to the game the
// instant an overlay is foregrounded, which cancels Windows' modal move loop
// before the window moves. Marking drag mode keeps the listener's hands off
// until the mouse button is released. Without this, a plain
// `startDragging()` from the corner button silently does nothing on Windows.
#[tauri::command]
pub fn start_window_drag(window: WebviewWindow) -> Result<bool, String> {
    #[cfg(target_os = "windows")]
    {
        use windows::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON};

        crate::win_help::overlay_focus::begin_drag_mode();

        // Balance the count here rather than from the watchdog: if the drag
        // never starts there is no watchdog, and a second decrement would end
        // drag mode for some other drag that is still running.
        if let Err(error) = window.start_dragging() {
            crate::win_help::overlay_focus::end_drag_mode();
            return Err(format!("Failed to start window drag: {error}"));
        }

        let pid = get_daoc_pid(window.app_handle().state::<DAOCProcessId>());
        std::thread::spawn(move || {
            let deadline = std::time::Instant::now() + std::time::Duration::from_secs(30);
            while unsafe { GetAsyncKeyState(i32::from(VK_LBUTTON.0)) } < 0 {
                if std::time::Instant::now() > deadline {
                    log::warn!("[WindowDrag] release watch timed out; ending drag mode");
                    break;
                }
                std::thread::sleep(std::time::Duration::from_millis(40));
            }
            crate::win_help::overlay_focus::end_drag_mode();
            focus_game_window(pid);
            log::info!("[WindowDrag] drag finished; focus returned to game");
        });

        return Ok(true);
    }

    #[cfg(not(target_os = "windows"))]
    {
        window
            .start_dragging()
            .map_err(|error| format!("Failed to start window drag: {error}"))?;
        Ok(true)
    }
}

// Write every window's position and size to disk.
//
// This MUST stay a non-async command. Tauri runs sync commands inline on the
// main thread, which is the only place a window-state save is safe:
//
// `start_dragging` hands the window to Windows' modal move loop, which also runs
// on the main thread and takes the window-state plugin's cache lock on every
// WM_MOVE. The plugin's own `save_window_state` command is `async`, so it runs
// on a worker, grabs that cache lock and then blocks waiting for the main thread
// to answer window getters — and a save that overlaps a live drag deadlocks both
// threads for good. Running here instead, the getters resolve inline and the
// cache lock is only ever held by the main thread, so the two cannot interleave
// at all. A drag in progress also means this command simply is not dispatched
// until the modal loop ends, rather than racing it.
//
// The plugin already records each window's position into its in-memory cache on
// every WM_MOVE, so callers do not need to flush near a drag to capture it. Rare
// flushes (leaving the world, shutting down) persist exactly the same geometry.
#[tauri::command]
pub fn flush_window_state(app: AppHandle) -> Result<(), String> {
    app.save_window_state(StateFlags::POSITION | StateFlags::SIZE)
        .map_err(|error| format!("Failed to save window state: {error}"))
}

#[tauri::command]
pub async fn run_command(
    window: WebviewWindow,
    command: String,
    args: Vec<String>,
    char_select_combos: Vec<String>,
    class_buttons: Vec<String>,
) -> Result<String, String> {
    log::info!(
        "[Commands] run_command requested command={} arg_count={} args={:?} char_select_patches={} class_button_patches={}",
        command,
        args.len(),
        redacted_launch_args(&args),
        char_select_combos.len(),
        class_buttons.len()
    );
    let app = window.app_handle();
    if args.len() < 4 {
        log::error!(
            "[Commands] Invalid DAoC launch arguments. Expected >=4, got {}",
            args.len()
        );
        return Err(format!(
            "Invalid DAoC launch arguments: expected at least 4 values, got {}",
            args.len()
        ));
    }

    log::info!(
        "[Commands] Launch request resolved game_path={} server={} account={} secret_len={} optional_arg_count={}",
        args[0],
        args[1],
        args[2],
        args[3].chars().count(),
        args.len().saturating_sub(4)
    );

    // Check if game1127.dll is already open (DAOC is running)
    let mut sys = System::new_all();
    sys.refresh_all();
    if let Some(p) = find_daoc_process_id(&sys) {
        set_daoc_pid(app.state::<DAOCProcessId>(), p);
        #[cfg(target_os = "windows")]
        {
            let config = get_config(app.state::<ConfigState>());
            let options = nameplate_patch::NameplateDistanceOptions {
                player_range: nameplate_patch::FIXED_PLAYER_NAMEPLATE_RANGE,
                monster_range: config
                    .ui_options
                    .nameplate_distance_patch
                    .monster_range
                    .clamp(1200.0, 4000.0),
            };
            match nameplate_patch::apply_nameplate_distance_patch(p, options) {
                Ok(result) => log::info!(
                    "[NameplatePatch] {} player_range={} monster_range={}",
                    result.status,
                    result.player_range,
                    result.monster_range
                ),
                Err(err) => log::error!("[NameplatePatch] Failed to apply patch: {}", err),
            }
            match crate::win_help::siege_vehicle_patch::apply_siege_vehicle_patch(p) {
                Ok(result) => log::info!(
                    "[SiegeVehiclePatch] runtime proximity adjustment active at module base 0x{:X} branch_restored={} sample_offsets_relaxed={}",
                    result.module_base,
                    result.branch_restored,
                    result.sample_offsets_relaxed
                ),
                Err(err) => log::error!("[SiegeVehiclePatch] Failed to apply patch: {}", err),
            }
            log::info!(
                "[Blackthorn] DLL injection disabled; skipping blackthorn.dll attach for running client."
            );
        }
        log::info!(
            "[Commands] Game is already running with PID {}, ignoring launch request",
            p
        );
        #[cfg(target_os = "linux")]
        log::info!(
            "[LinuxLaunch] Existing game process detected; skipping fresh launch and reusing PID {}",
            p
        );
        spawn_foreground_hook_when_game_ready(app.clone(), Duration::from_secs(1));
        return Ok("Game already running".to_string());
    }

    #[cfg(target_os = "linux")]
    {
        let config = get_config(app.state::<ConfigState>());
        log::info!(
            "[LinuxLaunch] launch_mode={} custom_command_set={} display={:?} path_len={} bt_runner_env_set={}",
            config.ui_options.linux_game_launch_mode,
            !config.ui_options.linux_game_custom_command.trim().is_empty(),
            linux_display_server(),
            env::var_os("PATH").map(|value| value.len()).unwrap_or(0),
            env::var("BT_LAUNCHER_GAME_RUNNER")
                .ok()
                .is_some_and(|value| !value.trim().is_empty())
        );
        if config.ui_options.linux_game_launch_mode == "manual" {
            let manual_command = build_linux_manual_launch_command(&args, false);
            let redacted_manual_command = build_linux_manual_launch_command(&args, true);
            log::info!(
                "[Commands] Linux manual launch mode is enabled. Waiting for user-started game. Suggested command: {}",
                redacted_manual_command
            );

            let daoc_state = app.state::<DAOCProcessId>();
            match wait_for_manual_game_pid(daoc_state, Duration::from_secs(300)) {
                Ok(pid) => {
                    log::info!("[Commands] Detected manually started DAoC PID {}", pid);
                    log::info!(
                        "[LinuxLaunch] Manual launch flow succeeded, minimizing launcher and installing foreground hook"
                    );
                    let _ = window.clone().minimize();
                    spawn_foreground_hook_when_game_ready(app.clone(), Duration::from_secs(1));
                    return Ok("Game detected".to_string());
                }
                Err(err) => {
                    log::error!(
                        "[LinuxLaunch] Manual launch flow timed out or failed: {}. Suggested command: {}",
                        err,
                        redacted_manual_command
                    );
                    return Err(format!(
                        "{} Start DAoC manually with: {}",
                        err, manual_command
                    ));
                }
            }
        }
    }

    log::info!("[Commands] Minimizing launcher before game launch");
    let _ = window.clone().minimize();
    //hide_show(HIDE_ALL_NAME, app);
    log::debug!("char_select_combos: {:?}", char_select_combos);
    log::debug!("class_buttons: {:?}", class_buttons);

    let mut daoc_args = DaocArgs {
        game_path: args[0].clone(),
        ip: args[1].clone(),
        port: 10300,
        account: args[2].clone(),
        password: args[3].clone(),
        character: None,
        realm: None,
        char_patch: char_select_combos,
        button_patch: class_buttons,
        nameplate_distance_patch: None,
        #[cfg(target_os = "linux")]
        custom_command: None,
    };

    #[cfg(target_os = "windows")]
    {
        let config = get_config(app.state::<ConfigState>());
        daoc_args.nameplate_distance_patch = Some(nameplate_patch::NameplateDistanceOptions {
            player_range: nameplate_patch::FIXED_PLAYER_NAMEPLATE_RANGE,
            monster_range: config
                .ui_options
                .nameplate_distance_patch
                .monster_range
                .clamp(1200.0, 4000.0),
        });
    }

    #[cfg(target_os = "linux")]
    {
        let config = get_config(app.state::<ConfigState>());
        let custom_command = config.ui_options.linux_game_custom_command.trim();
        if !custom_command.is_empty() {
            daoc_args.custom_command = Some(custom_command.to_string());
            log::info!(
                "[LinuxLaunch] Using custom Linux command from launcher settings chars={}",
                custom_command.chars().count()
            );
        } else {
            log::info!("[LinuxLaunch] Using auto-detected Linux game runner");
        }
    }

    if args.len() > 5 {
        daoc_args.character = Some(args[4].clone());
        daoc_args.realm = Some(args[5].clone());
        log::info!(
            "[Commands] Launch includes created character={} realm={}",
            args[4],
            args[5]
        );
    }
    let daoc_state = app.state::<DAOCProcessId>();
    spawn_foreground_hook_when_game_ready(app.clone(), Duration::from_secs(60));
    log::info!("[Commands] Starting DAoC process now");
    // start_daoc blocks until the game exits, so we set Discord presence
    // immediately before entering that blocking launch flow.
    discord_rpc::set_discord_playing();

    if let Err(err) = start_daoc(daoc_args, daoc_state) {
        let message = format!("Failed to start DAoC: {}", err);
        log::error!("[Commands] {}", message);
        discord_rpc::clear_discord_rpc();
        set_daoc_pid(app.state::<DAOCProcessId>(), 0);
        if let Some(launcher) = app.get_webview_window(LAUNCHER_WINDOW_NAME) {
            let _ = launcher.unminimize();
            let _ = launcher.show();
            let _ = launcher.set_focus();
        }
        return Err(message);
    }

    // let cwd = env::current_dir().unwrap();
    // println!("Current working directory: {}", cwd.display());

    // let current_dir = env::current_dir().unwrap();
    // let exe_path = env::current_exe().unwrap();
    // let exe_dir = exe_path.parent().unwrap();
    // let relative = diff_paths(&exe_dir, &current_dir).unwrap();

    // println!("command: {}", command);

    // println!(
    //     "Relative path from current_dir to executable: {}",
    //     relative.display()
    // );

    /*  let full_command_path: PathBuf = relative.join(&command);
        println!("Full command path: {}", full_command_path.display());
    */
    // if args.is_empty() {
    //     println!(
    //         "args is emptyyyyy: {}",
    //         relative.to_string_lossy().to_string()
    //     );
    //     // args.push(relative.to_string_lossy().to_string());
    // } else {
    //     println!("not empty");
    // }

    // let output = Command::new(&command)
    //     .args(&args)
    //     .output()
    //     .map_err(|e| e.to_string());
    // println!("run_command: {:#?}", output);

    log::info!("[Commands] Game exited");
    discord_rpc::clear_discord_rpc();
    set_daoc_pid(app.state::<DAOCProcessId>(), 0);
    hide_show(LAUNCHER_WINDOW_NAME, &app);
    log::info!("[Commands] Launcher restored after game exit");
    Ok("Done".to_string())
}

#[tauri::command]
pub async fn run_command_async(command: String, args: Vec<String>) -> String {
    log::info!(
        "[Commands] run_command_async requested command={} arg_count={} args={:?}",
        command,
        args.len(),
        redacted_launch_args(&args)
    );
    let cwd = env::current_dir().unwrap();
    println!("Current working directory: {}", cwd.display());

    let current_dir = env::current_dir().unwrap();
    let exe_path = env::current_exe().unwrap();
    let exe_dir = exe_path.parent().unwrap();
    let relative = diff_paths(&exe_dir, &current_dir).unwrap();

    println!("command: {}", command);

    println!(
        "Relative path from current_dir to executable: {}",
        relative.display()
    );

    /*  let full_command_path: PathBuf = relative.join(&command);
        println!("Full command path: {}", full_command_path.display());
    */
    if args.is_empty() {
        println!(
            "args is emptyyyyy: {}",
            relative.to_string_lossy().to_string()
        );
        // args.push(relative.to_string_lossy().to_string());
    } else {
        println!("not empty");
    }

    let result = Command::new(&command).args(&args).spawn();

    match result {
        Ok(child) => {
            log::info!(
                "[Commands] run_command_async spawned successfully command={} pid={}",
                command,
                child.id()
            );
        }
        Err(err) => {
            log::error!(
                "[Commands] run_command_async failed command={} error={}",
                command,
                err
            );
        }
    }

    "Done".to_string()
}

// this code is RUSTY
#[tauri::command]
pub fn greet(name: &str) -> String {
    format!("Hello, {}! You've been greeted from Rust!", name)
}

// HELPERS SECTION

#[cfg(any())]
async fn download_files_from_patchlist(
    app: &AppHandle,
    game_path: String,
) -> std::result::Result<(), Box<dyn std::error::Error>> {
    let patchlist_url = "https://blackthorn.b-cdn.net/patchlist_stamped.txt";
    let patchlist_text = reqwest::get(patchlist_url).await?.text().await?;

    let version_url = "https://blackthorn.b-cdn.net/version.txt";
    let version_text = reqwest::get(version_url).await?.text().await?;

    // Check if version.txt exists and matches the remote version
    let game_dir = PathBuf::from(&game_path);
    let version_path = game_dir.join("version.txt");
    println!("version_path: {}", version_path.display());
    if let Ok(local_version) = std::fs::read_to_string(&version_path) {
        println!("Local version file contents: {}", local_version);
        if local_version.trim() == version_text.trim() {
            println!("Version matches, no update needed");
            return Ok(());
        }
    }

    println!("{}", patchlist_text);

    // Splitting text into lines and downloading each file
    for line in patchlist_text.lines() {
        if let "https://blackthorn.b-cdn.net/" = line {
            println!("Skipping {}", line);
            continue;
        }
        if line.contains("zip") == false {
            //println!("Skipping {}", line);
            // continue;
        }
        if line.trim().is_empty() {
            println!("skipping empty line");
            continue;
        }

        let parts: Vec<&str> = line.split('|').collect();
        let my_data = DownloadProgress {
            current_file: parts[0].to_string(),
        };
        // Serialize the struct to a JSON string
        let serialized_data = serde_json::to_string(&my_data).expect("failed to serialize data");
        app.emit("downloadprogress", Some(json!(serialized_data)))
            .unwrap();

        let filename = game_dir.join(parts[0]);
        let url = "https://blackthorn.b-cdn.net/".to_string() + parts[0];
        println!("Downloading: {}", url);
        download_file(url, filename).await?;
    }

    println!("All files downloaded successfully!");

    let my_data = DownloadProgress {
        current_file: "Complete".to_string(),
    };
    // Serialize the struct to a JSON string
    let serialized_data = serde_json::to_string(&my_data).expect("failed to serialize data");
    app.emit("downloadprogress", Some(json!(serialized_data)))
        .unwrap();

    Ok(())
}

#[cfg(any())]
async fn download_file(
    url: String,
    path: PathBuf,
) -> std::result::Result<(), Box<dyn std::error::Error>> {
    // Extracting filename from URL
    let _filename = url.split('/').last().unwrap_or("file");

    if let Some(parent_dir) = path.parent() {
        if !parent_dir.exists() {
            if let Err(err) = create_dir_all(parent_dir) {
                eprintln!("Error creating directories: {}", err);
                //return;
            }
            println!("Created directories: {:?}", parent_dir);
        } else {
            println!("Directories already exist: {:?}", parent_dir);
        }
    } else {
        eprintln!("Invalid path specified: {}", path.display());
    }

    println!("filename issss {}", path.display());

    // Creating a new file to write the downloaded content
    let mut file = File::create(&path)?;
    println!("file created");

    // Making a GET request to the URL
    let response = reqwest::get(url).await?;

    // Checking if the request was successful
    if response.status().is_success() {
        println!("successful download");
        // Copying the response body to the file
        let content = response.bytes().await?;
        let _ = file.write_all(&content);

        //\frontiers/NIFS/archive.zip
        let pathc = path.clone();

        if pathc.extension().and_then(|extension| extension.to_str()) == Some("zip") {
            println!("unzipping");

            let dest_dir = pathc.parent().map(PathBuf::from).unwrap_or_default();
            println!("unzipping to {}", dest_dir.display());
            //_ = zip_extract(&zip_path, &dest_dir);

            // let target_path = path.replace("/archive.zip", "/josh");
            println!("unzipped to {}", dest_dir.display());
            // let mut archive = zip::ZipArchive::new(file)?;
            // archive.extract(&target_path)?;
        }
        println!("Downloaded: {}", path.display());
    } else {
        println!("fail");
        // If the request was not successful, print an error message
        eprintln!(
            "Failed to download {}: {}",
            path.display(),
            response.status()
        );
    }

    Ok(())
}

// New APP States

impl Deref for CurrentWindow {
    type Target = AtomicI32;

    fn deref(&self) -> &Self::Target {
        &self.0
    }
}

impl Deref for MouseEnabled {
    type Target = AtomicBool;

    fn deref(&self) -> &Self::Target {
        &self.0
    }
}

impl Deref for ChatBoxUsed {
    type Target = AtomicBool;

    fn deref(&self) -> &Self::Target {
        &self.active
    }
}

impl Deref for KeybindThread {
    type Target = AtomicBool;

    fn deref(&self) -> &Self::Target {
        &self.0
    }
}

impl Deref for TrayMenu {
    type Target = Mutex<Menu<Wry>>;

    fn deref(&self) -> &Self::Target {
        &self.0
    }
}

impl Deref for DAOCProcessId {
    type Target = AtomicU32;

    fn deref(&self) -> &Self::Target {
        &self.0
    }
}

// App state management
#[tauri::command]
pub fn set_current_window(state: State<CurrentWindow>, value: i32) {
    _set_current_window(state, value);
}

fn _set_current_window(current_window: State<CurrentWindow>, value: i32) {
    current_window.store(value, Relaxed)
}

pub fn get_current_window(storage: State<CurrentWindow>) -> i32 {
    storage.0.load(Relaxed)
}
// remember to call `.manage(MyState::default())`
#[tauri::command]
pub fn set_mouse_enabled(window: WebviewWindow, state: State<MouseEnabled>, enabled: bool) {
    _set_mouse_enabled(state, enabled, window.app_handle());
}

fn _set_mouse_enabled(state: State<MouseEnabled>, enabled: bool, app: &AppHandle) {
    state.store(enabled, Relaxed);
    let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
    let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
    let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
    let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
    let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();

    let _ = craft.set_ignore_cursor_events(enabled);
    _ = map.set_ignore_cursor_events(enabled);
    _ = bug.set_ignore_cursor_events(enabled);
    _ = launcher.set_ignore_cursor_events(enabled);
    _ = market.set_ignore_cursor_events(enabled);
}

#[tauri::command]
pub fn get_current_window_name(window: WebviewWindow) -> String {
    let app = window.app_handle();
    let current_window = get_current_window(app.state::<CurrentWindow>());
    match current_window {
        0 => return LAUNCHER_WINDOW_NAME.into(),

        1 => return CRAFTING_WINDOW_NAME.into(),

        //2 => return JOURNAL_WINDOW_NAME.into(),
        2 => return MAP_WINDOW_NAME.into(),

        3 => return BUG_WINDOW_NAME.into(),

        4 => return MARKET_WINDOW_NAME.into(),

        //6 => return ENHANCE_WINDOW_NAME.into(),
        _ => return LAUNCHER_WINDOW_NAME.into(),
    }
}

#[tauri::command]
pub fn get_mouse_enabled(storage: State<MouseEnabled>) -> bool {
    storage.0.load(Relaxed)
}

#[tauri::command]
pub fn get_keybind_thread(storage: State<KeybindThread>) -> bool {
    storage.0.load(Relaxed)
}

#[tauri::command]
pub fn set_keybind_thread(storage: State<KeybindThread>, thread_running: bool) {
    _set_keybind_thread(storage, thread_running);
}

fn _set_keybind_thread(state: State<KeybindThread>, thread_running: bool) {
    state.store(thread_running, Relaxed);
}

#[tauri::command]
pub fn get_chatbox_used(storage: State<ChatBoxUsed>) -> bool {
    storage.active.load(Relaxed)
}

#[tauri::command]
pub fn set_chatbox_used(storage: State<ChatBoxUsed>, pressed: bool, app: &AppHandle) {
    _set_chatbox_used(storage, pressed, app);
}

fn _set_chatbox_used(state: State<ChatBoxUsed>, enabled: bool, app: &AppHandle) {
    state.active.store(enabled, Relaxed);
    let generation = state.generation.fetch_add(1, Relaxed) + 1;

    if enabled {
        let app = app.clone();
        thread::spawn(move || {
            thread::sleep(Duration::from_secs(15));
            let state = app.state::<ChatBoxUsed>();
            if state.generation.load(Relaxed) == generation {
                state.active.store(false, Relaxed);
            }
        });
    }
}

pub fn set_daoc_pid(state: State<DAOCProcessId>, pid: u32) {
    _set_daoc_pid(state, pid);
}
fn _set_daoc_pid(state: State<DAOCProcessId>, pid: u32) {
    state.0.store(pid, Relaxed);
}

pub fn get_daoc_pid(state: State<DAOCProcessId>) -> u32 {
    state.0.load(Relaxed)
}

#[tauri::command]
pub fn apply_nameplate_distance_patch(
    state: State<DAOCProcessId>,
    player_range: Option<f32>,
    monster_range: Option<f32>,
) -> Result<serde_json::Value, String> {
    let _ = player_range;

    #[cfg(not(target_os = "windows"))]
    {
        let _ = (state, monster_range);
        Err("Nameplate distance memory patching is only supported on Windows".to_string())
    }

    #[cfg(target_os = "windows")]
    {
        let mut pid = get_daoc_pid(state.clone());
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
            if pid != 0 {
                set_daoc_pid(state, pid);
            }
        }

        let options = nameplate_patch::NameplateDistanceOptions {
            player_range: nameplate_patch::FIXED_PLAYER_NAMEPLATE_RANGE,
            monster_range: monster_range.unwrap_or(1200.0).clamp(1200.0, 4000.0),
        };

        if pid == 0 {
            log::error!("[NameplatePatch] Manual apply could not find a running DAoC process");
        } else {
            log::info!(
                "[NameplatePatch] Manual apply request pid={} player_range={} monster_range={}",
                pid,
                options.player_range,
                options.monster_range
            );
        }

        let result = nameplate_patch::apply_nameplate_distance_patch(pid, options)?;
        log::info!(
            "[NameplatePatch] Manual apply result status={} player_range={} monster_range={} refreshed_monster_entries={}",
            result.status,
            result.player_range,
            result.monster_range,
            result.refreshed_monster_entries
        );
        serde_json::to_value(result).map_err(|err| err.to_string())
    }
}

#[tauri::command]
pub fn apply_nameplate_distance_patch_for_client_state(
    state: State<DAOCProcessId>,
    config_state: State<ConfigState>,
    client_state: u32,
) -> Result<Option<serde_json::Value>, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = (state, config_state, client_state);
        Ok(None)
    }

    #[cfg(target_os = "windows")]
    {
        if !matches!(client_state, 2 | 3) {
            return Ok(None);
        }

        let config = get_config(config_state);

        let mut pid = get_daoc_pid(state.clone());
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
            if pid != 0 {
                set_daoc_pid(state, pid);
            }
        }

        if pid == 0 {
            return Err(format!(
                "Could not find DAoC process while applying nameplate patch for client state {}",
                client_state
            ));
        }

        let options = nameplate_patch::NameplateDistanceOptions {
            player_range: nameplate_patch::FIXED_PLAYER_NAMEPLATE_RANGE,
            monster_range: config
                .ui_options
                .nameplate_distance_patch
                .monster_range
                .clamp(1200.0, 4000.0),
        };

        log::info!(
            "[NameplatePatch] Applying patch for client state {} to PID {}",
            client_state,
            pid
        );
        let result = nameplate_patch::apply_nameplate_distance_patch(pid, options)?;
        serde_json::to_value(result)
            .map(Some)
            .map_err(|err| err.to_string())
    }
}

// ─── Chat Log Item Watcher ───────────────────────────────────────────────────

use crate::ChatLogWatchActive;

fn get_daoc_chat_log_path(app: &AppHandle) -> Result<std::path::PathBuf, String> {
    let doc_dir = app
        .path()
        .document_dir()
        .map_err(|e| format!("Could not resolve Documents folder: {}", e))?;
    Ok(doc_dir
        .join("Electronic Arts")
        .join("Dark Age of Camelot")
        .join("chat.log"))
}

fn read_file_tail(path: &std::path::Path, from_offset: u64) -> Result<String, String> {
    use std::io::{Read, Seek, SeekFrom};
    let mut file =
        std::fs::File::open(path).map_err(|e| format!("Failed to open chat.log: {}", e))?;
    let file_len = file
        .seek(SeekFrom::End(0))
        .map_err(|e| format!("Seek error: {}", e))?;
    if file_len <= from_offset {
        return Ok(String::new());
    }
    file.seek(SeekFrom::Start(from_offset))
        .map_err(|e| format!("Seek error: {}", e))?;
    let mut buf = Vec::new();
    file.read_to_end(&mut buf)
        .map_err(|e| format!("Read error: {}", e))?;
    // DAoC chat.log is typically latin-1 / windows-1252 — lossy-convert to UTF-8
    Ok(String::from_utf8_lossy(&buf).into_owned())
}

fn extract_item_block(content: &str) -> Option<String> {
    let begin_marker = "<Begin Info:";
    let end_marker = "<End Info>";
    let begin_pos = content.find(begin_marker)?;
    let after_begin = &content[begin_pos..];
    let end_relative = after_begin.find(end_marker)?;
    let block = &after_begin[..end_relative + end_marker.len()];
    Some(block.to_string())
}

/// Watch the DAoC chat.log for the next item info block (written by `/chatlog`).
/// Returns the raw block text when found, or an error on timeout / cancellation.
#[tauri::command]
pub async fn watch_chat_log_for_item(
    app: AppHandle,
    watch_active: State<'_, ChatLogWatchActive>,
) -> Result<String, String> {
    watch_active.0.store(true, Relaxed);

    let chat_log_path = get_daoc_chat_log_path(&app)?;

    // Record where the file currently ends so we only watch new content
    let initial_offset = if chat_log_path.exists() {
        std::fs::metadata(&chat_log_path)
            .map(|m| m.len())
            .unwrap_or(0)
    } else {
        0u64
    };

    let start = std::time::Instant::now();
    let timeout = Duration::from_secs(60);

    loop {
        if !watch_active.0.load(Relaxed) {
            return Err("Cancelled".to_string());
        }
        if start.elapsed() >= timeout {
            watch_active.0.store(false, Relaxed);
            return Err("Timeout: no item found within 60 seconds. Make sure /chatlog is active and inspect an item in-game.".to_string());
        }

        tokio::time::sleep(Duration::from_millis(400)).await;

        if !chat_log_path.exists() {
            continue;
        }

        let new_content = match read_file_tail(&chat_log_path, initial_offset) {
            Ok(c) => c,
            Err(_) => continue,
        };

        if let Some(block) = extract_item_block(&new_content) {
            watch_active.0.store(false, Relaxed);
            return Ok(block);
        }
    }
}

/// Cancel an in-progress chat log watch.
#[tauri::command]
pub fn cancel_chat_log_watch(watch_active: State<'_, ChatLogWatchActive>) {
    watch_active.0.store(false, Relaxed);
}

#[tauri::command]
pub fn get_chat_input_top_y(state: State<DAOCProcessId>) -> Result<Option<i32>, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = state;
        Ok(None)
    }

    #[cfg(target_os = "windows")]
    {
        let mut pid = get_daoc_pid(state);
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
        }

        crate::win_help::chat_input::read_chat_input_top_y(pid)
    }
}

#[tauri::command]
pub fn find_chat_input_text_address(
    state: State<DAOCProcessId>,
    probe: String,
) -> Result<Option<ChatInputTextAddress>, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = (state, probe);
        Ok(None)
    }

    #[cfg(target_os = "windows")]
    {
        let probe = probe.trim();
        if probe.is_empty() {
            return Ok(None);
        }

        let mut pid = get_daoc_pid(state);
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
        }

        crate::win_help::chat_input::find_chat_input_text_address(pid, probe)
    }
}

#[tauri::command]
pub fn get_chat_input_text_address(
    state: State<DAOCProcessId>,
) -> Result<Option<ChatInputTextAddress>, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = state;
        Ok(None)
    }

    #[cfg(target_os = "windows")]
    {
        let mut pid = get_daoc_pid(state);
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
        }

        crate::win_help::chat_input::get_chat_input_text_address(pid)
    }
}

#[tauri::command]
pub fn read_chat_input_text(
    state: State<DAOCProcessId>,
    address: u64,
    encoding: String,
    max_chars: Option<usize>,
) -> Result<String, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = (state, address, encoding, max_chars);
        Ok(String::new())
    }

    #[cfg(target_os = "windows")]
    {
        let mut pid = get_daoc_pid(state);
        if pid == 0 {
            let mut sys = System::new_all();
            sys.refresh_all();
            pid = find_daoc_process_id(&sys).unwrap_or(0);
        }

        let encoding = crate::win_help::chat_input::ChatInputTextEncoding::from_label(&encoding)
            .ok_or_else(|| format!("Unsupported chat text encoding: {encoding}"))?;

        crate::win_help::chat_input::read_chat_input_text(pid, address, encoding, max_chars)
    }
}

#[derive(Clone, serde::Serialize)]
#[serde(
    rename_all = "camelCase",
    rename_all_fields = "camelCase",
    tag = "event",
    content = "data"
)]
pub enum MajorEvents {
    Actwin { Btui: bool, Daoc: bool },
    Keybind { keybind: String },
}

#[tauri::command]
pub fn close_splashscreen(window: WebviewWindow) {
    let app: &AppHandle = window.app_handle();
    log::info!(
        "[Commands] close_splashscreen invoked by window '{}'",
        window.label()
    );
    if let Some(splash) = app.get_webview_window("splashscreen") {
        log::info!("[Commands] Hiding splashscreen");
        let _ = splash.hide();
    } else {
        log::info!("[Commands] Splashscreen already gone before hide");
    }
    if let Some(launcher) = app.get_webview_window("launcher") {
        log::info!("[Commands] Showing launcher from close_splashscreen");
        let _ = launcher.show();
        let _ = launcher.set_focus();
    } else {
        log::warn!("[Commands] Launcher window missing in close_splashscreen");
    }
    if let Some(splash) = app.get_webview_window("splashscreen") {
        log::info!("[Commands] Closing splashscreen");
        let _ = splash.close();
    } else {
        log::info!("[Commands] Splashscreen already gone before close");
    }
}

/// Apply `WS_EX_NOACTIVATE` to the calling BTUI overlay window.
///
/// Called by the frontend (`BTUIWindow.tsx`) immediately after
/// `getCurrentWebviewWindow().show()` succeeds. At that point WebView2's
/// Chromium compositor has already received `WM_ACTIVATE` and started its
/// rendering pipeline, so suppressing future activations is safe.
///
/// Once set, every subsequent mouse click on the overlay is delivered
/// normally to the webview but the OS never changes the active (keyboard)
/// window, keeping game keyboard focus and audio priority uninterrupted.
#[tauri::command]
pub fn apply_btui_noactivate(window: WebviewWindow) {
    #[cfg(target_os = "windows")]
    {
        if let Ok(hwnd) = window.hwnd() {
            unsafe {
                crate::win_help::overlay_focus::apply_noactivate(hwnd.0 as isize);
            }
            log::debug!(
                "[InputFocus] WS_EX_NOACTIVATE applied to '{}'",
                window.label()
            );
        }
    }
}

#[tauri::command]
pub fn move_window_native(window: WebviewWindow) {
    #[cfg(target_os = "windows")]
    {
        if let Ok(hwnd) = window.hwnd() {
            unsafe {
                let _ = SendMessageW(
                    HWND(hwnd.0),
                    WM_SYSCOMMAND,
                    Some(WPARAM(0xF012 as _)),
                    Some(LPARAM(0)),
                );
            }
        }
    }
}

/// Toggle keyboard-input mode for a BTUI overlay window.
///
/// Called by the frontend whenever a focusable input element (`<input>`,
/// `<textarea>`, `contenteditable`) gains or loses focus.
///
/// - `focused = true`  → remove `WS_EX_NOACTIVATE` from the calling window
///   and bring it to the foreground so the user can type.
/// - `focused = false` → restore `WS_EX_NOACTIVATE` and hand keyboard focus
///   back to the game, keeping the overlay visible and interactive for mouse.
#[tauri::command]
pub fn set_btui_input_focus(window: WebviewWindow, focused: bool, state: State<DAOCProcessId>) {
    #[cfg(target_os = "windows")]
    {
        use crate::win_help::overlay_focus;
        if let Ok(hwnd) = window.hwnd() {
            // Pass the raw isize value to bridge the windows-crate version
            // mismatch between tauri's transitive dep and our direct dep.
            let raw = hwnd.0 as isize;
            unsafe {
                if focused {
                    log::debug!(
                        "[InputFocus] enabling keyboard input for BTUI window '{}'",
                        window.label()
                    );
                    overlay_focus::enable_input(raw);
                } else {
                    log::debug!("[InputFocus] disabling keyboard input for BTUI window '{}', returning focus to game", window.label());
                    let pid = get_daoc_pid(state);
                    // 1. Restore WS_EX_NOACTIVATE and clear INPUT_MODE_ACTIVE.
                    overlay_focus::disable_input(raw);
                    // 2. Set the flag BEFORE SW_HIDE so event_callback's "Other"
                    //    branch knows to ignore the spurious focus event that
                    //    SW_HIDE triggers (the OS briefly moves focus somewhere
                    //    else before we hand it to the game in step 4).
                    overlay_focus::start_focus_restore();
                    // 3. SW_HIDE delivers WM_ACTIVATE(WA_INACTIVE) to the BTUI
                    //    window, which forces Chromium/WebView2 to release its
                    //    internal foreground lock. Without this step,
                    //    SetForegroundWindow(game) is silently blocked.
                    use windows::Win32::UI::WindowsAndMessaging::{ShowWindow, SW_HIDE, SW_SHOWNA};
                    ShowWindow(HWND(raw as _), SW_HIDE);
                    // 4. Re-show without activating. Both calls complete within
                    //    microseconds — well within one DWM compositing frame —
                    //    so the window never visually disappears.
                    ShowWindow(HWND(raw as _), SW_SHOWNA);
                    // 5. Hand keyboard focus to the game. Chromium's lock was
                    //    released in step 3, so SetForegroundWindow now succeeds.
                    //    event_callback will see "Dark Age of Camelot" and clear
                    //    the FOCUS_RESTORE flag via finish_focus_restore().
                    focus_game_window(pid);
                }
            }
        }
    }
}

/// Centre another BTUI window across its monitor without touching how far down
/// the screen it sits.
///
/// Worked in physical pixels throughout — window size, window position and
/// monitor bounds are all reported that way — so no scale factor has to be
/// guessed at. The width is whatever the window is right now, which is the
/// point: the caller is the settings window and has no idea how wide the player
/// has made this one.
///
/// Answers `false` when the window is not open, which is not an error: the
/// settings can be changed with the effect windows closed.
#[tauri::command]
pub fn center_btui_window_x(app: AppHandle, label: String) -> Result<bool, String> {
    let Some(window) = app.get_webview_window(&label) else {
        return Ok(false);
    };

    let monitor = window
        .current_monitor()
        .map_err(|error| error.to_string())?
        .or_else(|| window.primary_monitor().ok().flatten())
        .ok_or_else(|| format!("No monitor found for window '{label}'"))?;

    let size = window.outer_size().map_err(|error| error.to_string())?;
    let position = window.outer_position().map_err(|error| error.to_string())?;

    let monitor_position = monitor.position();
    let monitor_size = monitor.size();
    let x = monitor_position.x + ((monitor_size.width as i32 - size.width as i32) / 2).max(0);

    window
        .set_position(tauri::PhysicalPosition::new(x, position.y))
        .map_err(|error| error.to_string())?;

    Ok(true)
}

/// Take the OS frame off an overlay window entirely.
///
/// Windows 11 draws a hairline border around every window — brighter while the
/// window is the active one, which is what a Shift-drag makes it. A window with
/// frame art of its own hides that; one that is nothing but its icons has
/// nothing to hide it behind, so the border is the only thing on screen.
///
/// Both attributes are Windows 11 (build 22000) and later. On anything older
/// the call fails harmlessly, which is also where there is no border to remove.
#[tauri::command]
pub fn suppress_btui_window_border(window: WebviewWindow) {
    #[cfg(target_os = "windows")]
    {
        // DWMWA_WINDOW_CORNER_PREFERENCE / DWMWA_BORDER_COLOR. Spelled as raw
        // ordinals the way the transitions attribute above is: the bound
        // constants are not exposed by every version of the windows crate.
        const DWMWA_WINDOW_CORNER_PREFERENCE: DWMWINDOWATTRIBUTE = DWMWINDOWATTRIBUTE(33);
        const DWMWA_BORDER_COLOR: DWMWINDOWATTRIBUTE = DWMWINDOWATTRIBUTE(34);
        const DWMWCP_DONOTROUND: u32 = 1;
        const DWMWA_COLOR_NONE: u32 = 0xFFFF_FFFE;

        if let Ok(hwnd) = window.hwnd() {
            unsafe {
                let no_border: u32 = DWMWA_COLOR_NONE;
                let _ = DwmSetWindowAttribute(
                    HWND(hwnd.0),
                    DWMWA_BORDER_COLOR,
                    &no_border as *const _ as _,
                    std::mem::size_of::<u32>() as u32,
                );

                // The rounding is drawn as part of the same frame, so a window
                // left rounded still shows its corners once the edges are gone.
                let square: u32 = DWMWCP_DONOTROUND;
                let _ = DwmSetWindowAttribute(
                    HWND(hwnd.0),
                    DWMWA_WINDOW_CORNER_PREFERENCE,
                    &square as *const _ as _,
                    std::mem::size_of::<u32>() as u32,
                );
            }
        }
    }

    #[cfg(not(target_os = "windows"))]
    {
        let _ = window;
    }
}

#[tauri::command]
pub fn hide_btui_window(window: WebviewWindow, label: String) {
    let app: &AppHandle = window.app_handle();
    log::debug!("[Commands] Hiding BTUI window with label: {}", label);

    // Remove the label from active_windows
    let mut active_windows = get_active_windows(app.state::<ActiveBTUIWindows>());
    active_windows.retain(|w| w != &label);
    set_active_windows(active_windows, app.state::<ActiveBTUIWindows>());

    // Hide the window so it is no longer visible. We use hide() rather than
    // minimize() so that SHOW_ALL_ACTIVE_NAME (which only restores minimized
    // windows) does not immediately re-open a window the user just closed.
    if let Some(window_to_hide) = app.get_webview_window(&label) {
        log::info!("[Commands] Found window {} - hiding", label);
        let _ = window_to_hide.hide();
        // Let the window's UI react while it is hidden. The Tips window uses this
        // to reshuffle now, so the new list is already in place before the window
        // is shown again — avoiding a visible mid-open change.
        // Carry the label: a JS listener registered with the default `Any` target
        // receives events aimed at every other window too, so the receiver has to
        // be able to tell whether it was the one hidden.
        let _ = app.emit_to(
            &label,
            "btui-window-hidden",
            serde_json::json!({ "label": label }),
        );
    } else {
        log::warn!("[Commands] Window with label {} not found", label);
    }

    // Set DAOC to focused
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    log::info!("[Commands] Setting DAOC (PID: {}) to focused", pid);
    focus_game_window(pid);
}
#[tauri::command]
pub fn show_open_window(window: WebviewWindow, label: String) {
    let app: &AppHandle = window.app_handle();
    log::info!("[Commands] show_open_windoww with label: {}", label);

    // Find and minimize the window by label
    if let Some(window_to_hide) = app.get_webview_window(&label) {
        log::info!("[Commands] Found window {} - show_open_window", label);
        let _ = window_to_hide.unminimize();
    } else {
        log::warn!(
            "[Commands] show_open_window Window with label {} not found",
            label
        );
    }
}

#[tauri::command]
pub fn set_game_focused(state: State<DAOCProcessId>) {
    log::debug!("got set game focused");
    let pid = get_daoc_pid(state);
    // Release any foreground lock that was held while the launcher or a BTUI
    // window had focus, so the game's SetForegroundWindow call succeeds.
    #[cfg(windows)]
    unsafe {
        use windows::Win32::UI::WindowsAndMessaging::{LockSetForegroundWindow, LSFW_UNLOCK};
        let _ = LockSetForegroundWindow(LSFW_UNLOCK);
    }
    focus_game_window(pid);
}

/// One hit area inside an overlay window, in logical pixels relative to the
/// window's top-left corner — i.e. straight out of `getBoundingClientRect()`.
#[derive(Debug, Clone, serde::Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ClickThroughRect {
    pub x: f64,
    pub y: f64,
    pub width: f64,
    pub height: f64,
}

/// Make everything but the given areas of the calling window click-through, so
/// a mostly-transparent overlay only takes the mouse where it actually draws
/// something and the game gets the rest.
///
/// Windows has no per-pixel hit testing for a composited transparent window, so
/// this is the same trick `set_current_window_clickthrough_title_region` uses:
/// the frontend polls, and each call answers for where the cursor is right now
/// by turning the whole window's click-through on or off.
///
/// Holding Shift keeps the window solid wherever the cursor is inside it. BTUI
/// overlays are moved by Shift-dragging them, and an overlay with nothing drawn
/// in it would otherwise have no grab point at all.
#[tauri::command]
pub fn set_current_window_clickthrough_hit_areas(
    window: WebviewWindow,
    rects: Vec<ClickThroughRect>,
) -> Result<bool, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = rects;
        window
            .set_ignore_cursor_events(false)
            .map_err(|e| e.to_string())?;
        return Ok(false);
    }

    #[cfg(target_os = "windows")]
    {
        use windows::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_SHIFT};

        let hwnd = window.hwnd().map_err(|e| e.to_string())?;
        let mut cursor = POINT { x: 0, y: 0 };
        let mut rect = RECT::default();

        unsafe {
            GetCursorPos(&mut cursor).map_err(|e| e.to_string())?;
            GetWindowRect(HWND(hwnd.0), &mut rect).map_err(|e| e.to_string())?;
        }

        let cursor_in_window = cursor.x >= rect.left
            && cursor.x <= rect.right
            && cursor.y >= rect.top
            && cursor.y <= rect.bottom;

        // Physical pixels: the rects arrive in the webview's logical ones.
        let scale_factor = window.scale_factor().unwrap_or(1.0);
        let x = (cursor.x - rect.left) as f64 / scale_factor;
        let y = (cursor.y - rect.top) as f64 / scale_factor;

        let shift_held = unsafe { GetAsyncKeyState(VK_SHIFT.0 as i32) as u16 & 0x8000 != 0 };
        let cursor_on_hit_area = rects.iter().any(|area| {
            x >= area.x && x <= area.x + area.width && y >= area.y && y <= area.y + area.height
        });

        let should_ignore_cursor = cursor_in_window && !shift_held && !cursor_on_hit_area;

        window
            .set_ignore_cursor_events(should_ignore_cursor)
            .map_err(|e| e.to_string())?;
        Ok(should_ignore_cursor)
    }
}

#[tauri::command]
pub fn set_current_window_clickthrough_title_region(
    window: WebviewWindow,
    title_height: f64,
) -> Result<bool, String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = title_height;
        window
            .set_ignore_cursor_events(false)
            .map_err(|e| e.to_string())?;
        return Ok(false);
    }

    #[cfg(target_os = "windows")]
    {
        let hwnd = window.hwnd().map_err(|e| e.to_string())?;
        let mut cursor = POINT { x: 0, y: 0 };
        let mut rect = RECT::default();

        unsafe {
            GetCursorPos(&mut cursor).map_err(|e| e.to_string())?;
            GetWindowRect(HWND(hwnd.0), &mut rect).map_err(|e| e.to_string())?;
        }

        let scale_factor = window.scale_factor().unwrap_or(1.0);
        let title_height_px = (title_height * scale_factor).ceil() as i32;
        let cursor_in_window = cursor.x >= rect.left
            && cursor.x <= rect.right
            && cursor.y >= rect.top
            && cursor.y <= rect.bottom;
        let cursor_in_title = cursor_in_window && cursor.y <= rect.top + title_height_px;
        let should_ignore_cursor = cursor_in_window && !cursor_in_title;

        window
            .set_ignore_cursor_events(should_ignore_cursor)
            .map_err(|e| e.to_string())?;
        Ok(should_ignore_cursor)
    }
}

#[tauri::command]
pub fn send_chat_to_game(
    message: String,
    state: State<DAOCProcessId>,
    chat_state: State<ChatBoxUsed>,
) -> Result<(), String> {
    let message = message.trim();
    if message.is_empty() {
        return Ok(());
    }

    #[cfg(not(target_os = "windows"))]
    {
        let _ = state;
        let _ = chat_state;
        return Err("Sending chat to the game is only supported on Windows".to_string());
    }

    #[cfg(target_os = "windows")]
    {
        use windows::Win32::UI::Input::KeyboardAndMouse::{
            SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT, KEYEVENTF_KEYUP,
            KEYEVENTF_UNICODE, VIRTUAL_KEY, VK_RETURN,
        };

        fn key_input(vk: VIRTUAL_KEY, key_up: bool) -> INPUT {
            INPUT {
                r#type: INPUT_KEYBOARD,
                Anonymous: INPUT_0 {
                    ki: KEYBDINPUT {
                        wVk: vk,
                        wScan: 0,
                        dwFlags: if key_up {
                            KEYEVENTF_KEYUP
                        } else {
                            Default::default()
                        },
                        time: 0,
                        dwExtraInfo: 0,
                    },
                },
            }
        }

        fn unicode_input(unit: u16, key_up: bool) -> INPUT {
            INPUT {
                r#type: INPUT_KEYBOARD,
                Anonymous: INPUT_0 {
                    ki: KEYBDINPUT {
                        wVk: VIRTUAL_KEY(0),
                        wScan: unit,
                        dwFlags: if key_up {
                            KEYEVENTF_UNICODE | KEYEVENTF_KEYUP
                        } else {
                            KEYEVENTF_UNICODE
                        },
                        time: 0,
                        dwExtraInfo: 0,
                    },
                },
            }
        }

        fn send_inputs(inputs: &[INPUT]) -> Result<(), String> {
            let sent = unsafe { SendInput(inputs, std::mem::size_of::<INPUT>() as i32) };
            if sent as usize != inputs.len() {
                return Err(format!(
                    "SendInput sent {} of {} inputs",
                    sent,
                    inputs.len()
                ));
            }
            Ok(())
        }

        let pid = get_daoc_pid(state);
        if pid == 0 {
            return Err("DAoC is not running".to_string());
        }

        _set_chatbox_used(chat_state, true, APP_HANDLE.get().unwrap());
        focus_game_window(pid);
        thread::sleep(Duration::from_millis(75));

        let enter = [key_input(VK_RETURN, false), key_input(VK_RETURN, true)];
        send_inputs(&enter)?;
        thread::sleep(Duration::from_millis(25));

        let mut inputs = Vec::with_capacity(message.encode_utf16().count() * 2);
        for unit in message.encode_utf16() {
            inputs.push(unicode_input(unit, false));
            inputs.push(unicode_input(unit, true));
        }
        send_inputs(&inputs)?;
        thread::sleep(Duration::from_millis(25));
        send_inputs(&enter)?;
        Ok(())
    }
}

#[cfg(windows)]
#[tauri::command]
pub async fn test_mem_read(win: WebviewWindow) {
    let app = win.app_handle();
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    // --- Initialize Modules ---
    // The Game struct finds all function pointers
    let game = game::Game::new(pid);
    // The GamePointers struct finds all state pointers
    let game_ptrs = game_state::GamePointers::new(pid);
    // --- Demonstrate Reading Game State ---+
    println!("--- Demonstrating Game State Access ---");
    if game_ptrs.player_state != 0 {
        match game_state::read_struct::<game_state::PlayerState>(pid, game_ptrs.player_state) {
            Ok(player) => {
                println!("✅ Success! Player coordinates: {:#?}", player);
            }
            Err(e) => {
                eprintln!("❌ Failed to read PlayerState struct: {}", e);
            }
        }
    } else {
        println!("⚠️ Could not find player_state pointer.");
    }

    if game_ptrs.player_names_state != 0 {
        match game_state::read_struct::<game_state::PlayerNamesState>(
            pid,
            game_ptrs.player_names_state,
        ) {
            Ok(name_state) => {
                match name_state.account_name(&game) {
                    Some(username) => println!("✅ Success! Player account: {:#?} ", username),
                    None => println!("❌ Success! Player Account "),
                }
                match name_state.character_name(&game) {
                    Some(name) => println!("✅ Success! Player Name: {} ", name),
                    None => println!("❌ Success! Player Name"),
                }
                match name_state.guild_name(&game) {
                    Some(guild) => println!("✅ Success! Player guild: {} ", guild),
                    None => println!("❌ Success! Player Guild"),
                }
            }
            Err(e) => {
                eprintln!("❌ Failed to read Player Name State struct: {}", e);
            }
        }
    } else {
        println!("⚠️ Could not find Player Name State pointer.");
    }
}

// #[tauri::command]
// pub async fn start_active_window_check(app: AppHandle, on_event: Channel<MajorEvents>) {
//     thread::spawn(move || {
//         log::debug!("[Commands] starting active window loop");

//         loop {
//             let state = app.state::<AppState>();
//             thread::sleep(Duration::from_secs(5));
//             match get_active_window() {
//                 Ok(active_window) => {
//                     log::debug!(
//                         "[Commands] active window title: [{}] App Name: [{}]",
//                         active_window.title,
//                         active_window.app_name
//                     );
//                     if active_window.title.as_str().contains("Dark Age of Camelot") {
//                         log::debug!("[Commands] DOAC is active");
//                         on_event
//                             .send(MajorEvents::Actwin {
//                                 Btui: false,
//                                 Daoc: true,
//                             })
//                             .unwrap();
//                         continue;
//                     }
//                 }
//                 Err(()) => {
//                     log::error!("error occurred while getting the active window");
//                 }
//             }

//             let open_windows = app.webview_windows();

//             for (l, w) in open_windows {
//                 if w.is_focused().unwrap() {
//                     log::debug!("[Commands] BTUI is active on window {}", l);
//                     on_event
//                         .send(MajorEvents::Actwin {
//                             Btui: true,
//                             Daoc: false,
//                         })
//                         .unwrap();
//                     break;
//                 }
//             }
//         }
//     });
// }

#[tauri::command]
pub fn get_client_version(game_path: String) -> String {
    log::debug!("[Commands] getting client version");
    let version_path = PathBuf::from(game_path).join("version.txt");
    if version_path.exists() {
        let version_text = std::fs::read_to_string(&version_path).unwrap();
        version_text
    } else {
        "0".to_string()
    }
}

#[tauri::command]
pub fn get_hwid(key: String) -> String {
    log::debug!("[Commands] Getting HWID using key {}", key);
    match get_hwid_id(key) {
        Ok(hwid) => hwid,
        Err(e) => "No HWID".to_string(),
    }
}

fn wait_for_recent_stable_file(
    path: &PathBuf,
    earliest_modified: SystemTime,
    max_checks: usize,
    wait_ms: u64,
) -> Result<(), String> {
    let mut previous_len: Option<u64> = None;
    let mut previous_modified: Option<SystemTime> = None;
    let mut stable_checks = 0usize;

    for _ in 0..max_checks {
        if let Ok(metadata) = std::fs::metadata(path) {
            if metadata.is_file() {
                let current_len = metadata.len();
                let current_modified = metadata.modified().unwrap_or(SystemTime::UNIX_EPOCH);
                let is_recent = current_modified.duration_since(earliest_modified).is_ok();
                let is_same = previous_len == Some(current_len)
                    && previous_modified == Some(current_modified);

                if is_recent && is_same {
                    stable_checks += 1;
                    if stable_checks >= 2 {
                        return Ok(());
                    }
                } else {
                    stable_checks = 0;
                }

                previous_len = Some(current_len);
                previous_modified = Some(current_modified);
            }
        }

        thread::sleep(Duration::from_millis(wait_ms));
    }

    Err(format!(
        "Timed out waiting for recent INI write to stabilize: {}",
        path.display(),
    ))
}

#[tauri::command]
pub fn handle_spec_swap_ini(
    character_name: String,
    previous_spec_swap_id: u8,
    new_spec_swap_id: u8,
) -> Result<serde_json::Value, String> {
    log::info!(
        "[SpecSwapINI] Starting INI handling for character={} previousSpecSwapId={} newSpecSwapId={}",
        character_name,
        previous_spec_swap_id,
        new_spec_swap_id
    );

    if !(1..=5).contains(&previous_spec_swap_id) {
        log::error!(
            "[SpecSwapINI] Invalid previous_spec_swap_id={} for character={}",
            previous_spec_swap_id,
            character_name
        );
        return Err(format!(
            "Invalid previous_spec_swap_id {}; expected 1-5",
            previous_spec_swap_id
        ));
    }
    if !(1..=5).contains(&new_spec_swap_id) {
        log::error!(
            "[SpecSwapINI] Invalid new_spec_swap_id={} for character={}",
            new_spec_swap_id,
            character_name
        );
        return Err(format!(
            "Invalid new_spec_swap_id {}; expected 1-5",
            new_spec_swap_id
        ));
    }

    let earliest_logout_write = SystemTime::now()
        .checked_sub(Duration::from_secs(3))
        .unwrap_or(SystemTime::UNIX_EPOCH);
    let appdata = std::env::var("APPDATA")
        .map_err(|_| "Failed to get APPDATA environment variable".to_string())?;
    let blackthorn_path = PathBuf::from(&appdata)
        .join("Electronic Arts")
        .join("Dark Age of Camelot")
        .join("Blackthorn");
    log::info!(
        "[SpecSwapINI] Using Blackthorn directory: {}",
        blackthorn_path.display()
    );

    if !blackthorn_path.exists() {
        log::error!(
            "[SpecSwapINI] Blackthorn directory does not exist: {}",
            blackthorn_path.display()
        );
        return Err(format!(
            "Blackthorn directory does not exist: {}",
            blackthorn_path.display()
        ));
    }

    let current_ini = blackthorn_path.join(format!("{character_name}-5.ini"));
    log::info!(
        "[SpecSwapINI] Waiting for recent logout INI write to stabilize: {}",
        current_ini.display()
    );
    wait_for_recent_stable_file(&current_ini, earliest_logout_write, 120, 250)?;
    log::info!(
        "[SpecSwapINI] Recent logout INI write stabilized: {}",
        current_ini.display()
    );

    let previous_slot_ini =
        blackthorn_path.join(format!("{character_name}-5-{previous_spec_swap_id}.ini"));
    let new_slot_ini = blackthorn_path.join(format!("{character_name}-5-{new_spec_swap_id}.ini"));
    log::info!(
        "[SpecSwapINI] Paths resolved current={} previousSlot={} newSlot={}",
        current_ini.display(),
        previous_slot_ini.display(),
        new_slot_ini.display()
    );

    // First-time swap: save the outgoing active INI, then remove the live INI
    // so the client creates a fresh layout for the target spec on next login.
    if !new_slot_ini.exists() {
        log::info!(
            "[SpecSwapINI] First-time path detected (new slot file missing): {}",
            new_slot_ini.display()
        );

        if previous_slot_ini.exists() {
            log::info!(
                "[SpecSwapINI] Removing existing previous slot INI before first-time copy: {}",
                previous_slot_ini.display()
            );
            std::fs::remove_file(&previous_slot_ini).map_err(|e| {
                log::error!(
                    "[SpecSwapINI] Failed removing previous slot INI {}: {}",
                    previous_slot_ini.display(),
                    e
                );
                format!(
                    "Failed to remove existing previous slot file {}: {}",
                    previous_slot_ini.display(),
                    e
                )
            })?;
        }

        std::fs::copy(&current_ini, &previous_slot_ini).map_err(|e| {
            log::error!(
                "[SpecSwapINI] Failed first-time copy from {} to {}: {}",
                current_ini.display(),
                previous_slot_ini.display(),
                e
            );
            format!(
                "Failed to save first-time slot file {} from {}: {}",
                previous_slot_ini.display(),
                current_ini.display(),
                e
            )
        })?;
        log::info!(
            "[SpecSwapINI] First-time copy succeeded from {} to {}",
            current_ini.display(),
            previous_slot_ini.display()
        );

        std::fs::remove_file(&current_ini).map_err(|e| {
            log::error!(
                "[SpecSwapINI] Failed removing current INI after first-time copy {}: {}",
                current_ini.display(),
                e
            );
            format!(
                "Failed to remove current INI after saving first-time slot {}: {}",
                current_ini.display(),
                e
            )
        })?;
        log::info!(
            "[SpecSwapINI] Removed current INI after first-time save: {}",
            current_ini.display()
        );

        return Ok(json!({
            "ok": true,
            "firstTime": true,
            "characterName": character_name,
            "previousSpecSwapId": previous_spec_swap_id,
            "newSpecSwapId": new_spec_swap_id,
            "currentIni": current_ini.display().to_string(),
            "previousSlotIni": previous_slot_ini.display().to_string()
        }));
    }

    log::info!(
        "[SpecSwapINI] Returning-user path detected. Copying current INI into previous slot and restoring new slot."
    );
    if previous_slot_ini.exists() {
        log::info!(
            "[SpecSwapINI] Removing existing previous slot INI before copy: {}",
            previous_slot_ini.display()
        );
        std::fs::remove_file(&previous_slot_ini).map_err(|e| {
            log::error!(
                "[SpecSwapINI] Failed removing previous slot INI {}: {}",
                previous_slot_ini.display(),
                e
            );
            format!(
                "Failed to remove existing previous slot file {}: {}",
                previous_slot_ini.display(),
                e
            )
        })?;
    }

    std::fs::copy(&current_ini, &previous_slot_ini).map_err(|e| {
        log::error!(
            "[SpecSwapINI] Failed copying {} to {}: {}",
            current_ini.display(),
            previous_slot_ini.display(),
            e
        );
        format!(
            "Failed to copy {} to {}: {}",
            current_ini.display(),
            previous_slot_ini.display(),
            e
        )
    })?;
    log::info!(
        "[SpecSwapINI] Copied current INI {} -> {}",
        current_ini.display(),
        previous_slot_ini.display()
    );

    std::fs::copy(&new_slot_ini, &current_ini).map_err(|e| {
        log::error!(
            "[SpecSwapINI] Failed copying new slot INI {} to current {}: {}",
            new_slot_ini.display(),
            current_ini.display(),
            e
        );
        format!(
            "Failed to copy {} to {}: {}",
            new_slot_ini.display(),
            current_ini.display(),
            e
        )
    })?;
    log::info!(
        "[SpecSwapINI] Restored current INI from new slot {} -> {}",
        new_slot_ini.display(),
        current_ini.display()
    );

    log::info!(
        "[SpecSwapINI] Completed successfully for character={} previousSpecSwapId={} newSpecSwapId={}",
        character_name,
        previous_spec_swap_id,
        new_spec_swap_id
    );
    Ok(json!({
        "ok": true,
        "firstTime": false,
        "characterName": character_name,
        "previousSpecSwapId": previous_spec_swap_id,
        "newSpecSwapId": new_spec_swap_id,
        "currentIni": current_ini.display().to_string(),
        "previousSlotIni": previous_slot_ini.display().to_string(),
        "newSlotIni": new_slot_ini.display().to_string()
    }))
}

#[tauri::command]
pub fn disable_window_animations(app: tauri::AppHandle, label: String) -> Result<(), String> {
    #[cfg(not(target_os = "windows"))]
    {
        let _ = (app, label);
        return Ok(());
    }

    #[cfg(target_os = "windows")]
    {
        let webview = app
            .get_webview_window(&label)
            .ok_or_else(|| format!("No webview window found with label '{label}'"))?;

        // Get the platform window handle (raw-window-handle 0.6)
        let handle = webview
            .window_handle()
            .map_err(|e| format!("window_handle() failed: {e:?}"))?;

        let RawWindowHandle::Win32(win32) = handle.as_raw() else {
            return Err("Not a Win32 window handle".into());
        };

        // win32.hwnd is NonZeroIsize
        let hwnd = HWND(win32.hwnd.get() as *mut std::ffi::c_void);

        unsafe {
            let disable: i32 = 1;
            DwmSetWindowAttribute(
                hwnd,
                DWMWINDOWATTRIBUTE(3), // DWMWA_TRANSITIONS_FORCEDISABLED
                &disable as *const _ as _,
                std::mem::size_of::<i32>() as u32,
            )
            .map_err(|e| format!("DwmSetWindowAttribute failed: {e:?}"))?;
        }

        Ok(())
    }
}

#[tauri::command]
pub fn delete_delve_file() -> Result<String, String> {
    #[cfg(windows)]
    {
        // Get the user's home directory via USERPROFILE environment variable
        let home_dir = env::var("USERPROFILE")
            .map_err(|_| "Could not determine user home directory".to_string())?;

        let file_path = PathBuf::from(home_dir)
            .join("Documents")
            .join("Electronic Arts")
            .join("Dark age of Camelot")
            .join("delve.txt");

        if file_path.exists() {
            match std::fs::remove_file(&file_path) {
                Ok(_) => {
                    log::info!(
                        "[Commands] Successfully deleted delve.txt at: {}",
                        file_path.display()
                    );
                    Ok("Delve file deleted successfully".to_string())
                }
                Err(e) => {
                    log::error!("[Commands] Failed to delete delve.txt: {}", e);
                    Err(format!("Failed to delete file: {}", e))
                }
            }
        } else {
            log::debug!("[Commands] delve.txt not found at: {}", file_path.display());
            Ok("Delve file not found (nothing to delete)".to_string())
        }
    }

    #[cfg(not(windows))]
    {
        Err("Delve file deletion is only supported on Windows".to_string())
    }
}

#[tauri::command]
pub fn get_zone_bounds(
    zone_id: u32,
    state: State<ZoneBoundsState>,
) -> Option<crate::zone_bounds::ZoneBounds> {
    let cache = state.0.lock().unwrap();
    cache.get_bounds(zone_id)
}

#[tauri::command]
pub fn get_all_zone_bounds(state: State<ZoneBoundsState>) -> Vec<crate::zone_bounds::ZoneBounds> {
    let cache = state.0.lock().unwrap();
    cache.get_all_bounds()
}

/// Raise the calling window to the top of the always-on-top band without
/// activating it. Tauri's set_always_on_top no-ops once the flag is already
/// set, so re-asserting it never re-orders siblings; the tooltip overlay
/// calls this on every tooltip show to get above the window the hover came
/// from.
#[tauri::command]
pub fn raise_window_topmost(window: WebviewWindow) -> Result<(), String> {
    #[cfg(target_os = "windows")]
    {
        use raw_window_handle::{HasWindowHandle, RawWindowHandle};
        use windows::Win32::UI::WindowsAndMessaging::{
            SetWindowPos, HWND_TOPMOST, SWP_NOACTIVATE, SWP_NOMOVE, SWP_NOSIZE,
        };
        let raw = window.window_handle().map_err(|e| e.to_string())?;
        let hwnd = match raw.as_raw() {
            RawWindowHandle::Win32(h) => HWND(h.hwnd.get() as _),
            _ => return Err("Not a Win32 window".to_string()),
        };
        unsafe {
            SetWindowPos(
                hwnd,
                Some(HWND_TOPMOST),
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE,
            )
            .map_err(|e| e.to_string())?;
        }
        Ok(())
    }
    #[cfg(not(target_os = "windows"))]
    {
        let _ = window.set_always_on_top(true);
        Ok(())
    }
}

/// Atomically resize and reposition a window in one Win32 call so there is
/// no visible flicker between the size change and the position correction.
/// `x`, `y`, `width`, `height` are all in physical (device) pixels.
#[tauri::command]
pub fn set_window_geometry(
    window: WebviewWindow,
    x: i32,
    y: i32,
    width: i32,
    height: i32,
) -> Result<(), String> {
    #[cfg(target_os = "windows")]
    {
        use raw_window_handle::{HasWindowHandle, RawWindowHandle};
        use windows::Win32::UI::WindowsAndMessaging::{SetWindowPos, SWP_NOACTIVATE, SWP_NOZORDER};
        let raw = window.window_handle().map_err(|e| e.to_string())?;
        let hwnd = match raw.as_raw() {
            RawWindowHandle::Win32(h) => HWND(h.hwnd.get() as _),
            _ => return Err("Not a Win32 window".to_string()),
        };
        unsafe {
            SetWindowPos(
                hwnd,
                None,
                x,
                y,
                width,
                height,
                SWP_NOZORDER | SWP_NOACTIVATE,
            )
            .map_err(|e| e.to_string())?;
        }
        Ok(())
    }
    #[cfg(not(target_os = "windows"))]
    {
        // Fallback for non-Windows: sequential calls
        use tauri::LogicalSize;
        let _ = window.set_size(LogicalSize::new(width as f64, height as f64));
        let _ = window.set_position(tauri::LogicalPosition::new(x as f64, y as f64));
        Ok(())
    }
}

#[tauri::command]
pub fn set_current_window_position(window: WebviewWindow, x: f64, y: f64) -> Result<(), String> {
    window
        .set_position(tauri::LogicalPosition::new(x, y))
        .map_err(|error| error.to_string())
}

#[tauri::command]
pub fn save_floating_ui_position(
    window: WebviewWindow,
    state: State<ConfigState>,
    x: f64,
    y: f64,
) -> Result<(), String> {
    let next_config = {
        let mut config = state.0.lock().unwrap();
        config.ui_options.floating_ui_position = Some(crate::FloatingUiPosition { x, y });
        config.clone()
    };

    let exe_path = env::current_exe()
        .map_err(|error| format!("Failed to resolve launcher executable path: {error}"))?;
    let exe_dir = exe_path
        .parent()
        .ok_or_else(|| "Failed to resolve launcher executable directory".to_string())?;
    let config_path = crate::launcher_config_path(exe_dir);
    let config_text = serde_json::to_string(&next_config)
        .map_err(|error| format!("Failed to serialize launcher config: {error}"))?;

    std::fs::write(&config_path, config_text).map_err(|error| {
        format!(
            "Failed to write launcher config '{}': {error}",
            config_path.display()
        )
    })?;

    let _ = window
        .app_handle()
        .emit("floating-ui-position-saved", json!({ "x": x, "y": y }));
    let _ = window.hide();
    let _ = window.destroy();
    Ok(())
}

#[tauri::command]
pub fn reset_floating_ui_position(app: AppHandle, state: State<ConfigState>) -> Result<(), String> {
    let next_config = {
        let mut config = state.0.lock().unwrap();
        config.ui_options.floating_ui_position = None;
        config.clone()
    };

    let exe_path = env::current_exe()
        .map_err(|error| format!("Failed to resolve launcher executable path: {error}"))?;
    let exe_dir = exe_path
        .parent()
        .ok_or_else(|| "Failed to resolve launcher executable directory".to_string())?;
    let config_path = crate::launcher_config_path(exe_dir);
    let config_text = serde_json::to_string(&next_config)
        .map_err(|error| format!("Failed to serialize launcher config: {error}"))?;

    std::fs::write(&config_path, config_text).map_err(|error| {
        format!(
            "Failed to write launcher config '{}': {error}",
            config_path.display()
        )
    })?;

    // Move an already-open overlay immediately. Future openings use the same
    // fallback because the saved position has been removed above.
    if let Some(window) = app.get_webview_window("floatingui") {
        if let Some((x, y)) = compute_floating_ui_position(&app, 520.0, 256.0) {
            window
                .set_position(tauri::LogicalPosition::new(x, y))
                .map_err(|error| error.to_string())?;
        }
    }

    Ok(())
}

#[cfg(target_os = "windows")]
fn notification_shortcut_path() -> Result<PathBuf, String> {
    let start_menu_root = dirs::data_dir()
        .ok_or_else(|| "Failed to resolve the user's AppData directory".to_string())?;

    Ok(start_menu_root
        .join("Microsoft")
        .join("Windows")
        .join("Start Menu")
        .join("Programs")
        .join("Blackthorn Launcher.lnk"))
}

#[cfg(target_os = "windows")]
fn create_notification_shortcut(shortcut_path: &Path, exe_path: &Path) -> Result<(), String> {
    if let Some(parent) = shortcut_path.parent() {
        std::fs::create_dir_all(parent)
            .map_err(|error| format!("Failed to create Start Menu shortcut directory: {error}"))?;
    }

    let mut shortcut = ShellLink::new(exe_path)
        .map_err(|error| format!("Failed to create launcher shortcut metadata: {error}"))?;
    shortcut.set_name(Some("Blackthorn Launcher".to_string()));
    shortcut.set_working_dir(Some(
        exe_path
            .parent()
            .unwrap_or_else(|| Path::new("."))
            .display()
            .to_string(),
    ));
    shortcut.set_icon_location(Some(exe_path.display().to_string()));
    shortcut
        .create_lnk(shortcut_path)
        .map_err(|error| format!("Failed to create Start Menu shortcut: {error}"))?;

    Ok(())
}

#[cfg(target_os = "windows")]
fn set_shortcut_app_id(shortcut_path: &Path, app_id: &str) -> Result<(), String> {
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED)
            .ok()
            .map_err(|error| format!("Failed to initialize COM for toast registration: {error}"))?;

        let result = (|| -> Result<(), String> {
            let shortcut_hstring =
                HSTRING::from(shortcut_path.as_os_str().to_string_lossy().as_ref());
            let property_store: IPropertyStore =
                SHGetPropertyStoreFromParsingName::<_, _, IPropertyStore>(
                    PCWSTR::from_raw(shortcut_hstring.as_ptr()),
                    None,
                    GETPROPERTYSTOREFLAGS(GPS_READWRITE.0),
                )
                .map_err(|error| format!("Failed to open launcher shortcut properties: {error}"))?;

            let app_id_bstr = BSTR::from(app_id);
            let mut app_id_variant = PROPVARIANT {
                Anonymous: PROPVARIANT_0 {
                    Anonymous: core::mem::ManuallyDrop::new(PROPVARIANT_0_0 {
                        vt: VT_BSTR,
                        wReserved1: 0,
                        wReserved2: 0,
                        wReserved3: 0,
                        Anonymous: PROPVARIANT_0_0_0 {
                            bstrVal: core::mem::ManuallyDrop::new(app_id_bstr),
                        },
                    }),
                },
            };

            let set_result = property_store
                .SetValue(&PKEY_APP_USER_MODEL_ID, &app_id_variant)
                .map_err(|error| format!("Failed to set launcher AppUserModelID: {error}"));
            let _ = unsafe { PropVariantClear(&mut app_id_variant) };
            set_result?;

            property_store.Commit().map_err(|error| {
                format!("Failed to commit launcher shortcut properties: {error}")
            })?;

            Ok(())
        })();

        CoUninitialize();
        result
    }
}

#[cfg(target_os = "windows")]
fn ensure_windows_toast_protocol_registration(exe_path: &Path) -> Result<(), String> {
    let hkcu = RegKey::predef(HKEY_CURRENT_USER);
    let (classes_key, _) = hkcu
        .create_subkey("Software\\Classes\\blackthorn-launcher")
        .map_err(|error| format!("Failed to create protocol registry key: {error}"))?;
    classes_key
        .set_value("", &"URL:Blackthorn Launcher Protocol")
        .map_err(|error| format!("Failed to set protocol description: {error}"))?;
    classes_key
        .set_value("URL Protocol", &"")
        .map_err(|error| format!("Failed to mark protocol registry key: {error}"))?;

    let (icon_key, _) = classes_key
        .create_subkey("DefaultIcon")
        .map_err(|error| format!("Failed to create protocol icon key: {error}"))?;
    icon_key
        .set_value("", &format!("{},0", exe_path.display()))
        .map_err(|error| format!("Failed to set protocol icon: {error}"))?;

    let (command_key, _) = classes_key
        .create_subkey("shell\\open\\command")
        .map_err(|error| format!("Failed to create protocol command key: {error}"))?;
    command_key
        .set_value("", &format!("\"{}\" \"%1\"", exe_path.display()))
        .map_err(|error| format!("Failed to set protocol command: {error}"))?;

    Ok(())
}

#[cfg(target_os = "windows")]
fn ensure_windows_notification_registration() -> Result<(), String> {
    let exe_path = env::current_exe()
        .map_err(|error| format!("Failed to resolve launcher executable: {error}"))?;
    let shortcut_path = notification_shortcut_path()?;

    let needs_shortcut = !shortcut_path.exists();
    if needs_shortcut {
        create_notification_shortcut(&shortcut_path, &exe_path)?;
    }

    set_shortcut_app_id(&shortcut_path, crate::WINDOWS_TOAST_APP_ID)?;
    ensure_windows_toast_protocol_registration(&exe_path)?;
    Ok(())
}

#[tauri::command]
pub fn show_queue_ready_notification() -> Result<(), String> {
    #[cfg(target_os = "windows")]
    {
        ensure_windows_notification_registration()?;
        let title = "Enter the Realm";
        let line1 = "Your queue is ready.";
        let line2 = "Blackthorn is waiting for you.";
        let action_label = "Enter the Realm";
        let action_args = crate::WINDOWS_TOAST_ENTER_REALM_URI;
        let toast_xml = format!(
            r#"<toast duration="long" scenario="reminder">
                <visual>
                    <binding template="ToastGeneric">
                        <text>{}</text>
                        <text>{}</text>
                        <text>{}</text>
                    </binding>
                </visual>
                <actions>
                    <action content="{}" activationType="protocol" arguments="{}" />
                </actions>
                <audio src="ms-winsoundevent:Notification.Reminder" />
            </toast>"#,
            escape_toast_xml(title),
            escape_toast_xml(line1),
            escape_toast_xml(line2),
            escape_toast_xml(action_label),
            escape_toast_xml(action_args),
        );

        let document = XmlDocument::new()
            .map_err(|error| format!("Failed to create Windows toast XML document: {error}"))?;
        document
            .LoadXml(&HSTRING::from(toast_xml))
            .map_err(|error| format!("Failed to load Windows toast XML: {error}"))?;

        let notification = ToastNotification::CreateToastNotification(&document)
            .map_err(|error| format!("Failed to create Windows toast notification: {error}"))?;
        let notifier = ToastNotificationManager::CreateToastNotifierWithId(&HSTRING::from(
            crate::WINDOWS_TOAST_APP_ID,
        ))
        .map_err(|error| format!("Failed to create Windows toast notifier: {error}"))?;
        notifier
            .Show(&notification)
            .map_err(|error| format!("Failed to show Windows toast notification: {error}"))?;

        return Ok(());
    }

    #[cfg(not(target_os = "windows"))]
    {
        Ok(())
    }
}

#[tauri::command]
pub fn focus_launcher_window(app: AppHandle) -> Result<(), String> {
    let launcher = app
        .get_webview_window(LAUNCHER_WINDOW_NAME)
        .ok_or_else(|| "No launcher window found".to_string())?;

    let _ = launcher.show();
    let _ = launcher.unminimize();
    let _ = launcher.set_focus();

    #[cfg(target_os = "windows")]
    {
        let raw = launcher.window_handle().map_err(|e| e.to_string())?;
        let hwnd = match raw.as_raw() {
            RawWindowHandle::Win32(h) => HWND(h.hwnd.get() as _),
            _ => return Err("Not a Win32 window".to_string()),
        };

        unsafe {
            if IsIconic(hwnd).as_bool() {
                let _ = ShowWindow(hwnd, SW_RESTORE);
            } else {
                let _ = ShowWindow(hwnd, SW_SHOW);
            }

            let foreground = GetForegroundWindow();
            let current_thread_id = GetCurrentThreadId();
            let foreground_thread_id = if foreground.0.is_null() {
                0
            } else {
                GetWindowThreadProcessId(foreground, None)
            };

            if foreground_thread_id != 0 && foreground_thread_id != current_thread_id {
                let _ = AttachThreadInput(foreground_thread_id, current_thread_id, true);
            }

            let _ = BringWindowToTop(hwnd);
            let focused = SetForegroundWindow(hwnd).as_bool();

            if foreground_thread_id != 0 && foreground_thread_id != current_thread_id {
                let _ = AttachThreadInput(foreground_thread_id, current_thread_id, false);
            }

            if !focused {
                log::warn!("[Queue] native launcher foreground request was rejected");
            }
        }
    }

    Ok(())
}

#[tauri::command]
pub(crate) async fn check_live_client(app: tauri::AppHandle) -> Result<LiveClientStatus, String> {
    let config_state = app.state::<ConfigState>();
    let game_path = PathBuf::from(get_config(config_state).game_path);
    if game_path.as_os_str().is_empty() {
        return Err("Game directory is not configured.".to_string());
    }

    match check_live_client_status(&game_path).await {
        Ok(status) => Ok(status),
        Err(error) => {
            log_update_failure("Verify", "preflight", &error);
            Err("Client verification failed.".to_string())
        }
    }
}

fn update_log_timestamp() -> String {
    chrono::Local::now()
        .format("%Y-%m-%d %H:%M:%S %:z")
        .to_string()
}

fn log_update_started(operation: &str) -> Instant {
    let started_at = Instant::now();
    log::info!("Starting {} at {}", operation, update_log_timestamp());
    started_at
}

fn log_update_finished(operation: &str, started_at: Instant) {
    log::info!(
        "Successfully finishing {} at {}, took {:.2}s",
        operation,
        update_log_timestamp(),
        started_at.elapsed().as_secs_f64()
    );
}

fn log_update_failure(operation: &str, phase: &str, error: &AnyhowError) {
    let message = error.to_string().to_ascii_lowercase();
    let code = if message.contains("delete manifest") {
        "delete_manifest"
    } else if message.contains("sha-256")
        || message.contains("signature")
        || message.contains("hash mismatch")
    {
        "file_verification"
    } else if message.contains("manifest")
        && (message.contains("http")
            || message.contains("status")
            || message.contains("fetch")
            || message.contains("returned"))
    {
        "manifest_fetch"
    } else if message.contains("manifest") || message.contains("xml") || message.contains("json") {
        "manifest_validation"
    } else if message.contains("quic")
        || message.contains("connection")
        || message.contains("timed out")
        || message.contains("server rejected")
    {
        "network_transport"
    } else if message.contains("download") || message.contains("sync failed") {
        "file_download"
    } else if message.contains("permission denied")
        || message.contains("no such file")
        || message.contains("failed to create")
        || message.contains("failed to write")
    {
        "filesystem"
    } else if message.contains("custom ui") {
        "custom_ui"
    } else {
        "unknown"
    };

    log::error!(
        "Client update failed: operation={} phase={} code={}",
        operation,
        phase,
        code
    );
}

#[tauri::command]
pub(crate) async fn install_game(
    app: tauri::AppHandle,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<(), String> {
    if client_patching_disabled() {
        return Ok(());
    }

    let game_path = PathBuf::from(get_config(app.state::<ConfigState>()).game_path);
    if create_dir_all(&game_path).is_err() {
        log::error!("Client update failed: operation=Install phase=prepare code=filesystem");
        return Err("Game installation failed.".to_string());
    }
    let started_at = log_update_started("Install");
    if let Err(error) = start_game_install(&game_path, on_event).await {
        log_update_failure("Install", "download", &error);
        return Err("Game installation failed.".to_string());
    }
    if let Err(error) = patch_custom_ui_regions(&game_path) {
        log_update_failure("Install", "custom_ui", &error);
        return Err("Game installation failed.".to_string());
    }
    log_update_finished("Install", started_at);
    Ok(())
}

#[tauri::command]
pub(crate) async fn client_update(
    app: tauri::AppHandle,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<(), String> {
    if client_patching_disabled() {
        return Ok(());
    }

    let config_state = app.state::<ConfigState>();
    let game_path = PathBuf::from(get_config(config_state.clone()).game_path);
    if create_dir_all(&game_path).is_err() {
        log::error!("Client update failed: operation=Patch phase=prepare code=filesystem");
        return Err("Client patching failed.".to_string());
    }
    let patch_started_at = Arc::new(Mutex::new(None::<Instant>));
    let patch_start_hook = {
        let patch_started_at = Arc::clone(&patch_started_at);
        Arc::new(move || {
            let mut started_at = patch_started_at
                .lock()
                .unwrap_or_else(|poisoned| poisoned.into_inner());
            if started_at.is_none() {
                *started_at = Some(log_update_started("Patch"));
            }
        })
    };
    if let Err(error) =
        start_combined_client_update(config_state.clone(), on_event, Some(patch_start_hook)).await
    {
        log_update_failure("Patch", "download", &error);
        return Err("Client patching failed.".to_string());
    }
    if let Err(error) = patch_custom_ui_regions(&game_path) {
        log_update_failure("Patch", "custom_ui", &error);
        return Err("Client patching failed.".to_string());
    }
    if let Some(started_at) = patch_started_at
        .lock()
        .unwrap_or_else(|poisoned| poisoned.into_inner())
        .take()
    {
        log_update_finished("Patch", started_at);
    }
    Ok(())
}

// ---------------------------------------------------------------------------
// Character UI INI backup / restore
//
// The DAoC client stores each character's UI layout (quickbars, window
// positions, chat colours, etc.) as INI files in the Blackthorn profile
// directory. These commands snapshot every INI in that folder into a
// timestamped subfolder and restore a chosen snapshot, so an accidental UI
// reset or a bad layout change can be undone.
// ---------------------------------------------------------------------------

const UI_BACKUP_DIR_NAME: &str = "BT-Backups";

/// `%APPDATA%\Electronic Arts\Dark Age of Camelot\Blackthorn` — the folder the
/// client writes per-character `.ini` layout files into.
fn blackthorn_ini_dir() -> Result<PathBuf, String> {
    let appdata = std::env::var("APPDATA")
        .map_err(|_| "Failed to read APPDATA environment variable".to_string())?;
    Ok(PathBuf::from(appdata)
        .join("Electronic Arts")
        .join("Dark Age of Camelot")
        .join("Blackthorn"))
}

/// Collects the `.ini` files directly inside `dir` (non-recursive, so the
/// `BT-Backups` subfolder is skipped).
fn list_root_ini_files(dir: &Path) -> Vec<PathBuf> {
    let mut files = Vec::new();
    if let Ok(entries) = std::fs::read_dir(dir) {
        for entry in entries.flatten() {
            let path = entry.path();
            let is_ini = path
                .extension()
                .and_then(|e| e.to_str())
                .map(|e| e.eq_ignore_ascii_case("ini"))
                .unwrap_or(false);
            if path.is_file() && is_ini {
                files.push(path);
            }
        }
    }
    files.sort();
    files
}

fn ini_file_entry(path: &Path) -> serde_json::Value {
    let name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or_default()
        .to_string();
    let size = std::fs::metadata(path).map(|m| m.len()).unwrap_or(0);
    json!({ "name": name, "sizeBytes": size })
}

/// Returns the Blackthorn folder path, the character INI files currently in it,
/// and the list of existing backups (newest first).
#[tauri::command]
pub fn list_ui_ini_backups() -> Result<serde_json::Value, String> {
    let dir = blackthorn_ini_dir()?;
    let exists = dir.exists();

    let ini_files: Vec<serde_json::Value> = if exists {
        list_root_ini_files(&dir)
            .iter()
            .map(|p| ini_file_entry(p))
            .collect()
    } else {
        Vec::new()
    };

    let backups_dir = dir.join(UI_BACKUP_DIR_NAME);
    let mut backups: Vec<serde_json::Value> = Vec::new();
    if let Ok(entries) = std::fs::read_dir(&backups_dir) {
        for entry in entries.flatten() {
            let path = entry.path();
            if !path.is_dir() {
                continue;
            }
            let name = match path.file_name().and_then(|n| n.to_str()) {
                Some(n) => n.to_string(),
                None => continue,
            };
            let file_count = list_root_ini_files(&path).len();
            let created_ms = std::fs::metadata(&path)
                .and_then(|m| m.created().or_else(|_| m.modified()))
                .ok()
                .and_then(|t| t.duration_since(SystemTime::UNIX_EPOCH).ok())
                .map(|d| d.as_millis() as u64)
                .unwrap_or(0);
            backups.push(json!({
                "name": name,
                "fileCount": file_count,
                "createdAtMs": created_ms,
            }));
        }
    }
    // Folder names are sortable timestamps, so lexical-descending == newest first.
    backups.sort_by(|a, b| {
        b["name"]
            .as_str()
            .unwrap_or_default()
            .cmp(a["name"].as_str().unwrap_or_default())
    });

    Ok(json!({
        "dir": dir.to_string_lossy().to_string(),
        "exists": exists,
        "iniFiles": ini_files,
        "backups": backups,
    }))
}

/// Copies every `.ini` in the Blackthorn folder into a fresh timestamped
/// `BT-Backups\<timestamp>` subfolder.
#[tauri::command]
pub fn create_ui_ini_backup() -> Result<serde_json::Value, String> {
    let dir = blackthorn_ini_dir()?;
    if !dir.exists() {
        return Err(format!("Blackthorn UI folder not found: {}", dir.display()));
    }

    let files = list_root_ini_files(&dir);
    if files.is_empty() {
        return Err("No character INI files found to back up.".to_string());
    }

    let stamp = chrono::Local::now().format("%Y-%m-%d_%H-%M-%S").to_string();
    let backup_dir = dir.join(UI_BACKUP_DIR_NAME).join(&stamp);
    std::fs::create_dir_all(&backup_dir).map_err(|e| {
        format!(
            "Failed to create backup folder {}: {}",
            backup_dir.display(),
            e
        )
    })?;

    let mut copied = 0u32;
    for file in &files {
        let Some(file_name) = file.file_name() else {
            continue;
        };
        let dest = backup_dir.join(file_name);
        std::fs::copy(file, &dest)
            .map_err(|e| format!("Failed to copy {} to backup: {}", file.display(), e))?;
        copied += 1;
    }

    log::info!(
        "[UIBackup] Created backup {} with {} files",
        backup_dir.display(),
        copied
    );

    Ok(json!({
        "name": stamp,
        "fileCount": copied,
        "dir": backup_dir.to_string_lossy().to_string(),
    }))
}

/// Restores a previously created backup by copying its `.ini` files back into
/// the Blackthorn folder, overwriting the current layout.
#[tauri::command]
pub fn restore_ui_ini_backup(backup_name: String) -> Result<serde_json::Value, String> {
    // A backup name is a single folder name; reject anything that could escape
    // the backups directory.
    if backup_name.is_empty()
        || backup_name.contains('/')
        || backup_name.contains('\\')
        || backup_name.contains("..")
    {
        return Err("Invalid backup name.".to_string());
    }

    let dir = blackthorn_ini_dir()?;
    let backup_dir = dir.join(UI_BACKUP_DIR_NAME).join(&backup_name);
    if !backup_dir.is_dir() {
        return Err(format!("Backup not found: {}", backup_name));
    }

    let files = list_root_ini_files(&backup_dir);
    if files.is_empty() {
        return Err("Backup contains no INI files.".to_string());
    }

    let mut restored = 0u32;
    for file in &files {
        let Some(file_name) = file.file_name() else {
            continue;
        };
        let dest = dir.join(file_name);
        std::fs::copy(file, &dest)
            .map_err(|e| format!("Failed to restore {}: {}", file.display(), e))?;
        restored += 1;
    }

    log::info!(
        "[UIBackup] Restored backup {} ({} files) into {}",
        backup_name,
        restored,
        dir.display()
    );

    Ok(json!({
        "name": backup_name,
        "fileCount": restored,
    }))
}
