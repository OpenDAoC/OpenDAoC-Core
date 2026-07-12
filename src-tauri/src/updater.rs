use crate::commands::get_config;
use crate::hash::hash_file;
use crate::{Config, ConfigState, APP_HANDLE};
use anyhow::{anyhow, Result};
use futures::future::join_all;
use proto::crypto::rustls::QuicClientConfig;
use rustls::RootCertStore;
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs::{self, File};
use std::io::{Read, Write};
use std::net::{IpAddr, Ipv4Addr, SocketAddr, ToSocketAddrs};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use tauri::ipc::Channel;
use tauri::State;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::time::timeout;

#[derive(Deserialize, Debug, Clone)]
struct FileHashInfo {
    path: String,
    hash: String,
    size: u64,
}

#[derive(Deserialize, Debug, Clone, Default)]
struct DeleteManifest {
    #[serde(default)]
    files: Vec<String>,
    #[serde(default)]
    folders: Vec<String>,
}

#[derive(Clone, Serialize)]
#[serde(
    rename_all = "camelCase",
    rename_all_fields = "camelCase",
    tag = "event",
    content = "data"
)]
pub enum ClientFileDownloadEvent {
    Started {
        file: String,
        file_number: usize,
        total: usize,
        content_length: u64,
    },
    Progress {
        downloaded: u64,
    },
    Finished {
        success: bool,
    },
}

const MAX_RETRIES: u8 = 3;
const CLIENT_MANIFEST_PATH: &str = "client.json";
const DELETE_MANIFEST_PATH: &str = "delete.json";
const HASH_CACHE_PATH: &str = ".bt_hash_cache.json";

/// A verified hash for a local file, valid as long as the file's size and
/// mtime are unchanged. Lets the pre-play verify pass skip re-reading file
/// contents for files that haven't been touched since the last check.
#[derive(Serialize, Deserialize, Debug, Clone)]
struct HashCacheEntry {
    size: u64,
    mtime_ms: u128,
    hash: String,
}

fn file_stat_key(path: &Path) -> Option<(u64, u128)> {
    let meta = fs::metadata(path).ok()?;
    if !meta.is_file() {
        return None;
    }
    let mtime_ms = meta
        .modified()
        .ok()?
        .duration_since(std::time::UNIX_EPOCH)
        .ok()?
        .as_millis();
    Some((meta.len(), mtime_ms))
}

fn load_hash_cache(game_path: &Path) -> HashMap<String, HashCacheEntry> {
    match fs::read(game_path.join(HASH_CACHE_PATH)) {
        Ok(bytes) => serde_json::from_slice(&bytes).unwrap_or_else(|e| {
            log::warn!("[Updater] hash cache unreadable, rebuilding: {}", e);
            HashMap::new()
        }),
        Err(_) => HashMap::new(),
    }
}

fn save_hash_cache(game_path: &Path, cache: &HashMap<String, HashCacheEntry>) {
    match serde_json::to_vec(cache) {
        Ok(bytes) => {
            if let Err(e) = fs::write(game_path.join(HASH_CACHE_PATH), bytes) {
                log::warn!("[Updater] failed to write hash cache: {}", e);
            }
        }
        Err(e) => log::warn!("[Updater] failed to serialize hash cache: {}", e),
    }
}

fn ensure_relative_manifest_path(path: &str) -> Result<&Path> {
    let candidate = Path::new(path);
    if candidate.is_absolute() {
        return Err(anyhow!("Manifest path '{}' must be relative", path));
    }

    for component in candidate.components() {
        match component {
            std::path::Component::Normal(_) => {}
            _ => {
                return Err(anyhow!(
                    "Manifest path '{}' contains unsupported path components",
                    path
                ));
            }
        }
    }

    Ok(candidate)
}

async fn fetch_delete_manifest(domain: &str) -> Result<DeleteManifest> {
    let delete_url = format!("https://{}/{}", domain, DELETE_MANIFEST_PATH);
    log::info!("Fetching delete manifest from {}", delete_url);

    let response = reqwest::get(&delete_url).await?;
    if response.status() == reqwest::StatusCode::NOT_FOUND {
        log::info!(
            "[Updater] No {} found. Skipping file deletion step.",
            DELETE_MANIFEST_PATH
        );
        return Ok(DeleteManifest::default());
    }

    if !response.status().is_success() {
        return Err(anyhow!(
            "Failed to fetch delete manifest: HTTP Status {}",
            response.status()
        ));
    }

    Ok(serde_json::from_slice(&response.bytes().await?)?)
}

