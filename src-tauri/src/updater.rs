use crate::commands::get_config;
use crate::hash::hash_file;
use crate::{Config, ConfigState, APP_HANDLE};
use anyhow::{anyhow, Result};
use flate2::read::ZlibDecoder;
use futures::future::join_all;
use proto::crypto::rustls::QuicClientConfig;
use quick_xml::events::{BytesStart, Event};
use quick_xml::Reader;
use rustls::RootCertStore;
use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs::{self, File};
use std::io::{Read, Write};
use std::net::{IpAddr, Ipv4Addr, SocketAddr, ToSocketAddrs};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::Duration;
use tauri::ipc::Channel;
use tauri::State;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::time::timeout;
use url::Url;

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
    Stage {
        stage: String,
    },
    Started {
        file: String,
        file_number: usize,
        total: usize,
        content_length: u64,
        stage: String,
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
const LIVE_HASH_CACHE_PATH: &str = ".bt_live_hash_cache.json";
const LIVE_PRODUCT_MANIFEST_URL: &str =
    "http://patch.daoc.broadsword.com:1380/daocpatch/live/daoc/manifest/daoc-live.prod";
const LIVE_STAGE_NAME: &str = "Installing";
const BLACKTHORN_STAGE_NAME: &str = "Patching";
const UPDATE_CONNECT_TIMEOUT: Duration = Duration::from_secs(15);
const UPDATE_READ_TIMEOUT: Duration = Duration::from_secs(30);
const UPDATE_REQUEST_TIMEOUT: Duration = Duration::from_secs(300);

fn update_http_client() -> Result<reqwest::Client> {
    Ok(reqwest::Client::builder()
        .connect_timeout(UPDATE_CONNECT_TIMEOUT)
        .read_timeout(UPDATE_READ_TIMEOUT)
        .timeout(UPDATE_REQUEST_TIMEOUT)
        .redirect(reqwest::redirect::Policy::limited(5))
        .build()?)
}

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

#[derive(Debug, Clone)]
struct LiveFileInfo {
    path: String,
    uncompressed_size: u64,
    compressed_size: u64,
    compressed: bool,
    timestamp: Option<u64>,
}

#[derive(Debug, Clone)]
struct LivePackage {
    rpath: String,
    manifest_name: String,
}

#[derive(Debug, Clone)]
struct LiveProduct {
    manifest_repo: Url,
    file_repo: Url,
    packages: Vec<LivePackage>,
}

#[derive(Serialize, Deserialize, Debug, Clone)]
struct LiveHashCacheEntry {
    size: u64,
    mtime_ms: u128,
    uncompressed_size: u64,
    compressed_size: u64,
    timestamp: Option<u64>,
    #[serde(default)]
    hash: String,
}

fn xml_attribute(element: &BytesStart<'_>, name: &[u8]) -> Option<String> {
    element
        .attributes()
        .with_checks(false)
        .flatten()
        .find_map(|attribute| {
            if attribute.key.as_ref() != name {
                return None;
            }

            // quick-xml exposes the encoded attribute value. Decode entities
            // such as &amp; before using the value for hashing and URLs.
            attribute.unescape_value().ok().map(|value| value.into_owned())
        })
}

fn parse_hex_attribute(
    element: &BytesStart<'_>,
    name: &[u8],
    path: &str,
    required: bool,
) -> Result<Option<u64>> {
    let Some(value) = xml_attribute(element, name) else {
        if required {
            return Err(anyhow!("Live manifest entry '{}' is missing {:?}", path, name));
        }
        return Ok(None);
    };

    u64::from_str_radix(&value, 16)
        .map(Some)
        .map_err(|error| anyhow!("Invalid live manifest value '{}' for '{}': {}", value, path, error))
}

fn parse_live_product_manifest(bytes: &[u8]) -> Result<LiveProduct> {
    let mut reader = Reader::from_reader(bytes);
    reader.config_mut().trim_text(true);
    let mut buffer = Vec::new();
    let mut repository_kind: Option<&'static str> = None;
    let mut stage_name: Option<String> = None;
    let mut package: Option<(LivePackage, bool)> = None;
    let mut packages = Vec::new();
    let mut manifest_repo = None;
    let mut file_repo = None;

    loop {
        match reader.read_event_into(&mut buffer)? {
            Event::Start(element) => match element.name().as_ref() {
                b"manifestrepos" => repository_kind = Some("manifest"),
                b"filerepos" => repository_kind = Some("files"),
                b"stage" => stage_name = xml_attribute(&element, b"name"),
                b"package" => {
                    let rpath = xml_attribute(&element, b"rpath")
                        .ok_or_else(|| anyhow!("Live product manifest package is missing rpath"))?;
                    package = Some((
                        LivePackage {
                            rpath,
                            // The package's actual manifest filename is
                            // supplied by its child <manifest n="...">.
                            // Official DAoC products currently use pkg.mft.
                            manifest_name: "pkg.mft".to_string(),
                        },
                        stage_name.as_deref() == Some("deleted"),
                    ));
                }
                b"manifest" => {
                    if let Some((current_package, _)) = package.as_mut() {
                        if let Some(name) = xml_attribute(&element, b"n") {
                            current_package.manifest_name = name;
                        }
                    }
                }
                _ => {}
            },
            Event::Empty(element) => match element.name().as_ref() {
                b"repo" => {
                    let url = xml_attribute(&element, b"url")
                        .ok_or_else(|| anyhow!("Live product manifest repository is missing url"))?;
                    match repository_kind {
                        Some("manifest") => manifest_repo = Some(Url::parse(&url)?),
                        Some("files") => file_repo = Some(Url::parse(&url)?),
                        _ => {}
                    }
                }
                b"manifest" => {
                    if let Some((current_package, _)) = package.as_mut() {
                        if let Some(name) = xml_attribute(&element, b"n") {
                            current_package.manifest_name = name;
                        }
                    }
                }
                _ => {}
            },
            Event::End(element) => match element.name().as_ref() {
                b"manifestrepos" | b"filerepos" => repository_kind = None,
                b"stage" => stage_name = None,
                b"package" => {
                    if let Some((current_package, is_deleted)) = package.take() {
                        if !is_deleted {
                            packages.push(current_package);
                        }
                    }
                }
                _ => {}
            },
            Event::Eof => break,
            _ => {}
        }
        buffer.clear();
    }

    Ok(LiveProduct {
        manifest_repo: manifest_repo.ok_or_else(|| anyhow!("Live product manifest has no manifest repository"))?,
        file_repo: file_repo.ok_or_else(|| anyhow!("Live product manifest has no file repository"))?,
        packages,
    })
}

fn parse_live_file_manifest(bytes: &[u8]) -> Result<Vec<LiveFileInfo>> {
    let mut reader = Reader::from_reader(bytes);
    reader.config_mut().trim_text(true);
    let mut buffer = Vec::new();
    let mut files = Vec::new();
    let mut current_file: Option<LiveFileInfo> = None;

    loop {
        match reader.read_event_into(&mut buffer)? {
            Event::Start(element) if element.name().as_ref() == b"f" => {
                let path = xml_attribute(&element, b"n")
                    .ok_or_else(|| anyhow!("Live file manifest entry is missing its path"))?;
                ensure_relative_manifest_path(&path)?;
                let uncompressed_size = parse_hex_attribute(&element, b"ul", &path, true)?.unwrap();
                let compressed_size = parse_hex_attribute(&element, b"cl", &path, false)?
                    .unwrap_or(uncompressed_size);
                current_file = Some(LiveFileInfo {
                    path,
                    uncompressed_size,
                    compressed_size,
                    compressed: xml_attribute(&element, b"ct").as_deref() == Some("1"),
                    timestamp: parse_hex_attribute(&element, b"t", "live file", false)?,
                });
            }
            Event::Empty(element) if element.name().as_ref() == b"f" => {
                let path = xml_attribute(&element, b"n")
                    .ok_or_else(|| anyhow!("Live file manifest entry is missing its path"))?;
                ensure_relative_manifest_path(&path)?;
                let uncompressed_size = parse_hex_attribute(&element, b"ul", &path, true)?.unwrap();
                let compressed_size = parse_hex_attribute(&element, b"cl", &path, false)?
                    .unwrap_or(uncompressed_size);
                files.push(LiveFileInfo {
                    path,
                    uncompressed_size,
                    compressed_size,
                    compressed: xml_attribute(&element, b"ct").as_deref() == Some("1"),
                    timestamp: parse_hex_attribute(&element, b"t", "live file", false)?,
                });
            }
            Event::End(element) if element.name().as_ref() == b"f" => {
                if let Some(file) = current_file.take() {
                    files.push(file);
                }
            }
            Event::Eof => break,
            _ => {}
        }
        buffer.clear();
    }

    Ok(files)
}

fn parse_live_package_manifest(bytes: &[u8]) -> Result<Vec<String>> {
    let mut reader = Reader::from_reader(bytes);
    reader.config_mut().trim_text(true);
    let mut buffer = Vec::new();
    let mut manifests = Vec::new();

    loop {
        match reader.read_event_into(&mut buffer)? {
            Event::Start(element) | Event::Empty(element)
                if element.name().as_ref() == b"manifest" =>
            {
                if let Some(name) = xml_attribute(&element, b"n") {
                    manifests.push(name);
                }
            }
            Event::Eof => break,
            _ => {}
        }
        buffer.clear();
    }

    if manifests.is_empty() {
        return Err(anyhow!(
            "Live package manifest does not list any subordinate manifests"
        ));
    }

    Ok(manifests)
}

fn decode_live_manifest(bytes: &[u8], url: &Url) -> Result<Vec<u8>> {
    let mut decoder = ZlibDecoder::new(bytes);
    let mut decoded = Vec::new();
    decoder.read_to_end(&mut decoded).map_err(|error| {
        anyhow!(
            "Failed to decompress live manifest '{}': {}",
            url,
            error
        )
    })?;
    Ok(decoded)
}

async fn fetch_live_manifest(client: &reqwest::Client, url: Url) -> Result<Vec<u8>> {
    log::info!("[LiveUpdater] Fetching live manifest from {}", url);
    let response = client.get(url.clone()).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!("Live manifest '{}' returned HTTP {}", url, response.status()));
    }
    let bytes = response.bytes().await?;
    log::info!(
        "[LiveUpdater] Received live manifest from {} ({} bytes)",
        url,
        bytes.len()
    );
    let first_content_byte = bytes.iter().find(|byte| !byte.is_ascii_whitespace());
    if first_content_byte == Some(&b'<') {
        Ok(bytes.to_vec())
    } else {
        decode_live_manifest(&bytes, &url)
    }
}

