//! In-process anti-macro hooks.
//! Runs on a dedicated background thread so the launcher UI is not blocked.
//! The thread self-terminates when the DAoC process exits.

use std::collections::HashMap;
use std::sync::{
    atomic::{AtomicBool, AtomicU32, Ordering},
    mpsc::{self, Sender},
    Mutex, OnceLock,
};
use std::thread;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use chrono::{DateTime, Local, TimeZone};
use windows::Win32::{
    Foundation::{CloseHandle, HWND, LPARAM, LRESULT, WPARAM},
    System::Threading::{
        GetCurrentThreadId, OpenProcess, WaitForSingleObject, PROCESS_SYNCHRONIZE,
    },
    UI::{
        Accessibility::{SetWinEventHook, UnhookWinEvent, HWINEVENTHOOK},
        Input::KeyboardAndMouse::{GetKeyNameTextW, MapVirtualKeyW, MAPVK_VK_TO_VSC_EX},
        WindowsAndMessaging::{
            CallNextHookEx, DispatchMessageW, GetForegroundWindow, GetMessageW,
            GetWindowThreadProcessId, PostThreadMessageW, SetWindowsHookExW, TranslateMessage,
            UnhookWindowsHookEx, EVENT_SYSTEM_FOREGROUND, KBDLLHOOKSTRUCT, MSG, MSLLHOOKSTRUCT,
            WH_KEYBOARD_LL, WH_MOUSE_LL, WINEVENT_OUTOFCONTEXT, WM_QUIT,
        },
    },
};

static DAOC_IS_FOREGROUND: AtomicBool = AtomicBool::new(false);
static DAOC_PID: AtomicU32 = AtomicU32::new(0);
static HOOK_THREAD_RUNNING: AtomicBool = AtomicBool::new(false);
static ALERT_SENDER: OnceLock<Sender<MacroAlert>> = OnceLock::new();
static CURRENT_ACCOUNT_NAME: OnceLock<Mutex<String>> = OnceLock::new();
static CURRENT_BT_TOKEN: OnceLock<Mutex<String>> = OnceLock::new();
static ACTIVE_DISCORD_ALERTS: OnceLock<Mutex<HashMap<String, ActiveDiscordAlert>>> =
    OnceLock::new();

const ALERT_COLLECTION_WINDOW: Duration = Duration::from_secs(30);
// The launcher is distributed to untrusted clients. Never put a Discord
// webhook URL or bot token here. The server-side relay owns that credential.
const ANTI_MACRO_RELAY_PATH: &str = "anti-macro/discord";
const PROD_SERVER_API_URL: &str = "https://game-prod.blackthorn-daoc.com/api";
const LOCAL_SERVER_API_URL: &str = "http://localhost:5000";
const DISCORD_SPACER: &str = "\u{200B}";
const DISCORD_EMBED_FIELD_LIMIT: usize = 1024;

// LLKHF_INJECTED = bit 4 in KBDLLHOOKSTRUCT.flags
const LLKHF_INJECTED: u32 = 0x10;
// LLMHF_INJECTED = bit 0 in MSLLHOOKSTRUCT.flags
const LLMHF_INJECTED: u32 = 0x01;

#[derive(Clone)]
struct MacroAlert {
    event_kind: &'static str,
    game_pid: u32,
    detected_at_ms: u64,
    account_name: String,
    summary_line: String,
    key_name: Option<String>,
    key_direction: Option<&'static str>,
}

#[derive(Clone)]
struct ActiveDiscordAlert {
    message_id: String,
    started_at_ms: u64,
    total_events: usize,
    activity_log: String,
}

#[derive(serde::Deserialize)]
struct DiscordWebhookMessage {
    id: String,
}

#[derive(Clone, serde::Deserialize)]
#[serde(rename_all = "camelCase")]
struct CurrentCharacterSnapshot {
    is_online: bool,
    character_name: Option<String>,
    level: Option<u32>,
    class_name: Option<String>,
    zone_id: Option<u32>,
    zone_name: Option<String>,
}

#[derive(serde::Deserialize)]
#[serde(rename_all = "camelCase")]
struct AntiMacroConfigFile {
    dev_options: Option<AntiMacroDevOptions>,
}

