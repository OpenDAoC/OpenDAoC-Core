// Prevents additional console window on Windows in release, DO NOT REMOVE!!
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
mod commands;
mod constants;
mod discord_rpc;
mod hash;
mod tray;
mod updater;
mod zone_bounds;

#[cfg(windows)]
mod win_help;

#[cfg(target_os = "linux")]
mod nix_help;

use clap::{self, Parser};
use log::LevelFilter;
use serde::{Deserialize, Serialize};
use std::{
    collections::HashMap,
    env, fs,
    io::{self, Read},
    path::{Path, PathBuf},
    ptr::null,
    str::FromStr,
    sync::{
        atomic::{AtomicBool, AtomicI32, AtomicU32, AtomicU64, Ordering},
        Mutex, OnceLock,
    },
    thread,
};
use tauri::{menu::Menu, AppHandle, Emitter, Manager, State, Wry};
use tauri_plugin_window_state::{AppHandleExt, StateFlags};
use tray::Tray;

#[cfg(windows)]
use windows::Win32::UI::Shell::SetCurrentProcessExplicitAppUserModelID;

use error_chain::error_chain;

#[cfg(windows)]
use inputbot::BlockInput;
use inputbot::KeybdKey;
use inputbot::KeybdKey::*;

//use crate::windows_api::WindowsApi;

pub struct TrayMenu(Mutex<Menu<Wry>>);
pub struct CurrentWindow(AtomicI32);
pub struct KeybindThread(AtomicBool);
pub struct ChatBoxUsed {
    active: AtomicBool,
    generation: AtomicU64,
}

pub struct ActiveBTUIWindows(Mutex<Vec<String>>);

pub struct DAOCProcessId(AtomicU32);

pub struct MouseEnabled(AtomicBool);

pub struct ConfigState(Mutex<Config>);

pub struct ZoneBoundsState(Mutex<zone_bounds::ZoneBoundsCache>);

pub struct RuntimeHotkeys(Mutex<HashMap<String, String>>);

pub struct ChatLogWatchActive(AtomicBool);

use crate::constants::{
    BUG_WINDOW_NAME, CRAFTING_WINDOW_NAME, ENHANCE_WINDOW_NAME, HIDE_ALL_NAME,
    INVENTORY_WINDOW_NAME, JOURNAL_WINDOW_NAME, LAUNCHER_WINDOW_NAME, MAP_WINDOW_NAME,
    MARKET_WINDOW_NAME,
};
use crate::{commands::*, tray::hide_show};

static APP_HANDLE: OnceLock<AppHandle> = OnceLock::new();
static BUNDLED_REGIONS_DAT: &[u8] = include_bytes!("../../src/data/regions.dat");

error_chain! {
     foreign_links {
         Io(std::io::Error);
         HttpRequest(reqwest::Error);
     }
}

type WebSocketStream =
    tokio_tungstenite::WebSocketStream<tokio_tungstenite::MaybeTlsStream<tokio::net::TcpStream>>;

#[cfg(windows)]
const LAUNCHER_UPDATER_URL: &str = "http://patch.blackthorn-daoc.com/BTLauncherUpdater.exe";

#[cfg(windows)]
pub(crate) const WINDOWS_TOAST_APP_ID: &str = "com.blackthorn.launcher";

#[cfg(windows)]
pub(crate) const WINDOWS_TOAST_ENTER_REALM_ARG: &str = "--toast-enter-realm";

#[cfg(windows)]
pub(crate) const WINDOWS_TOAST_ENTER_REALM_URI: &str = "blackthorn-launcher://enter-realm";

#[cfg(windows)]
fn init_windows_app_id() {
    let _ = unsafe {
        SetCurrentProcessExplicitAppUserModelID(&windows::core::HSTRING::from(WINDOWS_TOAST_APP_ID))
    };
}

#[cfg(windows)]
fn has_toast_enter_realm_arg(args: &[String]) -> bool {
    args.iter().any(|arg| {
        arg.eq_ignore_ascii_case(WINDOWS_TOAST_ENTER_REALM_ARG)
            || arg.eq_ignore_ascii_case(WINDOWS_TOAST_ENTER_REALM_URI)
            || arg
                .to_ascii_lowercase()
                .starts_with("blackthorn-launcher://enter-realm")
    })
}

#[cfg(not(windows))]
fn has_toast_enter_realm_arg(_args: &[String]) -> bool {
    false
}

#[cfg(not(windows))]
fn init_windows_app_id() {}

pub(crate) fn launcher_working_directory() -> io::Result<PathBuf> {
    if let Ok(path) = env::current_dir() {
        return Ok(path);
    }

    let exe_path = env::current_exe()?;
    exe_path.parent().map(Path::to_path_buf).ok_or_else(|| {
        io::Error::new(
            io::ErrorKind::NotFound,
            "failed to resolve launcher working directory",
        )
    })
}

#[cfg(target_os = "linux")]
fn linux_launcher_config_directory() -> io::Result<PathBuf> {
    if let Some(config_home) = env::var_os("XDG_CONFIG_HOME") {
        return Ok(PathBuf::from(config_home).join("com.blackthorn"));
    }

    if let Some(home) = env::var_os("HOME") {
        return Ok(PathBuf::from(home).join(".config").join("com.blackthorn"));
    }

    Err(io::Error::new(
        io::ErrorKind::NotFound,
        "HOME is not set; cannot resolve Linux launcher config directory",
    ))
}

#[cfg(target_os = "linux")]
fn linux_launcher_state_directory() -> io::Result<PathBuf> {
    if let Some(state_home) = env::var_os("XDG_STATE_HOME") {
        return Ok(PathBuf::from(state_home).join("com.blackthorn"));
    }

    if let Some(home) = env::var_os("HOME") {
        return Ok(PathBuf::from(home)
            .join(".local")
            .join("state")
            .join("com.blackthorn"));
    }

    Err(io::Error::new(
        io::ErrorKind::NotFound,
        "HOME is not set; cannot resolve Linux launcher state directory",
    ))
}