async fn fetch_blackthorn_manifest(
    client: &reqwest::Client,
) -> Result<HashMap<String, FileHashInfo>> {
    let url = format!("https://{}/{}", "client.blackthorn-daoc.com", CLIENT_MANIFEST_PATH);
    log::info!("Fetching Blackthorn file hash list from {}", url);
    let response = client.get(&url).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Failed to fetch Blackthorn hash list: HTTP Status {}",
            response.status()
        ));
    }
    let body = response.bytes().await?;
    log::info!(
        "Received Blackthorn file hash list ({} bytes)",
        body.len()
    );
    let hashes: Vec<FileHashInfo> = serde_json::from_slice(&body)?;
    log::info!(
        "Parsed Blackthorn file hash list ({} entries)",
        hashes.len()
    );
    Ok(hashes
        .into_iter()
        .map(|info| (info.path.clone(), info))
        .collect())
}

fn load_live_hash_cache(game_path: &Path) -> HashMap<String, LiveHashCacheEntry> {
    match fs::read(game_path.join(LIVE_HASH_CACHE_PATH)) {
        Ok(bytes) => serde_json::from_slice(&bytes).unwrap_or_else(|error| {
            log::warn!("[LiveUpdater] live hash cache unreadable, rebuilding: {}", error);
            HashMap::new()
        }),
        Err(_) => HashMap::new(),
    }
}