#[derive(serde::Deserialize)]
#[serde(rename_all = "camelCase")]
struct AntiMacroDevOptions {
    local_server: bool,
}

fn now_unix_ms() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|duration| duration.as_millis() as u64)
        .unwrap_or(0)
}

fn ensure_alert_worker() {
    if ALERT_SENDER.get().is_some() {
        return;
    }

    let (tx, rx) = mpsc::channel::<MacroAlert>();
    if ALERT_SENDER.set(tx).is_err() {
        return;
    }

    thread::spawn(move || {
        let client = reqwest::blocking::Client::new();
        loop {
            let first_alert = match rx.recv() {
                Ok(alert) => alert,
                Err(_) => break,
            };

            let window_started_at = Instant::now();
            let mut alerts = vec![first_alert];
            loop {
                let remaining = ALERT_COLLECTION_WINDOW.saturating_sub(window_started_at.elapsed());
                if remaining.is_zero() {
                    break;
                }

                match rx.recv_timeout(remaining) {
                    Ok(alert) => alerts.push(alert),
                    Err(_) => break,
                }
            }

            let first = &alerts[0];
            let activity_summary = summarize_activity(&alerts);
            let current_character = fetch_current_character_snapshot(&client);

            if current_bt_token().is_empty() {
                log::warn!(
                    "[AntiMacro] Cannot send alert because no BT session token is available"
                );
                continue;
            }

            let account_key = first.account_name.clone();
            let active_alert = load_active_discord_alert(&account_key);
            let started_at_ms = active_alert
                .as_ref()
                .map(|alert| alert.started_at_ms)
                .unwrap_or(first.detected_at_ms);
            let total_events = active_alert
                .as_ref()
                .map(|alert| alert.total_events)
                .unwrap_or(0)
                + alerts.len();
            let accumulated_activity = merge_activity_log(
                active_alert
                    .as_ref()
                    .map(|alert| alert.activity_log.as_str()),
                &activity_summary,
            );

            let character_name = current_character
                .as_ref()
                .map(format_character_name)
                .unwrap_or_else(|| "Unavailable".to_string());
            let zone = current_character
                .as_ref()
                .map(format_zone)
                .unwrap_or_else(|| "Unavailable".to_string());
            let level_and_class = current_character
                .as_ref()
                .map(format_level_and_class)
                .unwrap_or_else(|| "Unavailable".to_string());

            let fields = vec![
                serde_json::json!({
                    "name": "Account",
                    "value": first.account_name,
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Character",
                    "value": character_name,
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Process",
                    "value": format!("game1127.dll (PID {})", first.game_pid),
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Zone",
                    "value": zone,
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Level / Class",
                    "value": level_and_class,
                    "inline": true
                }),
                serde_json::json!({
                    "name": DISCORD_SPACER,
                    "value": DISCORD_SPACER,
                    "inline": true
                }),
                serde_json::json!({
                    "name": DISCORD_SPACER,
                    "value": DISCORD_SPACER,
                    "inline": false
                }),
                serde_json::json!({
                    "name": "Started",
                    "value": format!("<t:{}:f>", started_at_ms / 1000),
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Capture Window",
                    "value": "30 seconds",
                    "inline": true
                }),
                serde_json::json!({
                    "name": "Injected Events",
                    "value": total_events.to_string(),
                    "inline": true
                }),
                serde_json::json!({
                    "name": DISCORD_SPACER,
                    "value": DISCORD_SPACER,
                    "inline": false
                }),
                serde_json::json!({
                    "name": "Observed Activity",
                    "value": accumulated_activity,
                    "inline": false
                }),
            ];

            let body = serde_json::json!({
                "username": "Macro-Detection",
                "embeds": [
                    {
                        "title": "Macro Detection",
                        "description": format!(
                            "Injected {} input burst detected while **DAoC** was focused.",
                            first.event_kind
                        ),
                        "color": 15158332,
                        "fields": fields
                    }
                ]
            });

            let message_id = match active_alert.as_ref() {
                Some(existing) => {
                    match edit_discord_webhook_message(&client, &existing.message_id, &body) {
                        Ok(()) => Some(existing.message_id.clone()),
                        Err(error) => {
                            log::warn!(
                                "[AntiMacro] Failed to edit Discord webhook message: {error}"
                            );
                            match create_discord_webhook_message(&client, &body) {
                                Ok(message_id) => Some(message_id),
                                Err(error) => {
                                    log::error!("[AntiMacro] Failed to create Discord webhook message: {error}");
                                    let _ = send_discord_webhook_message(&client, &body);
                                    None
                                }
                            }
                        }
                    }
                }
                None => match create_discord_webhook_message(&client, &body) {
                    Ok(message_id) => Some(message_id),
                    Err(error) => {
                        log::error!(
                            "[AntiMacro] Failed to create Discord webhook message: {error}"
                        );
                        let _ = send_discord_webhook_message(&client, &body);
                        None
                    }
                },
            };

            if let Some(message_id) = message_id {
                store_active_discord_alert(
                    account_key,
                    ActiveDiscordAlert {
                        message_id,
                        started_at_ms,
                        total_events,
                        activity_log: accumulated_activity,
                    },
                );
            }
        }
    });
}