#[cfg(target_os = "linux")]
pub(crate) fn launcher_config_path(exe_dir: &Path) -> PathBuf {
    let user_config_path = linux_launcher_config_directory()
        .map(|dir| dir.join("config.json"))
        .ok();

    if let Some(path) = user_config_path {
        if path.exists() {
            return path;
        }
    }

    let portable_path = exe_dir.join("config.json");
    if portable_path.exists() {
        return portable_path;
    }

    linux_launcher_config_directory()
        .map(|dir| dir.join("config.json"))
        .unwrap_or(portable_path)
}

#[cfg(not(target_os = "linux"))]
pub(crate) fn launcher_config_path(exe_dir: &Path) -> PathBuf {
    exe_dir.join("config.json")
}

#[cfg(target_os = "linux")]
fn launcher_log_directory(exe_dir: &Path) -> PathBuf {
    linux_launcher_state_directory()
        .map(|dir| dir.join("logs"))
        .unwrap_or_else(|_| exe_dir.join("logs"))
}

#[cfg(not(target_os = "linux"))]
fn launcher_log_directory(exe_dir: &Path) -> PathBuf {
    exe_dir.join("logs")
}

#[cfg(windows)]
fn ensure_launcher_updater_exists() {
    let launcher_dir = match launcher_working_directory() {
        Ok(path) => path,
        Err(err) => {
            eprintln!("[Setup] Failed to resolve launcher directory: {err}");
            return;
        }
    };

    let updater_path = launcher_dir.join("BTLauncherUpdater.exe");
    if updater_path.exists() {
        return;
    }

    println!(
        "[Setup] BTLauncherUpdater.exe is missing, downloading from {}",
        LAUNCHER_UPDATER_URL
    );

    let response = match reqwest::blocking::get(LAUNCHER_UPDATER_URL)
        .and_then(|response| response.error_for_status())
    {
        Ok(response) => response,
        Err(err) => {
            eprintln!("[Setup] Failed to download BTLauncherUpdater.exe: {err}");
            return;
        }
    };

    let bytes = match response.bytes() {
        Ok(bytes) => bytes,
        Err(err) => {
            eprintln!("[Setup] Failed to read BTLauncherUpdater.exe download: {err}");
            return;
        }
    };

    let temp_path = launcher_dir.join("BTLauncherUpdater.exe.download");
    if let Err(err) = fs::write(&temp_path, bytes.as_ref()) {
        eprintln!("[Setup] Failed to write BTLauncherUpdater.exe: {err}");
        return;
    }

    if let Err(err) = fs::rename(&temp_path, &updater_path) {
        let _ = fs::remove_file(&temp_path);
        eprintln!("[Setup] Failed to finalize BTLauncherUpdater.exe: {err}");
        return;
    }

    println!(
        "[Setup] Downloaded BTLauncherUpdater.exe to {}",
        updater_path.display()
    );
}

struct AppState {
    count: Mutex<i32>,
    token: Mutex<String>,
    bt_window_has_focus: Mutex<bool>,
    daoc_window_has_focus: Mutex<bool>,
}

// the payload type must implement `Serialize` and `Clone`.
#[derive(Clone, serde::Serialize)]
struct DownloadProgress {
    current_file: String,
}
struct WinThemeAttribute {
    flag: u32,
    mask: u32,
}

/// Every key of config.json the launcher itself has no field for. Most of the
/// file belongs to the frontend — effect window layouts, menu layout, auto-open
/// toggles — and the native side rewrites the whole file when it saves, so
/// anything not carried here would be dropped from the player's config.
type ExtraConfigFields = serde_json::Map<String, serde_json::Value>;

// Config options saved in launcher directory
#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct DevOptions {
    log_level: String,
    local_server: bool,
    #[serde(flatten)]
    extra: ExtraConfigFields,
}

#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct LoginOptions {
    token: Option<String>,
    auto_login: bool,
    character: Option<String>,
    realm: Option<i8>,
    #[serde(flatten)]
    extra: ExtraConfigFields,
}

#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct UiOptions {
    #[serde(default)]
    keep_btui_visible_on_blur: bool,
    #[serde(default = "default_btui_window_mode")]
    btui_window_mode: String,
    #[serde(default = "default_linux_game_launch_mode")]
    linux_game_launch_mode: String,
    #[serde(default)]
    linux_game_custom_command: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    floating_ui_position: Option<FloatingUiPosition>,
    #[serde(default)]
    nameplate_distance_patch: NameplateDistancePatchOptions,
    #[serde(flatten)]
    extra: ExtraConfigFields,
}

impl Default for UiOptions {
    fn default() -> Self {
        Self {
            keep_btui_visible_on_blur: false,
            btui_window_mode: default_btui_window_mode(),
            linux_game_launch_mode: default_linux_game_launch_mode(),
            linux_game_custom_command: String::new(),
            floating_ui_position: None,
            nameplate_distance_patch: NameplateDistancePatchOptions::default(),
            extra: ExtraConfigFields::new(),
        }
    }
}

#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct FloatingUiPosition {
    x: f64,
    y: f64,
}

#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct NameplateDistancePatchOptions {
    #[serde(default)]
    enabled: bool,
    #[serde(default = "default_nameplate_player_range")]
    player_range: f32,
    #[serde(default = "default_nameplate_monster_range")]
    monster_range: f32,
}

impl Default for NameplateDistancePatchOptions {
    fn default() -> Self {
        Self {
            enabled: true,
            player_range: default_nameplate_player_range(),
            monster_range: default_nameplate_monster_range(),
        }
    }
}

fn default_btui_window_mode() -> String {
    "companion".to_string()
}