fn save_live_hash_cache(game_path: &Path, cache: &HashMap<String, LiveHashCacheEntry>) {
    match serde_json::to_vec(cache) {
        Ok(bytes) => {
            if let Err(error) = fs::write(game_path.join(LIVE_HASH_CACHE_PATH), bytes) {
                log::warn!("[LiveUpdater] failed to write live hash cache: {}", error);
            }
        }
        Err(error) => log::warn!("[LiveUpdater] failed to serialize live hash cache: {}", error),
    }
}

fn mythic_file_hash(path: &str) -> (u32, u32) {
    let bytes = path.as_bytes();
    let mut ebx = 0xDEADBEEFu32.wrapping_add(bytes.len() as u32);
    let mut ecx = ebx;
    let mut esi = ebx;
    let mut index = 0usize;

    while index + 12 < bytes.len() {
        ebx = ebx.wrapping_add(u32::from_le_bytes([
            bytes[index + 8],
            bytes[index + 9],
            bytes[index + 10],
            bytes[index + 11],
        ]));
        ecx = ecx.wrapping_add(u32::from_le_bytes([
            bytes[index + 4],
            bytes[index + 5],
            bytes[index + 6],
            bytes[index + 7],
        ]));
        esi = esi
            .wrapping_sub(ebx)
            .wrapping_add(u32::from_le_bytes([
                bytes[index],
                bytes[index + 1],
                bytes[index + 2],
                bytes[index + 3],
            ]));
        esi ^= ebx >> 28;
        esi ^= ebx.wrapping_shl(4);

        ebx = ebx.wrapping_add(ecx);
        ecx = ecx.wrapping_sub(esi);
        ecx ^= esi >> 26;
        ecx ^= esi.wrapping_shl(6);

        esi = esi.wrapping_add(ebx);
        ebx = ebx.wrapping_sub(ecx);
        ebx ^= ecx >> 24;
        ebx ^= ecx.wrapping_shl(8);

        ecx = ecx.wrapping_add(esi);
        esi = esi.wrapping_sub(ebx);
        esi ^= ebx >> 16;
        esi ^= ebx.wrapping_shl(16);

        ebx = ebx.wrapping_add(ecx);
        ecx = ecx.wrapping_sub(esi);
        ecx ^= esi.wrapping_shl(19);
        ecx ^= esi >> 13;

        esi = esi.wrapping_add(ebx);
        ebx = ebx.wrapping_sub(ecx);
        ebx ^= ecx >> 28;
        ebx ^= ecx.wrapping_shl(4);
        ecx = ecx.wrapping_add(esi);
        index += 12;
    }

    let remaining = &bytes[index..];
    if !remaining.is_empty() {
        let mut tail = [0u8; 12];
        tail[..remaining.len()].copy_from_slice(remaining);
        if remaining.len() >= 9 {
            ebx = ebx.wrapping_add(u32::from_le_bytes([
                tail[8], tail[9], tail[10], tail[11],
            ]));
        }
        if remaining.len() >= 5 {
            ecx = ecx.wrapping_add(u32::from_le_bytes([
                tail[4], tail[5], tail[6], tail[7],
            ]));
        }
        esi = esi.wrapping_add(u32::from_le_bytes([
            tail[0], tail[1], tail[2], tail[3],
        ]));
    }

    let mut edx = (ecx >> 18) ^ ecx.wrapping_shl(14);
    ebx = (ebx ^ ecx).wrapping_sub(edx);
    let mut eax = (ebx >> 21) ^ ebx.wrapping_shl(11);
    edx = (ebx ^ esi).wrapping_sub(eax);
    eax = edx.wrapping_shl(25) ^ (edx >> 7);
    ecx = (ecx ^ edx).wrapping_sub(eax);
    eax = (ecx >> 16) ^ ecx.wrapping_shl(16);
    ebx = (ebx ^ ecx).wrapping_sub(eax);

    let first_hash = ebx;
    let edi = (first_hash >> 28) ^ first_hash.wrapping_shl(4);
    esi = (first_hash ^ edx).wrapping_sub(edi);
    edx = (esi >> 18) ^ esi.wrapping_shl(14);
    ecx = (ecx ^ esi).wrapping_sub(edx);
    edx = ecx.wrapping_shl(24) ^ (ecx >> 8);
    eax = (first_hash ^ ecx).wrapping_sub(edx);

    (eax, ecx)
}