fn report_injected_input(
    event_kind: &'static str,
    summary_line: String,
    key_name: Option<String>,
    key_direction: Option<&'static str>,
) {
    ensure_alert_worker();
    if let Some(sender) = ALERT_SENDER.get() {
        let game_pid = DAOC_PID.load(Ordering::Relaxed);
        let account_name = current_account_name();
        let alert = MacroAlert {
            event_kind,
            game_pid,
            detected_at_ms: now_unix_ms(),
            account_name,
            summary_line,
            key_name,
            key_direction,
        };
        let _ = sender.send(alert);
    }
}

fn summarize_activity(alerts: &[MacroAlert]) -> String {
    let lines = summarize_timeline(alerts);

    if lines.is_empty() {
        "No detailed activity recorded.".to_string()
    } else {
        lines.join("\n")
    }
}

fn discord_alerts_slot() -> &'static Mutex<HashMap<String, ActiveDiscordAlert>> {
    ACTIVE_DISCORD_ALERTS.get_or_init(|| Mutex::new(HashMap::new()))
}

fn load_active_discord_alert(account_name: &str) -> Option<ActiveDiscordAlert> {
    discord_alerts_slot()
        .lock()
        .ok()
        .and_then(|alerts| alerts.get(account_name).cloned())
}

fn store_active_discord_alert(account_name: String, alert: ActiveDiscordAlert) {
    if let Ok(mut alerts) = discord_alerts_slot().lock() {
        alerts.insert(account_name, alert);
    }
}

fn merge_activity_log(existing: Option<&str>, batch_summary: &str) -> String {
    match existing {
        Some(existing) if !existing.trim().is_empty() => {
            trim_for_discord_embed_field(&format!("{existing}\n\n{batch_summary}"))
        }
        _ => trim_for_discord_embed_field(batch_summary),
    }
}

fn trim_for_discord_embed_field(text: &str) -> String {
    if text.chars().count() <= DISCORD_EMBED_FIELD_LIMIT {
        return text.to_string();
    }

    let prefix = "... older activity omitted ...\n";
    let keep_chars = DISCORD_EMBED_FIELD_LIMIT.saturating_sub(prefix.chars().count());
    let total_chars = text.chars().count();
    let tail: String = text
        .chars()
        .skip(total_chars.saturating_sub(keep_chars))
        .collect();
    format!("{prefix}{tail}")
}