fn default_linux_game_launch_mode() -> String {
    "manual".to_string()
}

fn default_nameplate_player_range() -> f32 {
    1200.0
}

fn default_nameplate_monster_range() -> f32 {
    1200.0
}

#[derive(Serialize, Deserialize, Clone, Debug)]
#[serde(rename_all = "camelCase")]
struct Config {
    game_path: String,
    dev_options: DevOptions,
    #[serde(default)]
    key_bindings: HashMap<String, String>,
    login_options: LoginOptions,
    #[serde(default)]
    ui_options: UiOptions,
    #[serde(flatten)]
    extra: ExtraConfigFields,
}

#[cfg(test)]
mod config_tests {
    use super::Config;

    // The launcher rewrites the whole file whenever it saves one of its own
    // settings, so anything only the frontend understands has to survive the
    // trip through this struct.
    #[test]
    fn round_trip_keeps_frontend_only_settings() {
        let original = serde_json::json!({
            "gamePath": "C:/Games/Blackthorn",
            "lastPatchVersion": "1.2.3",
            "devOptions": { "logLevel": "INFO", "localServer": false, "skipClientPatcher": true },
            "loginOptions": { "autoLogin": true },
            "keyBindings": { "toggleMenu": "F1" },
            "uiOptions": {
                "keepBtuiVisibleOnBlur": true,
                "statusEffectWindows": {
                    "positive": { "orientation": "vertical", "maxColumns": 4, "scale": 1.25 }
                },
                "btuiAutoOpenWindows": { "positiveeffects": true },
                "btuiMenuScale": 1.5,
                "hideGameClientEffectIcons": true
            }
        });

        let config: Config = serde_json::from_value(original.clone()).unwrap();
        let round_tripped = serde_json::to_value(&config).unwrap();

        assert_eq!(
            round_tripped["uiOptions"]["statusEffectWindows"],
            original["uiOptions"]["statusEffectWindows"]
        );
        assert_eq!(
            round_tripped["uiOptions"]["btuiAutoOpenWindows"],
            original["uiOptions"]["btuiAutoOpenWindows"]
        );
        assert_eq!(round_tripped["uiOptions"]["btuiMenuScale"], 1.5);
        assert_eq!(
            round_tripped["uiOptions"]["hideGameClientEffectIcons"],
            true
        );
        assert_eq!(round_tripped["lastPatchVersion"], "1.2.3");
        assert_eq!(round_tripped["devOptions"]["skipClientPatcher"], true);
    }
}

// Learn more about Tauri commands at https://tauri.app/v1/guides/features/command

#[derive(serde::Serialize)]
struct Output {
    stdout: String,
    stderr: String,
    status: i32,
}

#[tauri::command]
fn set_runtime_hotkeys(bindings: HashMap<String, String>, state: State<RuntimeHotkeys>) {
    log::info!(
        "[Hotkeys] Updating runtime inputbot hotkeys: {:?}",
        bindings
    );
    let mut hotkeys = state.0.lock().unwrap();
    *hotkeys = bindings;
}

#[cfg(windows)]
fn current_runtime_binding(key: &str) -> String {
    let mut parts = Vec::new();
    if LControlKey.is_pressed() || RControlKey.is_pressed() {
        parts.push("Ctrl");
    }
    if LAltKey.is_pressed() || RAltKey.is_pressed() {
        parts.push("Alt");
    }
    if LShiftKey.is_pressed() || RShiftKey.is_pressed() {
        parts.push("Shift");
    }
    if LSuper.is_pressed() || RSuper.is_pressed() {
        parts.push("Meta");
    }
    parts.push(key);
    parts.join("+")
}

#[cfg(windows)]
fn emit_runtime_hotkey(app: &AppHandle, key: &str) -> bool {
    let binding = current_runtime_binding(key);
    let hotkeys = app.state::<RuntimeHotkeys>();
    let action_id = {
        let hotkeys = hotkeys.0.lock().unwrap();
        hotkeys.get(&binding).cloned()
    };

    if let Some(action_id) = action_id {
        let state = app.state::<ChatBoxUsed>();
        let app_state = app.state::<AppState>();
        let using_chat = get_chatbox_used(state.clone());
        let daoc_active = get_daoc_active(app_state.clone());
        let btui_active = get_btui_active(app_state.clone());
        let daoc_pid = get_daoc_pid(app.state::<DAOCProcessId>());
        let daoc_is_foreground = crate::win_help::window_listener::is_process_foreground(daoc_pid);
        log::info!(
            "[Hotkeys] inputbot binding={} key={} action={} using_chat={} daoc_active={} btui_active={} daoc_pid={} daoc_is_foreground={}",
            binding,
            key,
            action_id,
            using_chat,
            daoc_active,
            btui_active,
            daoc_pid,
            daoc_is_foreground
        );

        let chat_open = if daoc_is_foreground {
            match crate::win_help::game_state::read_chat_open(daoc_pid) {
                Ok(open) => open,
                Err(err) => {
                    log::warn!(
                        "[Hotkeys] failed to read DAoC chat-open flag; using guard fallback: {}",
                        err
                    );
                    using_chat
                }
            }
        } else {
            false
        };

        if chat_open && daoc_is_foreground {
            set_chatbox_used(state, true, app);
            return false;
        }

        if daoc_is_foreground {
            let _ = app.emit("bt-runtime-hotkey", action_id);
            return true;
        }
    }

    false
}

#[cfg(windows)]
fn bind_runtime_hotkey(app: AppHandle, key: &'static str, keybd_key: KeybdKey) {
    keybd_key.bind(move || {
        emit_runtime_hotkey(&app, key);
        thread::sleep(std::time::Duration::from_millis(80));
    });
}

