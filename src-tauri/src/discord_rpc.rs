use discord_rich_presence::{activity, DiscordIpc, DiscordIpcClient};
use std::sync::{Mutex, OnceLock};
use std::time::{SystemTime, UNIX_EPOCH};

const DISCORD_CLIENT_ID: &str = "1516218666679533678";

static DISCORD_RPC_CLIENT: OnceLock<Mutex<Option<DiscordIpcClient>>> = OnceLock::new();

fn rpc_client_slot() -> &'static Mutex<Option<DiscordIpcClient>> {
    DISCORD_RPC_CLIENT.get_or_init(|| Mutex::new(None))
}


pub fn init_discord_rpc() {
    if DISCORD_CLIENT_ID.trim().is_empty() {
        log::warn!("[DiscordRPC] No Discord client ID configured yet.");
        return;
    }

    let mut client_guard = match rpc_client_slot().lock() {
        Ok(guard) => guard,
        Err(err) => {
            log::error!("[DiscordRPC] Failed to lock RPC client: {}", err);
            return;
        }
    };

    if client_guard.is_some() {
        return;
    }

    let mut client = DiscordIpcClient::new(DISCORD_CLIENT_ID);
    match client.connect() {
        Ok(()) => {
            log::info!("[DiscordRPC] Connected to Discord IPC.");
            *client_guard = Some(client);
        }
        Err(err) => {
            // Discord not running should never block the launcher.
            log::warn!("[DiscordRPC] Could not connect to Discord: {}", err);
        }
    }
}

// Call this right after the game process has started successfully.
pub fn set_discord_playing() {
    init_discord_rpc();

    let mut client_guard = match rpc_client_slot().lock() {
        Ok(guard) => guard,
        Err(err) => {
            log::error!("[DiscordRPC] Failed to lock RPC client: {}", err);
            return;
        }
    };

    let Some(client) = client_guard.as_mut() else {
        return;
    };

    let start_timestamp_ms = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|duration| duration.as_millis() as i64)
        .unwrap_or(0);

    let activity = activity::Activity::new()
        .details("https://blackthorn-daoc.com/")
        .details_url("https://blackthorn-daoc.com/")
        .timestamps(activity::Timestamps::new().start(start_timestamp_ms))
        .state("Dark Age of Camelot Freeshard")
        .assets(
            activity::Assets::new()
                .large_image("server-logo")
                .large_text("Blackthorn DAoC"),
        )
        .party(activity::Party::new().id("blackthorn-daoc").size([0, 0]));

    if let Err(err) = client.set_activity(activity) {
        log::warn!("[DiscordRPC] Failed to set activity: {}", err);
    }
}

// Call this when the game closes or when the launcher exits.
pub fn clear_discord_rpc() {
    let mut client_guard = match rpc_client_slot().lock() {
        Ok(guard) => guard,
        Err(err) => {
            log::error!("[DiscordRPC] Failed to lock RPC client: {}", err);
            return;
        }
    };

    let Some(client) = client_guard.as_mut() else {
        return;
    };

    if let Err(err) = client.clear_activity() {
        log::warn!("[DiscordRPC] Failed to clear activity: {}", err);
    }

    if let Err(err) = client.close() {
        log::warn!("[DiscordRPC] Failed to close Discord IPC cleanly: {}", err);
    }

    *client_guard = None;
    log::info!("[DiscordRPC] Presence cleared and IPC connection closed.");
}