fn relay_discord_webhook_request(
    client: &reqwest::blocking::Client,
    operation: &str,
    message_id: Option<&str>,
    body: &serde_json::Value,
) -> Result<Option<String>, String> {
    let token = current_bt_token();
    if token.is_empty() {
        return Err("missing BT session token".to_string());
    }

    let mut relay_body = serde_json::json!({
        "operation": operation,
        "payload": body,
    });
    if let Some(message_id) = message_id {
        relay_body["messageId"] = serde_json::Value::String(message_id.to_string());
    }

    let url = format!(
        "{}/{}",
        resolve_server_api_url(),
        ANTI_MACRO_RELAY_PATH.trim_start_matches('/')
    );
    let response = client
        .post(url)
        .header("BT", token)
        .json(&relay_body)
        .send()
        .map_err(|error| error.to_string())?;

    if !response.status().is_success() {
        let status = response.status();
        let response_text = response.text().unwrap_or_default();
        return Err(format!("status={status} body={response_text}"));
    }

    if operation == "create" {
        response
            .json::<DiscordWebhookMessage>()
            .map_err(|error| error.to_string())
            .map(|message| Some(message.id))
    } else {
        Ok(None)
    }
}

fn create_discord_webhook_message(
    client: &reqwest::blocking::Client,
    body: &serde_json::Value,
) -> Result<String, String> {
    relay_discord_webhook_request(client, "create", None, body)?.ok_or_else(|| {
        "anti-macro relay did not return a Discord message ID for create".to_string()
    })
}

fn edit_discord_webhook_message(
    client: &reqwest::blocking::Client,
    message_id: &str,
    body: &serde_json::Value,
) -> Result<(), String> {
    relay_discord_webhook_request(client, "edit", Some(message_id), body).map(|_| ())
}

fn send_discord_webhook_message(
    client: &reqwest::blocking::Client,
    body: &serde_json::Value,
) -> Result<(), String> {
    relay_discord_webhook_request(client, "send", None, body).map(|_| ())
}

fn summarize_timeline(alerts: &[MacroAlert]) -> Vec<String> {
    enum TimelineEntry {
        Coded {
            prefix: &'static str,
            value: String,
            timestamp_ms: u64,
        },
        Plain {
            label: String,
            timestamp_ms: u64,
        },
    }

    let mut entries: Vec<TimelineEntry> = Vec::new();
    let mut typed_buffer = String::new();
    let mut typed_started_at_ms = 0u64;

    let flush_typed_buffer = |entries: &mut Vec<TimelineEntry>,
                              typed_buffer: &mut String,
                              typed_started_at_ms: &mut u64| {
        if typed_buffer.is_empty() {
            return;
        }

        entries.push(TimelineEntry::Coded {
            prefix: "Typed ",
            value: typed_buffer.clone(),
            timestamp_ms: *typed_started_at_ms,
        });
        typed_buffer.clear();
        *typed_started_at_ms = 0;
    };

    for alert in alerts {
        if alert.event_kind == "mouse" {
            flush_typed_buffer(&mut entries, &mut typed_buffer, &mut typed_started_at_ms);
            entries.push(TimelineEntry::Plain {
                label: alert.summary_line.clone(),
                timestamp_ms: alert.detected_at_ms,
            });
            continue;
        }

        if alert.key_direction != Some("down") {
            continue;
        }

        if let Some(key_name) = &alert.key_name {
            if let Some(printable) = printable_key_text(key_name) {
                if typed_buffer.is_empty() {
                    typed_started_at_ms = alert.detected_at_ms;
                }
                typed_buffer.push_str(&printable);
                continue;
            }

            flush_typed_buffer(&mut entries, &mut typed_buffer, &mut typed_started_at_ms);
            entries.push(TimelineEntry::Coded {
                prefix: "Pressed ",
                value: key_name.clone(),
                timestamp_ms: alert.detected_at_ms,
            });
            continue;
        }

        flush_typed_buffer(&mut entries, &mut typed_buffer, &mut typed_started_at_ms);
        entries.push(TimelineEntry::Plain {
            label: alert.summary_line.clone(),
            timestamp_ms: alert.detected_at_ms,
        });
    }

    flush_typed_buffer(&mut entries, &mut typed_buffer, &mut typed_started_at_ms);

    let max_label_width = entries
        .iter()
        .map(|entry| match entry {
            TimelineEntry::Coded { prefix, value, .. } => {
                prefix.chars().count() + value.chars().count()
            }
            TimelineEntry::Plain { label, .. } => label.chars().count(),
        })
        .max()
        .unwrap_or(0);

    let mut previous_timestamp_ms: Option<u64> = None;

    entries
        .into_iter()
        .map(|entry| {
            let (label, timestamp_ms) = match entry {
                TimelineEntry::Coded {
                    prefix,
                    value,
                    timestamp_ms,
                } => {
                    let visible_width = prefix.chars().count() + value.chars().count();
                    let pad = max_label_width.saturating_sub(visible_width);
                    let padded_value = format!("{}{} ", value.replace('`', "\\`"), " ".repeat(pad));
                    (format!("{prefix}`{padded_value}`"), timestamp_ms)
                }
                TimelineEntry::Plain {
                    label,
                    timestamp_ms,
                } => (
                    format!("{label:<width$}", width = max_label_width),
                    timestamp_ms,
                ),
            };

            let delta_suffix = previous_timestamp_ms
                .map(|previous| format!(" +{}ms", timestamp_ms.saturating_sub(previous)))
                .unwrap_or_default();
            previous_timestamp_ms = Some(timestamp_ms);

            format!(
                "{label:<width$}at {}{}",
                format_plain_time(timestamp_ms),
                delta_suffix,
                width = max_label_width
            )
        })
        .collect()
}