#[cfg(windows)]
fn bind_chatbox_tracking(app: AppHandle) {
    let slash_app = app.clone();
    SlashKey.bind(move || {
        let daoc_pid = get_daoc_pid(slash_app.state::<DAOCProcessId>());
        let daoc_is_foreground = crate::win_help::window_listener::is_process_foreground(daoc_pid);
        if daoc_is_foreground {
            log::info!("[Hotkeys] Slash detected while DAoC focused; enabling chatbox guard");
            set_chatbox_used(slash_app.state::<ChatBoxUsed>(), true, &slash_app);
        }
        thread::sleep(std::time::Duration::from_millis(80));
    });

    let right_bracket_app = app.clone();
    RBracketKey.bind(move || {
        let daoc_pid = get_daoc_pid(right_bracket_app.state::<DAOCProcessId>());
        let daoc_is_foreground = crate::win_help::window_listener::is_process_foreground(daoc_pid);
        if daoc_is_foreground {
            log::info!("[Hotkeys] ] detected while DAoC focused; enabling chatbox guard");
            set_chatbox_used(
                right_bracket_app.state::<ChatBoxUsed>(),
                true,
                &right_bracket_app,
            );
        }
        thread::sleep(std::time::Duration::from_millis(80));
    });

    let enter_app = app.clone();
    EnterKey.bind(move || {
        let daoc_pid = get_daoc_pid(enter_app.state::<DAOCProcessId>());
        let daoc_is_foreground = crate::win_help::window_listener::is_process_foreground(daoc_pid);
        if daoc_is_foreground {
            let state = enter_app.state::<ChatBoxUsed>();
            let using_chat = get_chatbox_used(state.clone());
            log::info!(
                "[Hotkeys] Enter detected while DAoC focused; toggling chatbox guard from {}",
                using_chat
            );
            set_chatbox_used(state, !using_chat, &enter_app);
        }
        thread::sleep(std::time::Duration::from_millis(80));
    });

    let escape_app = app.clone();
    EscapeKey.bind(move || {
        let daoc_pid = get_daoc_pid(escape_app.state::<DAOCProcessId>());
        let daoc_is_foreground = crate::win_help::window_listener::is_process_foreground(daoc_pid);
        if daoc_is_foreground {
            let state = escape_app.state::<ChatBoxUsed>();
            let using_chat = get_chatbox_used(state.clone());
            if using_chat {
                log::info!("[Hotkeys] Escape detected while DAoC focused; clearing chatbox guard",);
                set_chatbox_used(state, false, &escape_app);
            }
        }
        thread::sleep(std::time::Duration::from_millis(80));
    });
}

#[cfg(windows)]
fn daoc_chat_input_is_active(app: &AppHandle) -> bool {
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    if pid == 0 || !crate::win_help::window_listener::is_process_foreground(pid) {
        return false;
    }

    // The client flag is the authoritative signal.  The launcher-side guard
    // remains a fallback for client states where the flag cannot be read.
    let chatbox_fallback = get_chatbox_used(app.state::<ChatBoxUsed>());
    match crate::win_help::game_state::read_chat_open(pid) {
        Ok(open) => open,
        Err(error) => {
            log::debug!(
                "[ClipboardPaste] Could not read DAoC chat-open flag; using launcher fallback: {}",
                error
            );
            chatbox_fallback
        }
    }
}

#[cfg(windows)]
fn read_clipboard_text() -> std::result::Result<String, String> {
    use windows::Win32::Foundation::{HANDLE, HGLOBAL};
    use windows::Win32::System::DataExchange::{CloseClipboard, GetClipboardData, OpenClipboard};
    use windows::Win32::System::Memory::{GlobalLock, GlobalSize, GlobalUnlock};

    const CF_TEXT: u32 = 1;
    const CF_UNICODETEXT: u32 = 13;
    const MAX_CLIPBOARD_BYTES: usize = 64 * 1024;

    unsafe fn read_unicode_handle(handle: HANDLE) -> std::result::Result<String, String> {
        let memory = HGLOBAL(handle.0);
        let byte_count = GlobalSize(memory).min(MAX_CLIPBOARD_BYTES);
        if byte_count < std::mem::size_of::<u16>() {
            return Ok(String::new());
        }

        let pointer = GlobalLock(memory);
        if pointer.is_null() {
            return Err("GlobalLock failed for CF_UNICODETEXT".to_string());
        }

        let units = byte_count / std::mem::size_of::<u16>();
        let text_units = std::slice::from_raw_parts(pointer as *const u16, units);
        let length = text_units
            .iter()
            .position(|unit| *unit == 0)
            .unwrap_or(units);
        let text = String::from_utf16_lossy(&text_units[..length]);
        let _ = GlobalUnlock(memory);
        Ok(text)
    }

    unsafe fn read_ansi_handle(handle: HANDLE) -> std::result::Result<String, String> {
        let memory = HGLOBAL(handle.0);
        let byte_count = GlobalSize(memory).min(MAX_CLIPBOARD_BYTES);
        if byte_count == 0 {
            return Ok(String::new());
        }

        let pointer = GlobalLock(memory);
        if pointer.is_null() {
            return Err("GlobalLock failed for CF_TEXT".to_string());
        }

        let bytes = std::slice::from_raw_parts(pointer as *const u8, byte_count);
        let length = bytes
            .iter()
            .position(|byte| *byte == 0)
            .unwrap_or(byte_count);
        let text = String::from_utf8_lossy(&bytes[..length]).into_owned();
        let _ = GlobalUnlock(memory);
        Ok(text)
    }

    unsafe {
        OpenClipboard(None).map_err(|error| format!("OpenClipboard failed: {}", error))?;

        let result = match GetClipboardData(CF_UNICODETEXT) {
            Ok(handle) => read_unicode_handle(handle),
            Err(unicode_error) => match GetClipboardData(CF_TEXT) {
                Ok(handle) => read_ansi_handle(handle),
                Err(ansi_error) => Err(format!(
                    "Clipboard has no text format (Unicode: {}; ANSI: {})",
                    unicode_error, ansi_error
                )),
            },
        };

        let close_result = CloseClipboard();
        if let Err(error) = close_result {
            return Err(format!("CloseClipboard failed: {}", error));
        }
        result
    }
}