fn live_file_url(file_repo: &Url, rpath: &str, path: &str) -> Result<Url> {
    // The DAoC CDN hashes the canonical lowercase manifest path. The MFT
    // preserves display casing, so hashing the raw name would produce 404s
    // for entries such as items/B_Shield_LBlock.NIF.
    let canonical_path = path.to_ascii_lowercase();
    let (first_hash, second_hash) = mythic_file_hash(&canonical_path);
    let remote_name = format!("{:08x}{:08x}", first_hash, second_hash);
    Ok(file_repo.join(&format!("{}/unpacked/{}", rpath, remote_name))?)
}

fn is_live_cache_entry_current(
    entry: &LiveHashCacheEntry,
    file: &LiveFileInfo,
    size: u64,
    mtime_ms: u128,
) -> bool {
    entry.size == size
        && entry.mtime_ms == mtime_ms
        && entry.uncompressed_size == file.uncompressed_size
        && entry.compressed_size == file.compressed_size
        && entry.timestamp == file.timestamp
}

async fn download_live_file(
    client: &reqwest::Client,
    file_repo: &Url,
    package: &LivePackage,
    file: &LiveFileInfo,
    local_path: &Path,
    file_number: usize,
    total: usize,
    on_event: &Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let url = live_file_url(file_repo, &package.rpath, &file.path)?;
    log::info!("[LiveUpdater] downloading '{}' from {}", file.path, url);
    on_event.send(ClientFileDownloadEvent::Started {
        file: file.path.clone(),
        file_number,
        total,
        content_length: file.uncompressed_size,
        stage: LIVE_STAGE_NAME.to_string(),
    });

    let response = client.get(url.clone()).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Live file '{}' returned HTTP {}",
            file.path,
            response.status()
        ));
    }
    let payload = response.bytes().await?;
    if payload.len() as u64 != file.compressed_size {
        return Err(anyhow!(
            "Live file '{}' compressed size mismatch: expected {}, received {}",
            file.path,
            file.compressed_size,
            payload.len()
        ));
    }

    let parent = local_path
        .parent()
        .ok_or_else(|| anyhow!("Live file '{}' has no parent directory", file.path))?;
    fs::create_dir_all(parent)?;
    let mut temporary = tempfile::NamedTempFile::new_in(parent)?;
    if file.compressed {
        let mut decoder = ZlibDecoder::new(payload.as_ref());
        std::io::copy(&mut decoder, temporary.as_file_mut())?;
    } else {
        temporary.as_file_mut().write_all(&payload)?;
    }
    temporary.as_file_mut().flush()?;
    temporary.as_file_mut().sync_all()?;

    let written_size = temporary.as_file().metadata()?.len();
    if written_size != file.uncompressed_size {
        return Err(anyhow!(
            "Live file '{}' uncompressed size mismatch: expected {}, wrote {}",
            file.path,
            file.uncompressed_size,
            written_size
        ));
    }

    if local_path.exists() {
        fs::remove_file(local_path)?;
    }
    temporary
        .persist(local_path)
        .map_err(|error| anyhow!("Failed to install live file '{}': {}", file.path, error))?;
    on_event.send(ClientFileDownloadEvent::Progress {
        downloaded: file.uncompressed_size,
    });
    on_event.send(ClientFileDownloadEvent::Finished { success: true });
    Ok(())
}