fn format_plain_time(timestamp_ms: u64) -> String {
    let millis = timestamp_ms % 1000;
    match Local.timestamp_millis_opt(timestamp_ms as i64).single() {
        Some(datetime) => {
            let datetime: DateTime<Local> = datetime;
            format!("{}.{millis:03}", datetime.format("%H:%M:%S"))
        }
        None => format!("unknown-time.{millis:03}"),
    }
}

fn printable_key_text(key_name: &str) -> Option<String> {
    if key_name.len() == 1 {
        return Some(key_name.to_ascii_lowercase());
    }

    match key_name {
        "Space" => Some(" ".to_string()),
        "Num0" => Some("0".to_string()),
        "Num1" => Some("1".to_string()),
        "Num2" => Some("2".to_string()),
        "Num3" => Some("3".to_string()),
        "Num4" => Some("4".to_string()),
        "Num5" => Some("5".to_string()),
        "Num6" => Some("6".to_string()),
        "Num7" => Some("7".to_string()),
        "Num8" => Some("8".to_string()),
        "Num9" => Some("9".to_string()),
        "Num." => Some(".".to_string()),
        "Num+" => Some("+".to_string()),
        "Num-" => Some("-".to_string()),
        "Num/" => Some("/".to_string()),
        "Num*" => Some("*".to_string()),
        _ => None,
    }
}

fn account_name_slot() -> &'static Mutex<String> {
    CURRENT_ACCOUNT_NAME.get_or_init(|| Mutex::new("<unknown>".to_string()))
}

fn bt_token_slot() -> &'static Mutex<String> {
    CURRENT_BT_TOKEN.get_or_init(|| Mutex::new(String::new()))
}

pub fn set_current_account_name(account_name: &str) {
    if let Ok(mut slot) = account_name_slot().lock() {
        *slot = if account_name.trim().is_empty() {
            "<unknown>".to_string()
        } else {
            account_name.to_string()
        };
    }
}

pub fn set_current_bt_token(token: &str) {
    if let Ok(mut slot) = bt_token_slot().lock() {
        *slot = token.trim().to_string();
    }
}

fn current_account_name() -> String {
    match account_name_slot().lock() {
        Ok(slot) => slot.clone(),
        Err(_) => "<unknown>".to_string(),
    }
}

fn current_bt_token() -> String {
    match bt_token_slot().lock() {
        Ok(slot) => slot.clone(),
        Err(_) => String::new(),
    }
}

fn resolve_server_api_url() -> String {
    if let Ok(explicit_url) =
        std::env::var("VITE_SERVER_API_URL").or_else(|_| std::env::var("BT_SERVER_API_URL"))
    {
        let trimmed = explicit_url.trim().trim_end_matches('/');
        if !trimmed.is_empty() {
            return trimmed.to_string();
        }
    }

    if let Ok(exe_dir) = crate::launcher_working_directory() {
        let config_path = crate::launcher_config_path(&exe_dir);
        if let Ok(config_text) = std::fs::read_to_string(config_path) {
            if let Ok(config) = serde_json::from_str::<AntiMacroConfigFile>(&config_text) {
                if config
                    .dev_options
                    .map(|dev_options| dev_options.local_server)
                    .unwrap_or(false)
                {
                    return LOCAL_SERVER_API_URL.to_string();
                }
            }
        }
    }

    PROD_SERVER_API_URL.to_string()
}

