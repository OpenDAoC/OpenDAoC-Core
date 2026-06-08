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
    let delete_url = format!("https://{}/delete.json", domain);
    log::info!("Fetching delete manifest from {}", delete_url);

    let response = reqwest::get(&delete_url).await?;
    if response.status() == reqwest::StatusCode::NOT_FOUND {
        log::info!("[Updater] No delete.json found. Skipping file deletion step.");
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
    let http_url = format!("https://{}/client.json", domain);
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

    // Save client.json from the HTTP response directly — it self-references its own hash
    // so it can never pass QUIC verification. Write the authoritative HTTP copy to disk.
    let client_json_path = game_path.join("client.json");
    match fs::write(&client_json_path, &json_bytes) {
        Ok(_) => log::info!("[Updater] Saved client.json to {:?}", client_json_path),
        Err(e) => log::error!(
            "[Updater] Failed to save client.json to {:?}: {}",
            client_json_path,
            e
        ),
    }
    let mut downloads_needed: Vec<FileHashInfo> = Vec::new();
    let mut file_count = 0;
    for (path_str, info) in server_files_map.iter() {
        // Skip client.json — already written from the HTTP response above
        if path_str == "client.json" {
            continue;
        }
        let local_path = game_path.join(path_str);
        if local_path.exists() {
            match hash_file(&local_path) {
                Ok(local_hash) if local_hash == info.hash => {}
                _ => {
                    log::info!(
                        "File '{}' is outdated or corrupt. Queuing for download.",
                        path_str
                    );
                    downloads_needed.push(info.clone());
                    file_count + 1;
                }
            }
        } else {
            log::info!("File '{}' is missing. Queuing for download.", path_str);
            downloads_needed.push(info.clone());
        }
    }

    if downloads_needed.is_empty() {
        log::info!("All files are up to date. Nothing to do.");
        return Ok(());
    }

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

        // let mut download_futures = Vec::new();
        // for (path, size) in downloads_needed {
        //     let future = download_file_quic(&connection, path, size);
        //     download_futures.push(future);
        // }

        // let results = futures::future::join_all(download_futures).await;
        // let mut failed_downloads = 0;
        // for result in results {
        //     if let Err(e) = result {
        //         log::error!("A file download failed: {}", e);
        //         failed_downloads += 1;
        //     }
        // }

        // if failed_downloads > 0 {
        //     return Err(anyhow!("{} files failed to download.", failed_downloads));
        // }

        // log::info!("All necessary files have been downloaded successfully.");
        // Ok(())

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
                Ok((_, Ok(true))) => { /* Success */ }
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

    log::info!("All necessary files have been downloaded successfully.");
    Ok(())
}