#[cfg(windows)]
fn send_clipboard_text_to_game(text: &str) -> std::result::Result<(), String> {
    use windows::Win32::UI::Input::KeyboardAndMouse::{
        SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, KEYBDINPUT, KEYEVENTF_KEYUP, KEYEVENTF_UNICODE,
        VIRTUAL_KEY,
    };

    // DAoC's chat input is single-line. Do not let pasted line breaks submit
    // the current message or create multiple chat commands.
    let text = text
        .replace("\r\n", " ")
        .replace('\r', " ")
        .replace('\n', " ");
    if text.is_empty() {
        return Ok(());
    }

    let mut inputs = Vec::with_capacity(text.encode_utf16().count() * 2);
    for unit in text.encode_utf16() {
        inputs.push(INPUT {
            r#type: INPUT_KEYBOARD,
            Anonymous: INPUT_0 {
                ki: KEYBDINPUT {
                    wVk: VIRTUAL_KEY(0),
                    wScan: unit,
                    dwFlags: KEYEVENTF_UNICODE,
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        });
        inputs.push(INPUT {
            r#type: INPUT_KEYBOARD,
            Anonymous: INPUT_0 {
                ki: KEYBDINPUT {
                    wVk: VIRTUAL_KEY(0),
                    wScan: unit,
                    dwFlags: KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        });
    }

    let sent = unsafe { SendInput(&inputs, std::mem::size_of::<INPUT>() as i32) };
    if sent as usize != inputs.len() {
        return Err(format!(
            "SendInput sent {} of {} clipboard inputs",
            sent,
            inputs.len()
        ));
    }
    Ok(())
}

#[cfg(windows)]
fn bind_clipboard_paste(app: AppHandle) {
    let paste_key_down = std::sync::Arc::new(AtomicBool::new(false));
    let paste_key_down_for_press = paste_key_down.clone();
    let paste_key_down_for_release = paste_key_down.clone();

    VKey.blockable_bind(move || {
        // Leave ordinary V input completely untouched. Only intercept Ctrl+V
        // while the game owns focus and its chat input is open.
        if paste_key_down_for_press.load(Ordering::Acquire) {
            return BlockInput::Block;
        }
        if !(LControlKey.is_pressed() || RControlKey.is_pressed())
            || !daoc_chat_input_is_active(&app)
        {
            return BlockInput::DontBlock;
        }

        paste_key_down_for_press.store(true, Ordering::Release);
        let paste_app = app.clone();
        let paste_key_down = paste_key_down_for_press.clone();
        thread::spawn(move || {
            if daoc_chat_input_is_active(&paste_app) {
                match read_clipboard_text().and_then(|text| {
                    let length = text.chars().count();
                    send_clipboard_text_to_game(&text).map(|()| length)
                }) {
                    Ok(length) => log::info!(
                        "[ClipboardPaste] Pasted {} clipboard characters into DAoC chat",
                        length
                    ),
                    Err(error) => log::warn!("[ClipboardPaste] Paste failed: {}", error),
                }
            }

            paste_key_down.store(false, Ordering::Release);
        });

        BlockInput::Block
    });

    VKey.bind_release(move || {
        paste_key_down_for_release.store(false, Ordering::Release);
    });
}

#[derive(Parser, Debug)]
#[command(
    name = "Blackthorn Launcher",
    author,
    version,
    about = "Blackthorn Launcher"
)]
struct Args {
    username: String,
    password: String,
    character: Option<String>,
    realm: Option<String>,
}

//#[cfg(windows)]
//use win_help::hwid::get_hwid_id;

/*
active window: ActiveWindow {
    title: "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved.",
    process_path: "D:\\games\\opendaoc2\\game1127.dll",
    app_name: "Dark Age of Camelot",
    window_id: "HWND(200050)",
    process_id: 4428,
    position: WindowPosition {
        x: 0.0,
        y: 0.0,
        width: 3440.0,
        height: 1440.0,
    },
}
    */

/*
async fn download_files_from_patchlist() -> Result<()> {
    let patchlist_url = "https://blackthorn.b-cdn.net/patchlist_stamped.txt";
    let tmp_dir = Builder::new().prefix("example").tempdir()?;
    //let target = "https://www.rust-lang.org/logos/rust-logo-512x512.png";
    let response = reqwest::get(patchlist_url).await?;

    let mut dest = {
        let fname = response
            .url()
            .path_segments()
            .and_then(|segments| segments.last())
            .and_then(|name| if name.is_empty() { None } else { Some(name) })
            .unwrap_or("tmp.bin");

        println!("file to download: '{}'", fname);
        let fname = "D:\\trash\\patchlist_stamped.txt";//tmp_dir.path().join(fname);
        println!("will be located under: '{:?}'", fname);
        File::create(fname)?
    };
    let content =  response.text().await?;
    copy(&mut content.as_bytes(), &mut dest)?;
    Ok(())
}*/

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let _ = rustls::crypto::ring::default_provider().install_default();

    #[cfg(windows)]
    if let Err(err) = ensure_vcredist_ready() {
        eprintln!("[Setup] VC++ prerequisite failed: {err}");
        return;
    }

    #[cfg(windows)]
    ensure_launcher_updater_exists();

    let flags = StateFlags::POSITION;
    let window_state_plugin = tauri_plugin_window_state::Builder::default()
        .skip_initial_state("launcher")
        .with_state_flags(flags);

    let mut log_builder = tauri_plugin_log::Builder::new()
        .level_for("tokio", log::LevelFilter::Off)
        .level_for("tokio_tungstenite", log::LevelFilter::Off)
        .level_for("tungstenite", log::LevelFilter::Off)
        .level_for("reqwest", log::LevelFilter::Off)
        .timezone_strategy(tauri_plugin_log::TimezoneStrategy::UseLocal)
        .format(|out, message, record| {
            out.finish(format_args!(
                "[{} | {}] {}",
                record.level(),
                record.target(),
                message
            ))
        });

    #[cfg(target_os = "linux")]
    let launcher_log_file_name = "linux";
    #[cfg(not(target_os = "linux"))]
    let launcher_log_file_name = "btui";

    let mut config = Config {
        game_path: "".to_string(),
        dev_options: DevOptions {
            log_level: "DEBUG".to_string(),
            local_server: false,
            extra: ExtraConfigFields::new(),
        },
        key_bindings: HashMap::new(),
        login_options: LoginOptions {
            auto_login: false,
            token: None,
            character: None,
            realm: None,
            extra: ExtraConfigFields::new(),
        },
        ui_options: UiOptions::default(),
        extra: ExtraConfigFields::new(),
    };

    let exe = env::current_exe();
    match exe {
        Ok(e_path) => {
            println!("CWD: {}", e_path.display());
            let parent = e_path.parent();
            match parent {
                Some(par_path) => {
                    let config_path = launcher_config_path(par_path);
                    let log_path = launcher_log_directory(par_path);
                    if let Some(parent) = config_path.parent() {
                        if let Err(err) = fs::create_dir_all(parent) {
                            eprintln!(
                                "[Setup] Failed to create config directory {}: {}",
                                parent.display(),
                                err
                            );
                        }
                    }
                    if let Err(err) = fs::create_dir_all(&log_path) {
                        eprintln!(
                            "[Setup] Failed to create log directory {}: {}",
                            log_path.display(),
                            err
                        );
                    } else {
                        println!(
                            "[Setup] Logging initialized: directory={} file={}.log",
                            log_path.display(),
                            launcher_log_file_name
                        );
                        log_builder = log_builder.target(tauri_plugin_log::Target::new(
                            tauri_plugin_log::TargetKind::Folder {
                                path: log_path,
                                file_name: Some(launcher_log_file_name.to_string()),
                            },
                        ));
                    }
                    let config_string = fs::read_to_string(&config_path);
                    match config_string {
                        Ok(conf) => {
                            println!("config file read from {}: {}", config_path.display(), conf);

                            let parsed = serde_json::from_str(&conf);
                            match parsed {
                                Ok(cnf) => {
                                    println!("Got config parsed {:#?}", cnf);
                                    config = cnf
                                }
                                Err(e) => println!("Config read error {}", e),
                            }
                        }
                        Err(e) => {
                            println!("No config file found");
                        }
                    }
                }
                None => {}
            }
        }
        Err(e) => {
            println!("Failed to get current working directory")
        }
    }

    println!(
        "[Setup] Setting app log level {}",
        config.dev_options.log_level
    );
    let level = LevelFilter::from_str(&config.dev_options.log_level).unwrap();

    log_builder = log_builder.level(level);

    let mut builder = tauri::Builder::default()
        .plugin(tauri_plugin_upload::init())
        .plugin(tauri_plugin_os::init())
        //.plugin(tauri_plugin_log::Builder::new().build())
        .plugin(tauri_plugin_shell::init())
        .plugin(tauri_plugin_http::init())
        .plugin(tauri_plugin_fs::init())
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_notification::init())
        .plugin(tauri_plugin_global_shortcut::Builder::new().build())
        .plugin(log_builder.build())
        .manage(AppState {
            count: Mutex::new(0),
            token: Mutex::new("".to_string()),
            bt_window_has_focus: Mutex::new(false),
            daoc_window_has_focus: Mutex::new(false),
        })
        .plugin(tauri_plugin_opener::init())
        .plugin(window_state_plugin.build())
        .manage(CurrentWindow(AtomicI32::new(0)))
        .manage(MouseEnabled(AtomicBool::new(true)))
        .manage(KeybindThread(AtomicBool::new(false)))
        .manage(ChatBoxUsed {
            active: AtomicBool::new(false),
            generation: AtomicU64::new(0),
        })
        .manage(DAOCProcessId(AtomicU32::new(0)))
        .manage(ActiveBTUIWindows(Mutex::new(vec![])))
        .manage(ConfigState(Mutex::new(config)))
        .manage(ZoneBoundsState(Mutex::new(
            zone_bounds::ZoneBoundsCache::new(),
        )))
        .manage(RuntimeHotkeys(Mutex::new(HashMap::new())))
        .manage(ChatLogWatchActive(AtomicBool::new(false)))
        .plugin(tauri_plugin_websocket::init());
    #[cfg(desktop)]
    {
        //to allow more control over our app
        builder = builder.plugin(tauri_plugin_single_instance::init(|app, args, cwd| {
            let toast_enter_realm = has_toast_enter_realm_arg(&args);
            let _ = app
                .get_webview_window(LAUNCHER_WINDOW_NAME)
                .expect("no launcher window")
                .set_focus();
            if toast_enter_realm {
                let _ = app.emit("toast-enter-realm", ());
            }

            log::debug!("{}, {args:?}, {cwd}", app.package_info().name);
        }));
    }
    builder = builder
        .setup(|app| {
            log::info!("app setup!");
            #[cfg(windows)]
            init_windows_app_id();
            #[cfg(windows)]
            {
                let startup_args = env::args().collect::<Vec<_>>();
                if has_toast_enter_realm_arg(&startup_args) {
                    let app_handle = app.handle().clone();
                    thread::spawn(move || {
                        thread::sleep(std::time::Duration::from_millis(1200));
                        let _ = app_handle.emit("toast-enter-realm", ());
                    });
                }
            }
            #[cfg(target_os = "linux")]
            log::info!("[Setup] Linux launcher logging target is linux.log");
            //get_hwid();
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let _ = launcher.set_size(tauri::Size::Logical(tauri::LogicalSize {
                width: 1280.0,
                height: 760.0,
            }));
            let _ = launcher.center();
            let splash_fallback_app = app.handle().clone();
            thread::spawn(move || {
                thread::sleep(std::time::Duration::from_secs(6));
                if splash_fallback_app
                    .get_webview_window("splashscreen")
                    .is_none()
                {
                    return;
                }

                log::warn!(
                    "[Setup] Splashscreen still exists after fallback timeout; showing launcher"
                );
                if let Some(launcher) = splash_fallback_app.get_webview_window(LAUNCHER_WINDOW_NAME)
                {
                    let _ = launcher.show();
                    let _ = launcher.set_focus();
                }
                if let Some(splash) = splash_fallback_app.get_webview_window("splashscreen") {
                    let _ = splash.hide();
                    let _ = splash.close();
                }
            });
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();

            _ = craft.destroy();
            _ = map.destroy();
            _ = market.destroy();
            _ = bug.destroy();

            _ = Tray::update_tray(app.app_handle());

            let app_clone1 = app.handle().clone();
            let app_clone2 = app.handle().clone();
            let app_clone3 = app.handle().clone();
            let app_clone4 = app.handle().clone();
            let app_clone5 = app.handle().clone();
            let app_clone6 = app.handle().clone();

            APP_HANDLE.set(app_clone1.app_handle().to_owned()).unwrap();

            // If the game is already running when the launcher starts (e.g. after a
            // launcher restart), install the foreground event hook immediately. Without
            // this the hook is only registered via run_command(), which is never called
            // when the user doesn't need to launch the game again.
            #[cfg(windows)]
            {
                use sysinfo::System;
                let mut sys = System::new_all();
                sys.refresh_all();
                for (pid, process) in sys.processes() {
                    let process_name = process.name().to_string_lossy();
                    let exe_name_matches = process
                        .exe()
                        .and_then(|path| path.file_name())
                        .map(|file_name| {
                            file_name
                                .to_string_lossy()
                                .eq_ignore_ascii_case("game1127.dll")
                        })
                        .unwrap_or(false);
                    if process_name.eq_ignore_ascii_case("game1127.dll") || exe_name_matches {
                        let p: u32 = pid.as_u32();
                        set_daoc_pid(app.state::<DAOCProcessId>(), p);
                        log::info!("[Setup] Game already running with PID {}", p);
                        let _ = crate::win_help::antimacro::start(p, "<unknown>");
                        thread::spawn(|| {
                            crate::win_help::window_listener::set_foreground_hook();
                        });
                        break;
                    }
                }
            }

            // Load zone bounds from the launcher's bundled regions.dat.
            let zone_bounds_state = app.state::<ZoneBoundsState>();
            let mut cache = zone_bounds_state.0.lock().unwrap();
            match cache.load_from_bytes(BUNDLED_REGIONS_DAT) {
                Ok(_) => log::info!("[Setup] Loaded bundled zone bounds from src/data/regions.dat"),
                Err(e) => log::warn!("[Setup] Failed to parse bundled regions.dat: {}", e),
            }
            drop(cache);

            #[cfg(windows)]
            {
                bind_runtime_hotkey(app_clone1.clone(), "Q", QKey);
                bind_runtime_hotkey(app_clone1.clone(), "A", AKey);
                bind_runtime_hotkey(app_clone1.clone(), "D", DKey);
                bind_runtime_hotkey(app_clone1.clone(), "E", EKey);
                bind_runtime_hotkey(app_clone1.clone(), "F", FKey);
                bind_runtime_hotkey(app_clone1.clone(), "G", GKey);
                bind_runtime_hotkey(app_clone1.clone(), "H", HKey);
                bind_runtime_hotkey(app_clone1.clone(), "R", RKey);
                bind_runtime_hotkey(app_clone1.clone(), "S", SKey);
                bind_runtime_hotkey(app_clone1.clone(), "C", CKey);
                bind_runtime_hotkey(app_clone1.clone(), "J", JKey);
                bind_runtime_hotkey(app_clone1.clone(), "I", IKey);
                bind_runtime_hotkey(app_clone1.clone(), "M", MKey);
                bind_runtime_hotkey(app_clone1.clone(), "B", BKey);
                bind_runtime_hotkey(app_clone1.clone(), "N", NKey);
                bind_runtime_hotkey(app_clone1.clone(), "K", KKey);
                bind_runtime_hotkey(app_clone1.clone(), "L", LKey);
                bind_runtime_hotkey(app_clone1.clone(), "T", TKey);
                bind_runtime_hotkey(app_clone1.clone(), "Y", YKey);
                bind_runtime_hotkey(app_clone1.clone(), "U", UKey);
                bind_runtime_hotkey(app_clone1.clone(), "O", OKey);
                bind_runtime_hotkey(app_clone1.clone(), "P", PKey);
                bind_runtime_hotkey(app_clone1.clone(), "W", WKey);
                bind_runtime_hotkey(app_clone1.clone(), "X", XKey);
                bind_runtime_hotkey(app_clone1.clone(), "Z", ZKey);
                bind_runtime_hotkey(app_clone1.clone(), "1", Numrow1Key);
                bind_runtime_hotkey(app_clone1.clone(), "2", Numrow2Key);
                bind_runtime_hotkey(app_clone1.clone(), "3", Numrow3Key);
                bind_runtime_hotkey(app_clone1.clone(), "4", Numrow4Key);
                bind_runtime_hotkey(app_clone1.clone(), "5", Numrow5Key);
                bind_runtime_hotkey(app_clone1.clone(), "6", Numrow6Key);
                bind_runtime_hotkey(app_clone1.clone(), "7", Numrow7Key);
                bind_runtime_hotkey(app_clone1.clone(), "8", Numrow8Key);
                bind_runtime_hotkey(app_clone1.clone(), "9", Numrow9Key);
                bind_runtime_hotkey(app_clone1.clone(), "0", Numrow0Key);
                bind_chatbox_tracking(app_clone1.clone());
                bind_clipboard_paste(app_clone1.clone());

                thread::spawn(move || {
                    log::info!("[Setup] Started inputbot handler");
                    inputbot::handle_input_events(false);
                });
            }

            #[cfg(not(windows))]
            {
                log::info!("[Setup] Runtime inputbot hotkeys are disabled on this platform");
            }

            // match get_hwid_id() {
            //     Ok(hwid) => log::debug!("{}", hwid),
            //     Err(err) => {
            //         log::error!("{}", err);
            //     }
            // }
            log::info!("app setup complete!");
            // Optional early init so Discord RPC is ready before the player
            // clicks "Enter the Realm". If Discord is not running, this only logs.
            discord_rpc::init_discord_rpc();
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            greet,
            get_token,
            set_token,
            set_launcher_account_name,
            write_text_file,
            get_exe_path,
            run_command,
            run_command_async,
            resolve_hostname_to_ipv4,
            set_config,
            get_launcher_config_path,
            get_windows_text_scale_factor,
            get_current_window_name,
            get_mouse_enabled,
            set_mouse_enabled,
            get_daoc_active,
            get_btui_active,
            is_daoc_foreground,
            open_window,
            open_webview_window,
            start_shift_drag,
            start_window_drag,
            flush_window_state,
            close_splashscreen,
            hide_btui_window,
            set_btui_input_focus,
            apply_btui_noactivate,
            suppress_btui_window_border,
            center_btui_window_x,
            move_window_native,
            set_current_window_clickthrough_title_region,
            set_current_window_clickthrough_hit_areas,
            show_open_window,
            set_game_focused,
            send_chat_to_game,
            get_client_version,
            get_hwid,
            run_updater,
            get_linux_runtime_status,
            disable_window_animations,
            handle_spec_swap_ini,
            delete_delve_file,
            get_zone_bounds,
            get_all_zone_bounds,
            set_window_geometry,
            raise_window_topmost,
            set_current_window_position,
            save_floating_ui_position,
            reset_floating_ui_position,
            focus_launcher_window,
            set_runtime_hotkeys,
            install_bundled_game,
            is_camelot_exe_running,
            patch_client,
            check_live_client,
            install_game,
            client_update,
            apply_nameplate_distance_patch,
            get_chat_input_top_y,
            find_chat_input_text_address,
            get_chat_input_text_address,
            read_chat_input_text,
            apply_nameplate_distance_patch_for_client_state,
            watch_chat_log_for_item,
            cancel_chat_log_watch,
            show_queue_ready_notification,
            list_ui_ini_backups,
            create_ui_ini_backup,
            restore_ui_ini_backup
        ]);
    builder
        .build(tauri::generate_context!())
        .expect("error while running tauri application")
        .run(|app, event| {
            // Last chance to persist geometry: the drags the user made this
            // session only live in the window-state plugin's in-memory cache
            // until something flushes it. This closure runs on the main thread,
            // the only place a save is safe — see `flush_window_state`.
            if let tauri::RunEvent::ExitRequested { .. } = event {
                log::info!("[WindowState] Flushing window geometry on exit");
                let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
            }

            if let tauri::RunEvent::WindowEvent {
                event: tauri::WindowEvent::CloseRequested { api, .. },
                label,
                ..
            } = event
            {
                log::debug!("Got close of {}", label);
                // if label == JOURNAL_WINDOW_NAME {
                //     let win = app.get_webview_window(label.as_str()).unwrap();
                //     let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                //     win.hide().unwrap();
                // }

                if label == CRAFTING_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.set_always_on_top(false).unwrap();
                    win.hide().unwrap();
                }
                if label == MARKET_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.set_always_on_top(false).unwrap();
                    win.hide().unwrap();
                }
                if label == INVENTORY_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.set_always_on_top(false).unwrap();
                    win.hide().unwrap();
                }
                if label == BUG_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.set_always_on_top(false).unwrap();
                    win.hide().unwrap();
                }
                if label == MAP_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.set_always_on_top(false).unwrap();
                    win.hide().unwrap();
                }

                if label.eq_ignore_ascii_case("floatinguipositioneditor") {
                    return;
                }

                if label == LAUNCHER_WINDOW_NAME {
                    discord_rpc::clear_discord_rpc();
                    // TODO: Disabled for testing - allow launcher to close even if game is running
                    /*
                    let daoc_pid = get_daoc_pid(app.state::<DAOCProcessId>());
                    if daoc_pid != 0 {
                        // Game is running — hide to tray instead of closing.
                        api.prevent_close();
                        if let Some(win) = app.get_webview_window(LAUNCHER_WINDOW_NAME) {
                            let _ = win.hide();
                        }
                    } else {
                        log::debug!("Launcher close requested with no game running — exiting");
                        app.exit(0);
                    }
                    */
                    log::debug!("Launcher close requested — exiting");
                    app.exit(0);
                } else {
                    api.prevent_close();
                }
            }
        });
}

// fn get_game_window_active() -> bool {
//     match get_active_window() {
//         Ok(active_window) => {
//             log::debug!(
//                 "[Commands] active window title: [{}] App Name: [{}]",
//                 active_window.title,
//                 active_window.app_name
//             );
//             active_window.title.as_str().contains("Dark Age of Camelot")
//         }
//         Err(()) => {
//             log::error!("error occurred while getting the active window");
//             false
//         }
//     }
// }

// fn get_btui_window_active() -> bool {
//     match get_active_window() {
//         Ok(active_window) => active_window.title.as_str().contains("BTUI"),
//         Err(()) => {
//             log::error!("error occurred while getting the active window");
//             false
//         }
//     }
// }