pub async fn start_live_client_update(
    game_path: &Path,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let _ = on_event.send(ClientFileDownloadEvent::Stage {
        stage: LIVE_STAGE_NAME.to_string(),
    });
    let client = update_http_client()?;
    let blackthorn_files = fetch_blackthorn_manifest(&client).await?;
    let product_url = Url::parse(LIVE_PRODUCT_MANIFEST_URL)?;
    log::info!(
        "[LiveUpdater] Fetching official live product manifest from {}",
        product_url
    );
    let product_bytes = {
        let response = client.get(product_url.clone()).send().await?;
        if !response.status().is_success() {
            return Err(anyhow!(
                "Live product manifest returned HTTP {}",
                response.status()
            ));
        }
        let bytes = response.bytes().await?;
        log::info!(
            "[LiveUpdater] Received official live product manifest ({} bytes)",
            bytes.len()
        );
        bytes
    };
    let product = parse_live_product_manifest(&product_bytes)?;
    log::info!(
        "[LiveUpdater] Live product manifest parsed: {} packages, manifest repository {}, file repository {}",
        product.packages.len(),
        product.manifest_repo,
        product.file_repo
    );
    let mut live_files_by_path: HashMap<String, (LivePackage, LiveFileInfo)> = HashMap::new();
    for package in &product.packages {
        let package_url = product
            .manifest_repo
            .join(&format!("{}/{}", package.rpath, package.manifest_name))?;
        log::info!(
            "[LiveUpdater] Reading package manifest '{}'",
            package_url
        );
        let package_bytes = fetch_live_manifest(&client, package_url.clone()).await?;
        let subordinate_manifests = parse_live_package_manifest(&package_bytes).map_err(|error| {
            anyhow!(
                "Failed to parse live package manifest '{}': {}",
                package_url,
                error
            )
        })?;
        for manifest_name in subordinate_manifests {
            let file_manifest_url = product
                .manifest_repo
                .join(&format!("{}/{}", package.rpath, manifest_name))?;
            let file_manifest_bytes =
                fetch_live_manifest(&client, file_manifest_url.clone()).await?;
            let files = parse_live_file_manifest(&file_manifest_bytes).map_err(|error| {
                anyhow!(
                    "Failed to parse live file manifest '{}': {}",
                    file_manifest_url,
                    error
                )
            })?;
            log::info!(
                "[LiveUpdater] Parsed {} live file entries from {}",
                files.len(),
                file_manifest_url
            );
            for file in files {
                live_files_by_path.insert(file.path.clone(), (package.clone(), file));
            }
        }
    }

    fs::create_dir_all(game_path)?;
    let old_cache = load_live_hash_cache(game_path);
    let mut new_cache = HashMap::new();
    let mut downloads = Vec::new();
    for (path, (package, file)) in live_files_by_path {
        if blackthorn_files.contains_key(&path) {
            log::debug!(
                "[LiveUpdater] '{}' is owned by the Blackthorn manifest; leaving it for stage two",
                path
            );
            continue;
        }

        let local_path = game_path.join(ensure_relative_manifest_path(&path)?);
        let current_stat = file_stat_key(&local_path);
        let current_cache = current_stat.and_then(|(size, mtime_ms)| {
            old_cache
                .get(&path)
                .filter(|entry| is_live_cache_entry_current(entry, &file, size, mtime_ms))
                .cloned()
        });

        if let Some(entry) = current_cache {
            new_cache.insert(path.clone(), entry);
            continue;
        }

        // The official MFT exposes sizes and timestamps, but not a normal
        // SHA/BLAKE3 digest. A file without a cache entry is therefore not
        // trusted merely because its byte count happens to match: fetch it
        // from the live repository and validate the returned payload.

        downloads.push((package, file));
    }

    log::info!(
        "[LiveUpdater] parsed {} live files; {} need synchronization",
        new_cache.len() + downloads.len(),
        downloads.len()
    );
    save_live_hash_cache(game_path, &new_cache);

    for (index, (package, file)) in downloads.iter().enumerate() {
        if let Err(error) = download_live_file(
            &client,
            &product.file_repo,
            package,
            file,
            &game_path.join(ensure_relative_manifest_path(&file.path)?),
            index + 1,
            downloads.len(),
            &on_event,
        )
        .await
        {
            let _ = on_event.send(ClientFileDownloadEvent::Finished { success: false });
            return Err(error);
        }

        let local_path = game_path.join(ensure_relative_manifest_path(&file.path)?);
        if let Some((size, mtime_ms)) = file_stat_key(&local_path) {
            new_cache.insert(
                file.path.clone(),
                LiveHashCacheEntry {
                    size,
                    mtime_ms,
                    uncompressed_size: file.uncompressed_size,
                    compressed_size: file.compressed_size,
                    timestamp: file.timestamp,
                    hash: hash_file(&local_path)?,
                },
            );
        }
    }
    save_live_hash_cache(game_path, &new_cache);
    Ok(())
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

async fn fetch_delete_manifest(
    client: &reqwest::Client,
    domain: &str,
) -> Result<DeleteManifest> {
    let delete_url = format!("https://{}/{}", domain, DELETE_MANIFEST_PATH);
    log::info!("Fetching delete manifest from {}", delete_url);

    let response = client.get(&delete_url).send().await?;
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
    let relative_path = ensure_relative_manifest_path(&path)?;

    recv.read_exact(&mut len_buf).await?;
    let size = u64::from_be_bytes(len_buf);

    log::info!("Receiving file: {} ({} bytes)", path, size);
    on_event.send(ClientFileDownloadEvent::Started {
        file: path.clone(),
        file_number: file_number,
        total: total,
        content_length: size,
        stage: BLACKTHORN_STAGE_NAME.to_string(),
    });
    let local_path = PathBuf::from(sync_dir).join(relative_path);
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
    let server_hash = &server_files_map
        .get(&path)
        .ok_or_else(|| anyhow!("Server sent an unlisted file '{}'.", path))?
        .hash;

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

    let domain = "client.blackthorn-daoc.com";
    let _ = on_event.send(ClientFileDownloadEvent::Stage {
        stage: BLACKTHORN_STAGE_NAME.to_string(),
    });
    let client = update_http_client()?;
    let server_files_map = Arc::new(fetch_blackthorn_manifest(&client).await?);
    let conf = get_config(state.clone());
    log::info!(
        "Successfully fetched and parsed {} file entries.",
        server_files_map.len()
    );

    fs::create_dir_all(conf.game_path.clone())?;
    let game_path = PathBuf::from(&conf.game_path);

    let delete_manifest = fetch_delete_manifest(&client, domain).await?;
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

#[cfg(test)]
mod tests {
    use super::{
        live_file_url, mythic_file_hash, parse_live_file_manifest,
        parse_live_package_manifest, parse_live_product_manifest,
    };
    use url::Url;

    #[test]
    fn mythic_hash_matches_the_live_game_dll_path() {
        assert_eq!(mythic_file_hash("game.dll"), (0x0a3974a4, 0x04406bd3));
    }

    #[test]
    fn live_file_url_uses_the_package_rpath_and_hash_name() {
        let repo = Url::parse(
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/",
        )
        .unwrap();
        let url = live_file_url(&repo, "base", "game.dll").unwrap();
        assert_eq!(
            url.as_str(),
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/0a3974a404406bd3"
        );
    }

    #[test]
    fn live_file_url_hashes_the_canonical_lowercase_path() {
        let repo = Url::parse(
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/",
        )
        .unwrap();
        let url = live_file_url(&repo, "base", "items/B_Shield_LBlock.NIF").unwrap();
        assert_eq!(
            url.as_str(),
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/5961131281c9463b"
        );
    }

    #[test]
    fn live_file_url_hashes_decoded_ampersands() {
        let repo = Url::parse(
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/",
        )
        .unwrap();
        let url = live_file_url(
            &repo,
            "base",
            "effects/sfx_epic_friar_staff&crush.nif",
        )
        .unwrap();
        assert_eq!(
            url.as_str(),
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/c36ae6fd51347317"
        );
    }

    #[test]
    fn package_manifest_resolves_the_unpacked_manifest() {
        let package = br#"
            <MythicMFT>
                <manifest>
                    <manifests>
                        <manifest n="unpacked.mft" ul="933128" ct="1" cl="4a6a18" />
                    </manifests>
                </manifest>
            </MythicMFT>
        "#;

        assert_eq!(
            parse_live_package_manifest(package).unwrap(),
            vec!["unpacked.mft".to_string()]
        );
    }

    #[test]
    fn product_manifest_uses_the_child_package_manifest_name() {
        let product = br#"
            <MythicMFT>
                <product>
                    <manifestrepos>
                        <repo url="http://example.test/manifest/" />
                    </manifestrepos>
                    <filerepos>
                        <repo url="http://example.test/files/" />
                    </filerepos>
                    <stages>
                        <stage name="notes">
                            <packages>
                                <package name="notes" rpath="notes">
                                    <manifest n="pkg.mft" />
                                </package>
                            </packages>
                        </stage>
                    </stages>
                </product>
            </MythicMFT>
        "#;

        let parsed = parse_live_product_manifest(product).unwrap();
        assert_eq!(parsed.packages[0].rpath, "notes");
        assert_eq!(parsed.packages[0].manifest_name, "pkg.mft");
    }

    #[test]
    fn file_manifest_decodes_xml_entities_in_paths() {
        let manifest = br#"
            <MythicMFT>
                <files>
                    <f n="effects/sfx_epic_friar_staff&amp;crush.nif" ul="10" />
                </files>
            </MythicMFT>
        "#;

        assert_eq!(
            parse_live_file_manifest(manifest).unwrap()[0].path,
            "effects/sfx_epic_friar_staff&crush.nif"
        );
    }
}