fn apply_delete_manifest(game_path: &Path, manifest: &DeleteManifest) -> Result<()> {
    for relative_path in &manifest.files {
        let relative_path = ensure_relative_manifest_path(relative_path)?;
        let target_path = game_path.join(relative_path);

        if !target_path.exists() {
            log::info!(
                "[Updater] Delete manifest entry not present locally, skipping: {}",
                relative_path.display()
            );
            continue;
        }

        if target_path.is_dir() {
            return Err(anyhow!(
                "Delete manifest entry '{}' resolved to a directory; only files are supported",
                relative_path.display()
            ));
        }

        fs::remove_file(&target_path)?;
        log::info!("[Updater] Deleted '{}'", relative_path.display());

        let mut current = target_path.parent();
        while let Some(dir) = current {
            if dir == game_path {
                break;
            }

            match fs::remove_dir(dir) {
                Ok(_) => current = dir.parent(),
                Err(_) => break,
            }
        }
    }

    for relative_path in &manifest.folders {
        let relative_path = ensure_relative_manifest_path(relative_path)?;
        let target_path = game_path.join(relative_path);

        if !target_path.exists() {
            log::info!(
                "[Updater] Delete manifest folder not present locally, skipping: {}",
                relative_path.display()
            );
            continue;
        }

        if !target_path.is_dir() {
            return Err(anyhow!(
                "Delete manifest folder entry '{}' resolved to a file; expected a directory",
                relative_path.display()
            ));
        }

        fs::remove_dir_all(&target_path)?;
        log::info!(
            "[Updater] Deleted folder '{}' and all contents",
            relative_path.display()
        );

        let mut current = target_path.parent();
        while let Some(dir) = current {
            if dir == game_path {
                break;
            }

            match fs::remove_dir(dir) {
                Ok(_) => current = dir.parent(),
                Err(_) => break,
            }
        }
    }

    Ok(())
}