fn fetch_current_character_snapshot(
    client: &reqwest::blocking::Client,
) -> Option<CurrentCharacterSnapshot> {
    let token = current_bt_token();
    if token.is_empty() {
        return None;
    }

    let url = format!("{}/account/current-character", resolve_server_api_url());
    let response = client.get(url).header("BT", token).send().ok()?;
    if !response.status().is_success() {
        return None;
    }

    response.json::<CurrentCharacterSnapshot>().ok()
}

fn format_character_name(snapshot: &CurrentCharacterSnapshot) -> String {
    if snapshot.is_online {
        snapshot
            .character_name
            .clone()
            .unwrap_or_else(|| "Online (name unavailable)".to_string())
    } else {
        "Offline / no active character".to_string()
    }
}

fn format_level_and_class(snapshot: &CurrentCharacterSnapshot) -> String {
    if !snapshot.is_online {
        return "Unavailable".to_string();
    }

    match (snapshot.level, snapshot.class_name.as_deref()) {
        (Some(level), Some(class_name)) if !class_name.trim().is_empty() => {
            format!("Level {} / {}", level, class_name)
        }
        (Some(level), Some(_)) => format!("Level {}", level),
        (Some(level), None) => format!("Level {}", level),
        (None, Some(class_name)) if !class_name.trim().is_empty() => class_name.to_string(),
        (None, None) => "Unavailable".to_string(),
        (None, Some(_)) => "Unavailable".to_string(),
    }
}

fn format_zone(snapshot: &CurrentCharacterSnapshot) -> String {
    if !snapshot.is_online {
        return "Offline".to_string();
    }

    match (&snapshot.zone_name, snapshot.zone_id) {
        (Some(zone_name), Some(zone_id)) => format!("{} ({})", zone_name, zone_id),
        (Some(zone_name), None) => zone_name.clone(),
        (None, Some(zone_id)) => format!("Zone {}", zone_id),
        (None, None) => "Unavailable".to_string(),
    }
}

fn keyboard_direction(message: u32) -> Option<&'static str> {
    match message {
        0x0100 | 0x0104 => Some("down"),
        0x0101 | 0x0105 => Some("up"),
        _ => None,
    }
}

fn mouse_action_label(message: u32) -> &'static str {
    match message {
        0x0200 => "Moved the mouse",
        0x0201 => "Pressed the left mouse button",
        0x0202 => "Released the left mouse button",
        0x0204 => "Pressed the right mouse button",
        0x0205 => "Released the right mouse button",
        0x0207 => "Pressed the middle mouse button",
        0x0208 => "Released the middle mouse button",
        0x020A => "Scrolled the mouse wheel",
        0x020B => "Pressed an extra mouse button",
        0x020C => "Released an extra mouse button",
        0x020E => "Scrolled the mouse wheel horizontally",
        _ => "Used the mouse",
    }
}

fn virtual_key_name(vk: u32) -> &'static str {
    match vk {
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x10 => "Shift",
        0x11 => "Ctrl",
        0x12 => "Alt",
        0x1B => "Escape",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        0x30 => "0",
        0x31 => "1",
        0x32 => "2",
        0x33 => "3",
        0x34 => "4",
        0x35 => "5",
        0x36 => "6",
        0x37 => "7",
        0x38 => "8",
        0x39 => "9",
        0x41 => "A",
        0x42 => "B",
        0x43 => "C",
        0x44 => "D",
        0x45 => "E",
        0x46 => "F",
        0x47 => "G",
        0x48 => "H",
        0x49 => "I",
        0x4A => "J",
        0x4B => "K",
        0x4C => "L",
        0x4D => "M",
        0x4E => "N",
        0x4F => "O",
        0x50 => "P",
        0x51 => "Q",
        0x52 => "R",
        0x53 => "S",
        0x54 => "T",
        0x55 => "U",
        0x56 => "V",
        0x57 => "W",
        0x58 => "X",
        0x59 => "Y",
        0x5A => "Z",
        0x60 => "Num0",
        0x61 => "Num1",
        0x62 => "Num2",
        0x63 => "Num3",
        0x64 => "Num4",
        0x65 => "Num5",
        0x66 => "Num6",
        0x67 => "Num7",
        0x68 => "Num8",
        0x69 => "Num9",
        0x6A => "Num*",
        0x6B => "Num+",
        0x6D => "Num-",
        0x6E => "Num.",
        0x6F => "Num/",
        0x70 => "F1",
        0x71 => "F2",
        0x72 => "F3",
        0x73 => "F4",
        0x74 => "F5",
        0x75 => "F6",
        0x76 => "F7",
        0x77 => "F8",
        0x78 => "F9",
        0x79 => "F10",
        0x7A => "F11",
        0x7B => "F12",
        _ => "Unknown",
    }
}

fn key_name_from_hook(info: &KBDLLHOOKSTRUCT) -> String {
    let scan_code = if info.scanCode == 0 {
        unsafe { MapVirtualKeyW(info.vkCode, MAPVK_VK_TO_VSC_EX) }
    } else {
        info.scanCode
    };

    let is_extended = info.flags.0 & 0x01 != 0;
    let lparam = (((scan_code & 0xFF) << 16) | if is_extended { 1 << 24 } else { 0 }) as i32;

    let mut buffer = [0u16; 128];
    let written = unsafe { GetKeyNameTextW(lparam, &mut buffer) };

    if written > 0 {
        let key_text = String::from_utf16_lossy(&buffer[..written as usize])
            .trim()
            .to_string();
        if !key_text.is_empty() {
            return key_text;
        }
    }

    let fallback = virtual_key_name(info.vkCode);
    if fallback != "Unknown" {
        return fallback.to_string();
    }

    format!(
        "Unknown(vk=0x{:02X}, sc=0x{:02X}, flags=0x{:X})",
        info.vkCode, scan_code, info.flags.0
    )
}

unsafe extern "system" fn keyboard_hook_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code >= 0 && DAOC_IS_FOREGROUND.load(Ordering::Relaxed) {
        let info = &*(lparam.0 as *const KBDLLHOOKSTRUCT);
        if info.flags.0 & LLKHF_INJECTED != 0 {
            let key_name = key_name_from_hook(info);
            let direction = keyboard_direction(wparam.0 as u32);
            let summary_line = match direction {
                Some("down") => format!("Pressed {key_name}"),
                Some("up") => format!("Released {key_name}"),
                _ => format!("Used key {key_name}"),
            };
            report_injected_input("keyboard", summary_line, Some(key_name), direction);
        }
    }
    CallNextHookEx(None, code, wparam, lparam)
}

unsafe extern "system" fn mouse_hook_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code >= 0 && DAOC_IS_FOREGROUND.load(Ordering::Relaxed) {
        let info = &*(lparam.0 as *const MSLLHOOKSTRUCT);
        if info.flags & LLMHF_INJECTED != 0 {
            let summary_line = format!(
                "{} at screen position ({}, {})",
                mouse_action_label(wparam.0 as u32),
                info.pt.x,
                info.pt.y
            );
            report_injected_input("mouse", summary_line, None, None);
        }
    }
    CallNextHookEx(None, code, wparam, lparam)
}

unsafe extern "system" fn win_event_proc(
    _hook: HWINEVENTHOOK,
    _event: u32,
    hwnd: HWND,
    _id_object: i32,
    _id_child: i32,
    _dw_event_thread: u32,
    _dwms_event_time: u32,
) {
    let mut pid: u32 = 0;
    GetWindowThreadProcessId(hwnd, Some(&mut pid));
    DAOC_IS_FOREGROUND.store(pid == DAOC_PID.load(Ordering::Relaxed), Ordering::Relaxed);
}