/// Receives a file, verifies its hash, and sends an ACK back to the server.
/// Returns Ok((path, success_status))
async fn receive_and_verify_file(
    stream: (quinn::SendStream, quinn::RecvStream),
    server_files_map: Arc<HashMap<String, FileHashInfo>>,
    sync_dir: String,
    file_number: usize,
    total: usize,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<(String, bool)> {
    let (mut send, mut recv) = stream;
    log::debug!("got stream for download");
    let mut len_buf = [0u8; 8];
    recv.read_exact(&mut len_buf).await?;
    let path_len = u64::from_be_bytes(len_buf) as usize;

    let mut path_buf = vec![0u8; path_len];
    recv.read_exact(&mut path_buf).await?;
    let path = String::from_utf8(path_buf)?;

    recv.read_exact(&mut len_buf).await?;
    let size = u64::from_be_bytes(len_buf);

    log::info!("Receiving file: {} ({} bytes)", path, size);
    on_event.send(ClientFileDownloadEvent::Started {
        file: path.clone(),
        file_number: file_number,
        total: total,
        content_length: size,
    });
    let local_path = PathBuf::from(sync_dir).join(&path);
    if let Some(parent) = local_path.parent() {
        fs::create_dir_all(parent)?;
    }
    let mut file = File::create(&local_path)?;
    let mut downloaded_bytes = 0;
    while downloaded_bytes < size {
        let chunk = recv
            .read_chunk(8192, true)
            .await?
            .ok_or_else(|| anyhow!("stream closed before all data was received for {}", path))?;
        file.write_all(&chunk.bytes)?;
        downloaded_bytes += chunk.bytes.len() as u64;
        on_event.send(ClientFileDownloadEvent::Progress {
            downloaded: downloaded_bytes,
        });
    }

    let local_hash = hash_file(&local_path)?;
    let server_hash = &server_files_map.get(&path).unwrap().hash;

    if &local_hash == server_hash {
        log::info!("Successfully verified hash for '{}'", path);
        send.write_all(&[1]).await?; // ACK
        send.finish()?;
        on_event.send(ClientFileDownloadEvent::Finished { success: true });
        Ok((path, true))
    } else {
        log::warn!("Hash mismatch for '{}'. Deleting corrupt file.", path);
        fs::remove_file(&local_path)?;
        send.write_all(&[0]).await?; // NACK
        send.finish()?;
        on_event.send(ClientFileDownloadEvent::Finished { success: false });
        Ok((path, false))
    }
}

pub async fn start_client_update(
    state: State<'_, ConfigState>,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    // Ignore error if already installed (e.g. user plays again in same session)
    let _ = rustls::crypto::ring::default_provider().install_default();

    let domain = "client.blackthorn-daoc.com"; // Replace with your domain
    let http_url = format!("https://{}/{}", domain, CLIENT_MANIFEST_PATH);
    log::info!("Fetching file hash list from {}", http_url);
    let response = reqwest::get(&http_url).await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Failed to fetch hash list: HTTP Status {}",
            response.status()
        ));
    }
    let json_bytes = response.bytes().await?;
    let server_hashes: Vec<FileHashInfo> = serde_json::from_slice(&json_bytes)?;
    let server_files_map = Arc::new(
        server_hashes
            .into_iter()
            .map(|info| (info.path.clone(), info))
            .collect::<HashMap<_, _>>(),
    );
    let conf = get_config(state.clone());
    log::info!(
        "Successfully fetched and parsed {} file entries.",
        server_files_map.len()
    );

    fs::create_dir_all(conf.game_path.clone())?;
    let game_path = PathBuf::from(&conf.game_path);

    let delete_manifest = fetch_delete_manifest(domain).await?;
    apply_delete_manifest(&game_path, &delete_manifest)?;

    let old_cache = load_hash_cache(&game_path);
    // Rebuilt from scratch each run so entries for files no longer in the
    // manifest (or deleted via delete.json) drop out automatically.
    let mut new_cache: HashMap<String, HashCacheEntry> = HashMap::new();

    let scan_started = std::time::Instant::now();
    let mut downloads_needed: Vec<FileHashInfo> = Vec::new();
    let mut cache_hits = 0usize;
    let mut files_hashed = 0usize;
    for (path_str, info) in server_files_map.iter() {
        // Manifest files are fetched over HTTP and are not part of the QUIC sync set.
        if path_str == CLIENT_MANIFEST_PATH || path_str == DELETE_MANIFEST_PATH {
            continue;
        }
        let local_path = game_path.join(path_str);
        let Some((size, mtime_ms)) = file_stat_key(&local_path) else {
            log::info!("File '{}' is missing. Queuing for download.", path_str);
            downloads_needed.push(info.clone());
            continue;
        };

        let cached_hash = old_cache
            .get(path_str)
            .filter(|entry| entry.size == size && entry.mtime_ms == mtime_ms)
            .map(|entry| entry.hash.clone());

        let local_hash = match cached_hash {
            Some(hash) => {
                cache_hits += 1;
                hash
            }
            None => match hash_file(&local_path) {
                Ok(hash) => {
                    files_hashed += 1;
                    hash
                }
                Err(e) => {
                    log::warn!(
                        "File '{}' could not be hashed ({}). Queuing for download.",
                        path_str,
                        e
                    );
                    downloads_needed.push(info.clone());
                    continue;
                }
            },
        };

        if local_hash == info.hash {
            new_cache.insert(
                path_str.clone(),
                HashCacheEntry {
                    size,
                    mtime_ms,
                    hash: local_hash,
                },
            );
        } else {
            log::info!(
                "File '{}' is outdated or corrupt. Queuing for download.",
                path_str
            );
            downloads_needed.push(info.clone());
        }
    }
    log::info!(
        "[Updater] verify scan done in {:?}: {} cached, {} hashed, {} to download",
        scan_started.elapsed(),
        cache_hits,
        files_hashed,
        downloads_needed.len()
    );

    // Persist what we verified so far — even if the download phase fails,
    // the next run skips re-hashing everything that already checked out.
    save_hash_cache(&game_path, &new_cache);

    if downloads_needed.is_empty() {
        log::info!("All files are up to date. Nothing to do.");
        return Ok(());
    }
    let downloads_started: Vec<FileHashInfo> = downloads_needed.clone();

    let mut downloads_to_request = downloads_needed;
    for i in 0..=MAX_RETRIES {
        if downloads_to_request.is_empty() {
            break;
        }
        log::info!(
            "Download attempt {}/{}: {} files to sync.",
            i + 1,
            MAX_RETRIES + 1,
            downloads_to_request.len()
        );

        let root_store = RootCertStore {
            roots: webpki_roots::TLS_SERVER_ROOTS.into(),
        };
        let mut crypto = rustls::ClientConfig::builder()
            .with_root_certificates(root_store)
            .with_no_client_auth();

        crypto.alpn_protocols = vec![b"h3".to_vec()];

        let client_config = quinn::ClientConfig::new(Arc::new(QuicClientConfig::try_from(crypto)?));

        let mut endpoint = quinn::Endpoint::client("[::]:0".parse()?)?;
        endpoint.set_default_client_config(client_config);
        let mut sockAddy = "client.blackthorn-daoc.com:443".to_socket_addrs().unwrap();
        let remote_addr = sockAddy.next().unwrap();
        let connecting = match endpoint.connect(remote_addr, domain) {
            Ok(c) => c,
            Err(e) => {
                log::error!(
                    "[Updater] QUIC connect error (attempt {}/{}): {}",
                    i + 1,
                    MAX_RETRIES + 1,
                    e
                );
                break;
            }
        };
        let connection = match timeout(std::time::Duration::from_secs(8), connecting).await {
            Ok(Ok(conn)) => conn,
            Ok(Err(e)) => {
                log::error!(
                    "[Updater] QUIC handshake failed (attempt {}/{}): {}",
                    i + 1,
                    MAX_RETRIES + 1,
                    e
                );
                break;
            }
            Err(_) => {
                log::error!(
                    "[Updater] QUIC connection timed out after 8s (attempt {}/{})",
                    i + 1,
                    MAX_RETRIES + 1
                );
                break;
            }
        };
        log::info!(
            "QUIC connection established to {} via {}",
            domain,
            remote_addr,
        );

        // Send the list of needed files to the server.
        let paths_to_request: Vec<String> = downloads_to_request
            .iter()
            .map(|f| f.path.clone())
            .collect();
        let request_body = serde_json::to_vec(&paths_to_request)?;
        let (mut send, mut recv) = connection.open_bi().await?;
        send.write_all(&request_body).await?;
        send.finish()?;

        let ack = recv.read_u8().await?;
        if ack != 1 {
            return Err(anyhow!("Server rejected file list."));
        }

        let mut download_futures = Vec::new();

        for (file_number, requested_path) in paths_to_request.iter().enumerate() {
            let dir = conf.game_path.clone();
            let connection_clone = connection.clone();
            let total_clone = paths_to_request.len();
            let on_event_clone = on_event.clone();
            let server_files_map_clone = server_files_map.clone();
            let requested_path_clone = requested_path.clone();
            let future = tokio::spawn(async move {
                let result = match connection_clone.accept_bi().await {
                    Ok(stream) => receive_and_verify_file(
                        stream,
                        server_files_map_clone,
                        dir,
                        file_number + 1,
                        total_clone,
                        on_event_clone,
                    )
                    .await
                    .map(|(_, success)| success),
                    Err(e) => Err(e.into()),
                };

                (requested_path_clone, result)
            });
            download_futures.push(future);
        }

        let results = join_all(download_futures).await;
        let mut failed_downloads = Vec::new();
        for result in results {
            match result {
                Ok((_, Ok(true))) => {}
                Ok((path, Ok(false))) => {
                    failed_downloads.push(server_files_map.get(&path).unwrap().clone());
                }
                Ok((path, Err(e))) => {
                    log::error!("A file download failed critically for '{}': {}", path, e);
                    failed_downloads.push(server_files_map.get(&path).unwrap().clone());
                }
                Err(e) => {
                    log::error!("A download task panicked: {}", e);
                }
            }
        }
        downloads_to_request = failed_downloads;
    }

    if !downloads_to_request.is_empty() {
        log::error!(
            "Failed to download {} files after {} retries.",
            downloads_to_request.len(),
            MAX_RETRIES
        );
        return Err(anyhow!("Sync failed."));
    }

    // Every download was hash-verified against the manifest on receipt, so the
    // server hash is now the on-disk hash — cache it against the fresh stat.
    for info in &downloads_started {
        let local_path = game_path.join(&info.path);
        if let Some((size, mtime_ms)) = file_stat_key(&local_path) {
            new_cache.insert(
                info.path.clone(),
                HashCacheEntry {
                    size,
                    mtime_ms,
                    hash: info.hash.clone(),
                },
            );
        }
    }
    save_hash_cache(&game_path, &new_cache);

    log::info!("All necessary files have been downloaded successfully.");
    Ok(())
}