/// Start the anti-macro hook thread for the given DAoC PID.
///
/// Blocks until the hooks are confirmed installed (or returns an error
/// immediately if installation fails). The hook thread self-terminates
/// when the DAoC process exits.
pub fn start(daoc_pid: u32, account_name: &str) -> Result<(), &'static str> {
    set_current_account_name(account_name);
    if HOOK_THREAD_RUNNING.swap(true, Ordering::SeqCst) {
        DAOC_PID.store(daoc_pid, Ordering::Relaxed);
        return Ok(());
    }

    DAOC_PID.store(daoc_pid, Ordering::Relaxed);
    ensure_alert_worker();

    // Rendezvous channel: the hook thread sends Ok/Err after installing the
    // hooks, then enters the message loop.  The caller blocks here until
    // that signal arrives.
    let (tx, rx) = mpsc::sync_channel::<Result<(), &'static str>>(0);

    thread::spawn(move || {
        unsafe {
            // Seed the foreground flag in case DAoC is already focused.
            let fg = GetForegroundWindow();
            let mut fg_pid: u32 = 0;
            GetWindowThreadProcessId(fg, Some(&mut fg_pid));
            DAOC_IS_FOREGROUND.store(fg_pid == daoc_pid, Ordering::Relaxed);

            // GetCurrentThreadId must be called on THIS thread before spawning
            // the sub-thread so we can post WM_QUIT back to the message loop.
            let hook_thread_id = GetCurrentThreadId();

            // Sub-thread: wait for DAoC to exit, then wake the message loop.
            thread::spawn(move || {
                match OpenProcess(PROCESS_SYNCHRONIZE, false, daoc_pid) {
                    Ok(handle) => {
                        let _ = WaitForSingleObject(handle, u32::MAX);
                        let _ = CloseHandle(handle);
                    }
                    Err(_) => {} // DAoC already gone — fall through to WM_QUIT
                }
                let _ = PostThreadMessageW(hook_thread_id, WM_QUIT, WPARAM(0), LPARAM(0));
            });

            // Install keyboard hook.
            let kb_hook = match SetWindowsHookExW(WH_KEYBOARD_LL, Some(keyboard_hook_proc), None, 0)
            {
                Ok(h) => h,
                Err(_) => {
                    HOOK_THREAD_RUNNING.store(false, Ordering::SeqCst);
                    let _ = tx.send(Err("failed to install keyboard hook"));
                    return;
                }
            };

            // Install mouse hook.
            let ms_hook = match SetWindowsHookExW(WH_MOUSE_LL, Some(mouse_hook_proc), None, 0) {
                Ok(h) => h,
                Err(_) => {
                    let _ = UnhookWindowsHookEx(kb_hook);
                    HOOK_THREAD_RUNNING.store(false, Ordering::SeqCst);
                    let _ = tx.send(Err("failed to install mouse hook"));
                    return;
                }
            };

            // WinEvent hook to track foreground window changes.
            let ev_hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND,
                EVENT_SYSTEM_FOREGROUND,
                None,
                Some(win_event_proc),
                0,
                0,
                WINEVENT_OUTOFCONTEXT,
            );

            // Signal success — the caller unblocks here.
            let _ = tx.send(Ok(()));

            // Message loop — required to keep LL hooks alive.
            // GetMessageW returns 0 for WM_QUIT and -1 on error; both exit.
            let mut msg = MSG::default();
            loop {
                match GetMessageW(&mut msg, None, 0, 0).0 {
                    0 => break,  // WM_QUIT
                    -1 => break, // error — thread queue invalid
                    _ => {
                        let _ = TranslateMessage(&msg);
                        DispatchMessageW(&msg);
                    }
                }
            }

            // Clean up hooks before the thread exits.
            let _ = UnhookWindowsHookEx(kb_hook);
            let _ = UnhookWindowsHookEx(ms_hook);
            let _ = UnhookWinEvent(ev_hook);

            // Reset statics so a subsequent game launch starts fresh.
            DAOC_PID.store(0, Ordering::Relaxed);
            DAOC_IS_FOREGROUND.store(false, Ordering::Relaxed);
            HOOK_THREAD_RUNNING.store(false, Ordering::SeqCst);
        }
    });

    rx.recv()
        .map_err(|_| "hook thread terminated unexpectedly")?
}
