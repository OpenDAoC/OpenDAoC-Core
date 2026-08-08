use crate::commands::get_config;
use crate::hash::{hash_file, sha256_file};
use crate::{Config, ConfigState, APP_HANDLE};
use anyhow::{anyhow, Result};
use base64::engine::general_purpose::STANDARD as BASE64_STANDARD;
use base64::Engine;
use flate2::read::ZlibDecoder;
use futures::future::join_all;
use futures_util::stream;
use futures_util::StreamExt;
use num_bigint::BigUint;
use proto::crypto::rustls::QuicClientConfig;
use quick_xml::events::{BytesStart, Event};
use quick_xml::Reader;
use rustls::RootCertStore;
use serde::{Deserialize, Serialize};
use sha2::{Digest, Sha256};
use std::collections::{HashMap, HashSet};
use std::fs::{self, File, FileTimes};
use std::io::{Read, Write};
use std::net::{IpAddr, Ipv4Addr, SocketAddr, ToSocketAddrs};
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::{Duration, Instant, UNIX_EPOCH};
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

impl DeleteManifest {
    fn filter(&self) -> DeletePathFilter {
        DeletePathFilter {
            files: self
                .files
                .iter()
                .map(|entry| normalize_manifest_path(entry))
                .collect(),
            folders: self
                .folders
                .iter()
                .map(|entry| normalize_manifest_path(entry))
                .collect(),
        }
    }
}

#[derive(Debug, Clone, Default)]
struct DeletePathFilter {
    files: HashSet<String>,
    folders: Vec<String>,
}

impl DeletePathFilter {
    fn contains_path(&self, path: &str) -> bool {
        let normalized_path = normalize_manifest_path(path);
        self.files.contains(&normalized_path)
            || self.folders.iter().any(|folder| {
                normalized_path == *folder
                    || (normalized_path.starts_with(folder)
                        && normalized_path.as_bytes().get(folder.len()) == Some(&b'/'))
            })
    }
}

fn normalize_manifest_path(path: &str) -> String {
    path.replace('\\', "/")
        .trim_matches('/')
        .to_ascii_lowercase()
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
const LIVE_SIGNATURE_ID: u32 = 30;
const LIVE_RSA_EXPONENT: u32 = 65_537;
const LIVE_HASH_CACHE_VERSION: u8 = 2;
const LIVE_RSA_MODULUS: [u8; 129] = [
    0x01, 0x8b, 0x52, 0x75, 0x07, 0xaf, 0x2b, 0x28, 0x9c, 0xe9, 0x01, 0x06, 0xc9, 0x93, 0xe3, 0x52,
    0x46, 0x0c, 0x82, 0x8d, 0x43, 0x21, 0xa6, 0x8a, 0x91, 0xc9, 0x18, 0x08, 0xb6, 0x4f, 0xf9, 0xdf,
    0xd8, 0x64, 0xf2, 0xb8, 0xd3, 0xfe, 0x24, 0x2e, 0xda, 0xf2, 0x25, 0x1c, 0xe3, 0x9a, 0xa5, 0xb7,
    0x6b, 0xd3, 0x5e, 0x07, 0xcc, 0x35, 0xc3, 0x58, 0xf7, 0xe6, 0xfc, 0x4b, 0xca, 0x7e, 0x40, 0x04,
    0x30, 0x7c, 0x5a, 0x13, 0x1c, 0x64, 0x91, 0xb3, 0x61, 0xaf, 0xbb, 0xb0, 0x11, 0x6b, 0x4c, 0x9b,
    0x0f, 0x71, 0x4a, 0x74, 0xb6, 0x36, 0xd6, 0xc8, 0x7b, 0xb6, 0xa6, 0x73, 0xa4, 0x7f, 0x81, 0x99,
    0xcc, 0x93, 0xe1, 0xdc, 0xf3, 0x5f, 0x20, 0xf3, 0x68, 0xdf, 0x69, 0xf2, 0xfd, 0x16, 0x1f, 0x8a,
    0x87, 0x3e, 0x83, 0xdb, 0x66, 0x87, 0xc0, 0x01, 0x73, 0xdf, 0x08, 0x90, 0x96, 0x63, 0xff, 0x20,
    0x8d,
];
static LIVE_RSA_MODULUS_BIGUINT: OnceLock<BigUint> = OnceLock::new();
static LIVE_RSA_EXPONENT_BIGUINT: OnceLock<BigUint> = OnceLock::new();
const LIVE_DOWNLOAD_CONCURRENCY: usize = 12;
const UPDATE_CONNECT_TIMEOUT: Duration = Duration::from_secs(15);
const UPDATE_READ_TIMEOUT: Duration = Duration::from_secs(30);
const UPDATE_REQUEST_TIMEOUT: Duration = Duration::from_secs(300);

fn update_http_client() -> Result<reqwest::Client> {
    Ok(reqwest::Client::builder()
        .connect_timeout(UPDATE_CONNECT_TIMEOUT)
        .read_timeout(UPDATE_READ_TIMEOUT)
        .timeout(UPDATE_REQUEST_TIMEOUT)
        .pool_max_idle_per_host(LIVE_DOWNLOAD_CONCURRENCY)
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

/// Camelot compares the manifest's `t` value with the local file's last-write
/// time in seconds. Official DAoC files contain two timestamp conventions in
/// the wild; Camelot accepts an exact match or a one-hour offset between them.
fn live_timestamp_matches(mtime_ms: u128, timestamp: Option<u64>) -> bool {
    let Some(expected_seconds) = timestamp else {
        // Older/metadata-only entries do not carry a timestamp. Keep their
        // normal size-based behavior instead of inventing one.
        return true;
    };

    let actual_seconds = mtime_ms / 1_000;
    let difference = actual_seconds.abs_diff(expected_seconds as u128);
    difference == 0 || difference == 3_600
}

fn set_live_file_timestamp(path: &Path, timestamp: Option<u64>) -> Result<()> {
    let Some(timestamp) = timestamp else {
        return Ok(());
    };

    let file = File::options().write(true).open(path)?;
    let modified = UNIX_EPOCH
        .checked_add(Duration::from_secs(timestamp))
        .ok_or_else(|| {
            anyhow!(
                "Live file timestamp for '{}' is out of range",
                path.display()
            )
        })?;
    file.set_times(FileTimes::new().set_modified(modified))?;
    Ok(())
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
    save_json_cache(
        &game_path.join(HASH_CACHE_PATH),
        cache,
        "[Updater] hash cache",
    );
}

fn save_json_cache<T: Serialize>(path: &Path, value: &T, description: &str) {
    let Some(parent) = path.parent() else {
        log::warn!("{} has no parent directory", description);
        return;
    };

    let bytes = match serde_json::to_vec(value) {
        Ok(bytes) => bytes,
        Err(error) => {
            log::warn!("failed to serialize {}: {}", description, error);
            return;
        }
    };

    let mut temporary = match tempfile::NamedTempFile::new_in(parent) {
        Ok(file) => file,
        Err(error) => {
            log::warn!("failed to create temporary {}: {}", description, error);
            return;
        }
    };

    if let Err(error) = temporary
        .as_file_mut()
        .write_all(&bytes)
        .and_then(|_| temporary.as_file_mut().flush())
        .and_then(|_| temporary.as_file_mut().sync_all())
    {
        log::warn!("failed to write {}: {}", description, error);
        return;
    }

    let temporary_path = temporary.into_temp_path();
    if path.exists() {
        if let Err(error) = fs::remove_file(path) {
            log::warn!("failed to replace {}: {}", description, error);
            return;
        }
    }

    if let Err(error) = fs::rename(&temporary_path, path) {
        log::warn!("failed to install {}: {}", description, error);
    }
}

#[derive(Debug, Clone)]
struct LiveFileInfo {
    path: String,
    uncompressed_size: u64,
    compressed_size: u64,
    compressed: bool,
    timestamp: Option<u64>,
    signature_id: u32,
    signature: Vec<u8>,
    expected_sha256: Option<[u8; 32]>,
}

#[derive(Debug, Clone)]
struct LivePackage {
    rpath: String,
    manifest_name: String,
    verify_unpacked: bool,
}

#[derive(Debug, Clone)]
struct LiveProduct {
    manifest_repo: Url,
    file_repo: Url,
    packages: Vec<LivePackage>,
}

#[derive(Serialize, Deserialize, Debug, Clone)]
struct LiveHashCacheEntry {
    #[serde(default)]
    version: u8,
    size: u64,
    mtime_ms: u128,
    uncompressed_size: u64,
    compressed_size: u64,
    timestamp: Option<u64>,
    #[serde(default)]
    sha256: String,
    #[serde(default)]
    signature_id: u32,
    #[serde(default)]
    signature: String,
}

#[derive(Clone)]
struct DownloadProgress {
    stage: String,
    total: usize,
    file_offset: usize,
}

struct LiveUpdatePlan {
    file_repo: Url,
    new_cache: HashMap<String, LiveHashCacheEntry>,
    downloads: Vec<(LivePackage, LiveFileInfo)>,
}

#[derive(Clone)]
struct LiveManifestSnapshot {
    created_at: Instant,
    file_repo: Url,
    files_by_path: HashMap<String, (LivePackage, LiveFileInfo)>,
}

static LIVE_MANIFEST_CACHE: OnceLock<Mutex<Option<LiveManifestSnapshot>>> = OnceLock::new();
const LIVE_MANIFEST_CACHE_TTL: Duration = Duration::from_secs(30);

struct LiveHashTask {
    path: String,
    package: LivePackage,
    file: LiveFileInfo,
    local_path: PathBuf,
    size: u64,
    mtime_ms: u128,
}

struct BlackthornUpdatePlan {
    game_path: PathBuf,
    server_files_map: Arc<HashMap<String, FileHashInfo>>,
    new_cache: HashMap<String, HashCacheEntry>,
    downloads: Vec<FileHashInfo>,
}

struct BlackthornHashTask {
    path: String,
    info: FileHashInfo,
    local_path: PathBuf,
    size: u64,
    mtime_ms: u128,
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
            attribute
                .unescape_value()
                .ok()
                .map(|value| value.into_owned())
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
            return Err(anyhow!(
                "Live manifest entry '{}' is missing {:?}",
                path,
                name
            ));
        }
        return Ok(None);
    };

    u64::from_str_radix(&value, 16).map(Some).map_err(|error| {
        anyhow!(
            "Invalid live manifest value '{}' for '{}': {}",
            value,
            path,
            error
        )
    })
}

fn parse_decimal_attribute(element: &BytesStart<'_>, name: &[u8], path: &str) -> Result<u32> {
    let value = xml_attribute(element, name)
        .ok_or_else(|| anyhow!("Live manifest entry '{}' is missing {:?}", path, name))?;
    value.parse::<u32>().map_err(|error| {
        anyhow!(
            "Invalid live manifest value '{}' for '{}': {}",
            value,
            path,
            error
        )
    })
}

fn parse_live_signature(element: &BytesStart<'_>, path: &str) -> Result<(u32, Vec<u8>)> {
    let signature_id = parse_decimal_attribute(element, b"id", path)?;
    let encoded = xml_attribute(element, b"v")
        .ok_or_else(|| anyhow!("Live manifest signature for '{}' is missing v", path))?;
    let signature = BASE64_STANDARD
        .decode(encoded.as_bytes())
        .map_err(|error| {
            anyhow!(
                "Live manifest signature for '{}' is not valid Base64: {}",
                path,
                error
            )
        })?;

    if signature.len() < 2 {
        return Err(anyhow!(
            "Live manifest signature for '{}' is too short",
            path
        ));
    }

    let payload_length = u16::from_be_bytes([signature[0], signature[1]]) as usize;
    // The official RSA key is 1025 bits (129 bytes), but Mythic's manifest
    // writer stores the signature integer without leading zero bytes. A
    // valid signature can therefore be shorter than the modulus width.
    if payload_length != signature.len() - 2
        || payload_length == 0
        || payload_length > LIVE_RSA_MODULUS.len()
    {
        return Err(anyhow!(
            "Live manifest signature for '{}' has invalid payload length {}",
            path,
            payload_length
        ));
    }

    Ok((signature_id, signature))
}

fn digest_to_hex(digest: &[u8; 32]) -> String {
    let mut output = String::with_capacity(64);
    for byte in digest {
        use std::fmt::Write as _;
        let _ = write!(output, "{:02x}", byte);
    }
    output
}

fn digest_from_hex(value: &str) -> Option<[u8; 32]> {
    if value.len() != 64 {
        return None;
    }

    let mut digest = [0u8; 32];
    for (index, byte) in digest.iter_mut().enumerate() {
        *byte = u8::from_str_radix(&value[index * 2..index * 2 + 2], 16).ok()?;
    }
    Some(digest)
}

/// Verifies the official Mythic "sig id=30" value.
///
/// Camelot hashes the decompressed file with SHA-256 and applies the embedded
/// 1025-bit public RSA key to the signature payload. The resulting block is
/// the format used by Mythic's verifier: 33 zero bytes, 32 0xff bytes, the
/// SHA-256 digest, and 32 trailing 0xff bytes.
fn recover_live_digest(file: &LiveFileInfo) -> Result<[u8; 32]> {
    if file.signature_id != LIVE_SIGNATURE_ID {
        return Err(anyhow!(
            "Live file '{}' uses unsupported signature id {}",
            file.path,
            file.signature_id
        ));
    }

    if file.signature.len() < 2 {
        return Err(anyhow!(
            "Live file '{}' has a truncated signature",
            file.path
        ));
    }
    let payload_length = u16::from_be_bytes([file.signature[0], file.signature[1]]) as usize;
    let payload = &file.signature[2..];
    if payload_length != payload.len()
        || payload.is_empty()
        || payload.len() > LIVE_RSA_MODULUS.len()
    {
        return Err(anyhow!(
            "Live file '{}' has an invalid signature payload",
            file.path
        ));
    }

    let modulus =
        LIVE_RSA_MODULUS_BIGUINT.get_or_init(|| BigUint::from_bytes_be(&LIVE_RSA_MODULUS));
    let signature = BigUint::from_bytes_be(payload);
    if &signature >= modulus {
        return Err(anyhow!(
            "Live file '{}' has a signature outside the RSA modulus",
            file.path
        ));
    }

    let exponent = LIVE_RSA_EXPONENT_BIGUINT.get_or_init(|| BigUint::from(LIVE_RSA_EXPONENT));
    let recovered = signature.modpow(exponent, modulus);
    let recovered_bytes = recovered.to_bytes_be();
    if recovered_bytes.len() > LIVE_RSA_MODULUS.len() {
        return Err(anyhow!(
            "Live file '{}' has an oversized recovered signature",
            file.path
        ));
    }

    let mut block = [0u8; LIVE_RSA_MODULUS.len()];
    block[LIVE_RSA_MODULUS.len() - recovered_bytes.len()..].copy_from_slice(&recovered_bytes);
    if block[..33].iter().any(|byte| *byte != 0)
        || block[33..65].iter().any(|byte| *byte != 0xff)
        || block[97..].iter().any(|byte| *byte != 0xff)
    {
        return Err(anyhow!(
            "Live file '{}' has an invalid RSA signature block",
            file.path
        ));
    }

    Ok(block[65..97]
        .try_into()
        .expect("SHA-256 digest has 32 bytes"))
}

fn verify_live_digest(file: &LiveFileInfo, digest: &[u8; 32]) -> Result<()> {
    let expected = match file.expected_sha256 {
        Some(expected) => expected,
        None => recover_live_digest(file)?,
    };
    if expected != *digest {
        return Err(anyhow!(
            "Live file '{}' failed SHA-256 signature verification (expected {}, actual {})",
            file.path,
            digest_to_hex(&expected),
            digest_to_hex(digest)
        ));
    }

    Ok(())
}

fn parse_live_product_manifest(bytes: &[u8]) -> Result<LiveProduct> {
    let mut reader = Reader::from_reader(bytes);
    reader.config_mut().trim_text(true);
    let mut buffer = Vec::new();
    let mut repository_kind: Option<&'static str> = None;
    let mut stage_name: Option<String> = None;
    let mut stage_verify_unpacked = true;
    let mut package: Option<(LivePackage, bool)> = None;
    let mut packages = Vec::new();
    let mut manifest_repo = None;
    let mut file_repo = None;

    loop {
        match reader.read_event_into(&mut buffer)? {
            Event::Start(element) => match element.name().as_ref() {
                b"manifestrepos" => repository_kind = Some("manifest"),
                b"filerepos" => repository_kind = Some("files"),
                b"stage" => {
                    stage_name = xml_attribute(&element, b"name");
                    stage_verify_unpacked = xml_attribute(&element, b"verifyunpacked")
                        .map(|value| value != "0")
                        .unwrap_or(true);
                }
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
                            verify_unpacked: stage_verify_unpacked,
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
                    let url = xml_attribute(&element, b"url").ok_or_else(|| {
                        anyhow!("Live product manifest repository is missing url")
                    })?;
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
                b"stage" => {
                    stage_name = None;
                    stage_verify_unpacked = true;
                }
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
        manifest_repo: manifest_repo
            .ok_or_else(|| anyhow!("Live product manifest has no manifest repository"))?,
        file_repo: file_repo
            .ok_or_else(|| anyhow!("Live product manifest has no file repository"))?,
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
                    signature_id: 0,
                    signature: Vec::new(),
                    expected_sha256: None,
                });
            }
            Event::Empty(element) if element.name().as_ref() == b"f" => {
                let path = xml_attribute(&element, b"n")
                    .ok_or_else(|| anyhow!("Live file manifest entry is missing its path"))?;
                ensure_relative_manifest_path(&path)?;
                let uncompressed_size = parse_hex_attribute(&element, b"ul", &path, true)?.unwrap();
                let compressed_size = parse_hex_attribute(&element, b"cl", &path, false)?
                    .unwrap_or(uncompressed_size);
                let file = LiveFileInfo {
                    path,
                    uncompressed_size,
                    compressed_size,
                    compressed: xml_attribute(&element, b"ct").as_deref() == Some("1"),
                    timestamp: parse_hex_attribute(&element, b"t", "live file", false)?,
                    signature_id: 0,
                    signature: Vec::new(),
                    expected_sha256: None,
                };
                return Err(anyhow!(
                    "Live manifest entry '{}' has no nested signature",
                    file.path
                ));
            }
            Event::Start(element) if element.name().as_ref() == b"sig" => {
                let file = current_file.as_mut().ok_or_else(|| {
                    anyhow!("Live manifest signature is not nested inside a file entry")
                })?;
                let (signature_id, signature) = parse_live_signature(&element, &file.path)?;
                file.signature_id = signature_id;
                file.signature = signature;
            }
            Event::Empty(element) if element.name().as_ref() == b"sig" => {
                let file = current_file.as_mut().ok_or_else(|| {
                    anyhow!("Live manifest signature is not nested inside a file entry")
                })?;
                let (signature_id, signature) = parse_live_signature(&element, &file.path)?;
                file.signature_id = signature_id;
                file.signature = signature;
            }
            Event::End(element) if element.name().as_ref() == b"f" => {
                if let Some(file) = current_file.take() {
                    if file.signature.is_empty() {
                        return Err(anyhow!(
                            "Live manifest entry '{}' has no signature",
                            file.path
                        ));
                    }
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
    decoder
        .read_to_end(&mut decoded)
        .map_err(|error| anyhow!("Failed to decompress live manifest '{}': {}", url, error))?;
    Ok(decoded)
}

async fn fetch_live_manifest(client: &reqwest::Client, url: Url) -> Result<Vec<u8>> {
    log::info!("[LiveUpdater] Fetching live manifest from {}", url);
    let response = client.get(url.clone()).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Live manifest '{}' returned HTTP {}",
            url,
            response.status()
        ));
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
    let url = format!(
        "https://{}/{}",
        "client.blackthorn-daoc.com", CLIENT_MANIFEST_PATH
    );
    log::info!("Fetching Blackthorn file hash list from {}", url);
    let response = client.get(&url).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Failed to fetch Blackthorn hash list: HTTP Status {}",
            response.status()
        ));
    }
    let body = response.bytes().await?;
    log::info!("Received Blackthorn file hash list ({} bytes)", body.len());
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
            log::warn!(
                "[LiveUpdater] live hash cache unreadable, rebuilding: {}",
                error
            );
            HashMap::new()
        }),
        Err(_) => HashMap::new(),
    }
}

fn save_live_hash_cache(game_path: &Path, cache: &HashMap<String, LiveHashCacheEntry>) {
    save_json_cache(
        &game_path.join(LIVE_HASH_CACHE_PATH),
        cache,
        "[LiveUpdater] live hash cache",
    );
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
        esi = esi.wrapping_sub(ebx).wrapping_add(u32::from_le_bytes([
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
            ebx = ebx.wrapping_add(u32::from_le_bytes([tail[8], tail[9], tail[10], tail[11]]));
        }
        if remaining.len() >= 5 {
            ecx = ecx.wrapping_add(u32::from_le_bytes([tail[4], tail[5], tail[6], tail[7]]));
        }
        esi = esi.wrapping_add(u32::from_le_bytes([tail[0], tail[1], tail[2], tail[3]]));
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
    entry.version == LIVE_HASH_CACHE_VERSION
        && entry.size == size
        && entry.mtime_ms == mtime_ms
        && entry.uncompressed_size == file.uncompressed_size
        && entry.compressed_size == file.compressed_size
        && entry.timestamp == file.timestamp
        && entry.signature_id == file.signature_id
        && entry.signature == BASE64_STANDARD.encode(&file.signature)
        && entry.sha256.len() == 64
}

fn live_cache_entry_digest(
    entry: &LiveHashCacheEntry,
    file: &LiveFileInfo,
    size: u64,
    mtime_ms: u128,
) -> Option<[u8; 32]> {
    if !is_live_cache_entry_current(entry, file, size, mtime_ms) {
        return None;
    }

    let digest = digest_from_hex(&entry.sha256)?;
    verify_live_digest(file, &digest).ok()?;
    Some(digest)
}

async fn download_live_file(
    client: &reqwest::Client,
    file_repo: &Url,
    package: &LivePackage,
    file: &LiveFileInfo,
    local_path: &Path,
    file_number: usize,
    progress: &DownloadProgress,
    on_event: &Channel<ClientFileDownloadEvent>,
) -> Result<[u8; 32]> {
    let url = live_file_url(file_repo, &package.rpath, &file.path)?;
    log::debug!("[LiveUpdater] downloading '{}' from {}", file.path, url);
    let _ = on_event.send(ClientFileDownloadEvent::Started {
        file: file.path.clone(),
        file_number: progress.file_offset + file_number,
        total: progress.total,
        content_length: file.uncompressed_size,
        stage: progress.stage.clone(),
    });

    let response = client.get(url.clone()).send().await?;
    if !response.status().is_success() {
        return Err(anyhow!(
            "Live file '{}' returned HTTP {}",
            file.path,
            response.status()
        ));
    }

    let parent = local_path
        .parent()
        .ok_or_else(|| anyhow!("Live file '{}' has no parent directory", file.path))?;
    fs::create_dir_all(parent)?;
    let mut temporary = tempfile::NamedTempFile::new_in(parent)?;

    let digest = if file.compressed {
        // Keep the compressed representation on disk while it is decompressed
        // so a large patch file never has to be held in memory.
        let mut compressed = tempfile::NamedTempFile::new_in(parent)?;
        let received = stream_response_to_file(response, compressed.as_file_mut()).await?;
        if received != file.compressed_size {
            return Err(anyhow!(
                "Live file '{}' compressed size mismatch: expected {}, received {}",
                file.path,
                file.compressed_size,
                received
            ));
        }
        compressed.as_file_mut().flush()?;
        let compressed_file = File::open(compressed.path())?;
        let mut decoder = ZlibDecoder::new(compressed_file);
        copy_and_hash(
            &mut decoder,
            temporary.as_file_mut(),
            file.uncompressed_size,
        )?
    } else {
        let (received, digest) =
            stream_response_to_file_and_hash(response, temporary.as_file_mut()).await?;
        if received != file.compressed_size {
            return Err(anyhow!(
                "Live file '{}' file size mismatch: expected {}, received {}",
                file.path,
                file.compressed_size,
                received
            ));
        }
        if received != file.uncompressed_size {
            return Err(anyhow!(
                "Live file '{}' uncompressed size mismatch: expected {}, received {}",
                file.path,
                file.uncompressed_size,
                received
            ));
        }
        digest
    };

    temporary.as_file_mut().flush()?;

    if package.verify_unpacked {
        verify_live_digest(file, &digest)?;
    } else {
        log::debug!(
            "[LiveUpdater] '{}' uses verifyunpacked=0; accepted CDN payload after size validation",
            file.path
        );
    }

    if local_path.exists() {
        fs::remove_file(local_path)?;
    }
    temporary
        .persist(local_path)
        .map_err(|error| anyhow!("Failed to install live file '{}': {}", file.path, error))?;
    set_live_file_timestamp(local_path, file.timestamp).map_err(|error| {
        anyhow!(
            "Failed to set the official modification time for live file '{}': {}",
            file.path,
            error
        )
    })?;
    let _ = on_event.send(ClientFileDownloadEvent::Finished { success: true });
    Ok(digest)
}

async fn stream_response_to_file(response: reqwest::Response, output: &mut File) -> Result<u64> {
    let mut received = 0u64;
    let mut stream = response.bytes_stream();
    while let Some(chunk) = stream.next().await {
        let chunk = chunk?;
        output.write_all(&chunk)?;
        received = received
            .checked_add(chunk.len() as u64)
            .ok_or_else(|| anyhow!("Live download size overflow"))?;
    }
    Ok(received)
}

async fn stream_response_to_file_and_hash(
    response: reqwest::Response,
    output: &mut File,
) -> Result<(u64, [u8; 32])> {
    let mut received = 0u64;
    let mut hasher = Sha256::new();
    let mut stream = response.bytes_stream();
    while let Some(chunk) = stream.next().await {
        let chunk = chunk?;
        output.write_all(&chunk)?;
        hasher.update(&chunk);
        received = received
            .checked_add(chunk.len() as u64)
            .ok_or_else(|| anyhow!("Live download size overflow"))?;
    }
    Ok((received, hasher.finalize().into()))
}

fn copy_and_hash<R: Read, W: Write>(
    reader: &mut R,
    writer: &mut W,
    expected_size: u64,
) -> Result<[u8; 32]> {
    let mut hasher = Sha256::new();
    let mut buffer = [0u8; 64 * 1024];
    let mut written = 0u64;
    loop {
        let bytes_read = reader.read(&mut buffer)?;
        if bytes_read == 0 {
            break;
        }
        written = written
            .checked_add(bytes_read as u64)
            .ok_or_else(|| anyhow!("Live file size overflow"))?;
        if written > expected_size {
            return Err(anyhow!(
                "Live file decompressed beyond expected size {}",
                expected_size
            ));
        }
        writer.write_all(&buffer[..bytes_read])?;
        hasher.update(&buffer[..bytes_read]);
    }
    if written != expected_size {
        return Err(anyhow!(
            "Live file uncompressed size mismatch: expected {}, wrote {}",
            expected_size,
            written
        ));
    }
    Ok(hasher.finalize().into())
}

async fn fetch_live_product(client: &reqwest::Client) -> Result<LiveProduct> {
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
    Ok(product)
}

async fn collect_live_files_from_product(
    client: &reqwest::Client,
    product: &LiveProduct,
) -> Result<(Url, HashMap<String, (LivePackage, LiveFileInfo)>)> {
    let mut live_files_by_path: HashMap<String, (LivePackage, LiveFileInfo)> = HashMap::new();
    for package in &product.packages {
        let package_url = product
            .manifest_repo
            .join(&format!("{}/{}", package.rpath, package.manifest_name))?;
        log::info!("[LiveUpdater] Reading package manifest '{}'", package_url);
        let package_bytes = fetch_live_manifest(client, package_url.clone()).await?;
        let subordinate_manifests =
            parse_live_package_manifest(&package_bytes).map_err(|error| {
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
                fetch_live_manifest(client, file_manifest_url.clone()).await?;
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
            for mut file in files {
                if package.verify_unpacked {
                    file.expected_sha256 = Some(recover_live_digest(&file).map_err(|error| {
                        anyhow!(
                            "Live file '{}' has an invalid official signature: {}",
                            file.path,
                            error
                        )
                    })?);
                }
                live_files_by_path.insert(file.path.clone(), (package.clone(), file));
            }
        }
    }

    Ok((product.file_repo.clone(), live_files_by_path))
}

fn exclude_blackthorn_overlaps(
    mut live_files_by_path: HashMap<String, (LivePackage, LiveFileInfo)>,
    blackthorn_files: &HashMap<String, FileHashInfo>,
    delete_filter: &DeletePathFilter,
) -> HashMap<String, (LivePackage, LiveFileInfo)> {
    // The Blackthorn manifest owns its overlapping paths. Windows paths are
    // case-insensitive, so normalize both manifests before excluding them.
    // Those files are deliberately left for stage two.
    let blackthorn_paths: HashSet<String> = blackthorn_files
        .keys()
        .map(|path| path.to_ascii_lowercase())
        .collect();
    live_files_by_path.retain(|path, _| {
        !blackthorn_paths.contains(&path.to_ascii_lowercase()) && !delete_filter.contains_path(path)
    });
    live_files_by_path
}

fn cached_live_manifest(
    product: &LiveProduct,
) -> Option<(Url, HashMap<String, (LivePackage, LiveFileInfo)>)> {
    let cache = LIVE_MANIFEST_CACHE.get_or_init(|| Mutex::new(None));
    let snapshot = cache.lock().ok()?.as_ref()?.clone();
    if snapshot.created_at.elapsed() > LIVE_MANIFEST_CACHE_TTL
        || snapshot.file_repo != product.file_repo
    {
        return None;
    }

    Some((snapshot.file_repo, snapshot.files_by_path))
}

fn cache_live_manifest(
    file_repo: Url,
    files_by_path: &HashMap<String, (LivePackage, LiveFileInfo)>,
) {
    let cache = LIVE_MANIFEST_CACHE.get_or_init(|| Mutex::new(None));
    if let Ok(mut snapshot) = cache.lock() {
        *snapshot = Some(LiveManifestSnapshot {
            created_at: Instant::now(),
            file_repo,
            files_by_path: files_by_path.clone(),
        });
    }
}

async fn get_live_files_from_product(
    client: &reqwest::Client,
    product: &LiveProduct,
    blackthorn_files: &HashMap<String, FileHashInfo>,
    delete_filter: &DeletePathFilter,
) -> Result<(Url, HashMap<String, (LivePackage, LiveFileInfo)>)> {
    if let Some(cached) = cached_live_manifest(product) {
        log::info!("[LiveUpdater] Reusing live manifest parsed earlier in this launcher session");
        return Ok((
            cached.0,
            exclude_blackthorn_overlaps(cached.1, blackthorn_files, delete_filter),
        ));
    }

    let (file_repo, files_by_path) = collect_live_files_from_product(client, product).await?;
    cache_live_manifest(file_repo.clone(), &files_by_path);
    Ok((
        file_repo,
        exclude_blackthorn_overlaps(files_by_path, blackthorn_files, delete_filter),
    ))
}

fn live_hash_worker_count(task_count: usize) -> usize {
    if task_count == 0 {
        return 0;
    }

    let available = std::thread::available_parallelism()
        .map(|parallelism| parallelism.get())
        .unwrap_or(2);
    task_count.min(available.clamp(1, 4))
}

fn log_live_preflight_detail(detail: String, detail_count: &mut usize) {
    const DETAIL_LIMIT: usize = 20;

    if *detail_count < DETAIL_LIMIT {
        log::info!("[LiveUpdater] {}", detail);
    } else if *detail_count == DETAIL_LIMIT {
        log::info!(
            "[LiveUpdater] Additional live preflight file details are available at debug log level"
        );
    }
    *detail_count += 1;
}

fn log_blackthorn_scan_detail(detail: String, detail_count: &mut usize) {
    const DETAIL_LIMIT: usize = 20;

    if *detail_count < DETAIL_LIMIT {
        log::info!("[Updater] {}", detail);
    } else if *detail_count == DETAIL_LIMIT {
        log::info!("[Updater] Additional Blackthorn scan details are available at debug log level");
    }
    *detail_count += 1;
}

fn build_live_sync_plan(
    game_path: &Path,
    old_cache: &HashMap<String, LiveHashCacheEntry>,
    live_files_by_path: HashMap<String, (LivePackage, LiveFileInfo)>,
) -> Result<(
    usize,
    usize,
    HashMap<String, LiveHashCacheEntry>,
    Vec<(LivePackage, LiveFileInfo)>,
)> {
    let mut new_cache = HashMap::new();
    let mut downloads = Vec::new();
    let mut present_files = 0;
    let total_files = live_files_by_path.len();
    let mut cache_hits = 0usize;
    let mut files_hashed = 0usize;
    let mut detail_logs = 0usize;
    let mut hash_tasks = Vec::new();
    for (path, (package, file)) in live_files_by_path {
        let local_path = game_path.join(ensure_relative_manifest_path(&path)?);
        let current_stat = file_stat_key(&local_path);

        if !package.verify_unpacked {
            // The official product marks these packages verifyunpacked=0,
            // which means Camelot uses its quick unpacked-file check: path,
            // length, and manifest last-write timestamp. The timestamp check
            // is important because an edited file can keep the same name and
            // length while still needing to be restored.
            match current_stat {
                Some((size, mtime_ms))
                    if size == file.uncompressed_size
                        && live_timestamp_matches(mtime_ms, file.timestamp) =>
                {
                    present_files += 1;
                }
                Some((size, _mtime_ms)) => {
                    present_files += 1;
                    let reason = if size != file.uncompressed_size {
                        format!(
                            "unexpected size (expected {}, found {})",
                            file.uncompressed_size, size
                        )
                    } else if file.timestamp.is_some() {
                        "different modification time".to_string()
                    } else {
                        "failed quick file check".to_string()
                    };
                    log_live_preflight_detail(
                        format!("File '{}' has {}. Queuing for download.", path, reason),
                        &mut detail_logs,
                    );
                    downloads.push((package, file));
                }
                None => {
                    log_live_preflight_detail(
                        format!("File '{}' is missing. Queuing for download.", path),
                        &mut detail_logs,
                    );
                    downloads.push((package, file));
                }
            }
            continue;
        }

        if current_stat.is_some() {
            present_files += 1;
        }
        let verified_digest = current_stat.and_then(|(size, mtime_ms)| {
            old_cache
                .get(&path)
                .and_then(|entry| live_cache_entry_digest(entry, &file, size, mtime_ms))
        });

        let digest = match verified_digest {
            Some(digest) => {
                cache_hits += 1;
                digest
            }
            None => {
                let Some((size, mtime_ms)) = current_stat else {
                    log_live_preflight_detail(
                        format!("File '{}' is missing. Queuing for download.", path),
                        &mut detail_logs,
                    );
                    downloads.push((package, file));
                    continue;
                };

                hash_tasks.push(LiveHashTask {
                    path,
                    package,
                    file,
                    local_path,
                    size,
                    mtime_ms,
                });
                continue;
            }
        };

        new_cache.insert(
            path,
            LiveHashCacheEntry {
                version: LIVE_HASH_CACHE_VERSION,
                size: current_stat
                    .map(|(size, _)| size)
                    .unwrap_or(file.uncompressed_size),
                mtime_ms: current_stat
                    .map(|(_, mtime_ms)| mtime_ms)
                    .unwrap_or_default(),
                uncompressed_size: file.uncompressed_size,
                compressed_size: file.compressed_size,
                timestamp: file.timestamp,
                sha256: digest_to_hex(&digest),
                signature_id: file.signature_id,
                signature: BASE64_STANDARD.encode(&file.signature),
            },
        );
    }

    let worker_count = live_hash_worker_count(hash_tasks.len());
    if worker_count > 0 {
        log::info!(
            "[LiveUpdater] Hashing {} uncached live files with {} workers",
            hash_tasks.len(),
            worker_count
        );

        let chunk_size = (hash_tasks.len() + worker_count - 1) / worker_count;
        let hash_results = std::thread::scope(|scope| {
            let mut handles = Vec::with_capacity(worker_count);
            for chunk in hash_tasks.chunks(chunk_size) {
                handles.push(scope.spawn(move || {
                    chunk
                        .iter()
                        .map(|task| {
                            sha256_file(&task.local_path).map_err(|error| error.to_string())
                        })
                        .collect::<Vec<_>>()
                }));
            }

            let mut results = Vec::with_capacity(hash_tasks.len());
            for handle in handles {
                let worker_results = handle
                    .join()
                    .map_err(|_| anyhow!("Live hash worker thread panicked"))?;
                results.extend(worker_results);
            }
            Ok::<_, anyhow::Error>(results)
        })?;

        for (task, result) in hash_tasks.into_iter().zip(hash_results) {
            match result {
                Ok(digest) => {
                    files_hashed += 1;
                    if let Err(error) = verify_live_digest(&task.file, &digest) {
                        log_live_preflight_detail(
                            format!(
                                "File '{}' is outdated or corrupt ({}). Queuing for download.",
                                task.path, error
                            ),
                            &mut detail_logs,
                        );
                        downloads.push((task.package, task.file));
                        continue;
                    }

                    new_cache.insert(
                        task.path,
                        LiveHashCacheEntry {
                            version: LIVE_HASH_CACHE_VERSION,
                            size: task.size,
                            mtime_ms: task.mtime_ms,
                            uncompressed_size: task.file.uncompressed_size,
                            compressed_size: task.file.compressed_size,
                            timestamp: task.file.timestamp,
                            sha256: digest_to_hex(&digest),
                            signature_id: task.file.signature_id,
                            signature: BASE64_STANDARD.encode(&task.file.signature),
                        },
                    );
                }
                Err(error) => {
                    log_live_preflight_detail(
                        format!(
                            "File '{}' could not be hashed ({}). Queuing for download.",
                            task.path, error
                        ),
                        &mut detail_logs,
                    );
                    downloads.push((task.package, task.file));
                }
            }
        }
    }

    log::info!(
        "[LiveUpdater] live verification: {} cache hits, {} files hashed, {} downloads ({} present / {} total)",
        cache_hits,
        files_hashed,
        downloads.len(),
        present_files,
        total_files
    );
    Ok((total_files, present_files, new_cache, downloads))
}

async fn prepare_live_client_update(
    client: &reqwest::Client,
    game_path: &Path,
    blackthorn_files: &HashMap<String, FileHashInfo>,
    delete_filter: &DeletePathFilter,
) -> Result<LiveUpdatePlan> {
    let product = fetch_live_product(client).await?;
    let (file_repo, live_files_by_path) =
        get_live_files_from_product(client, &product, blackthorn_files, delete_filter).await?;

    fs::create_dir_all(game_path)?;
    let old_cache = load_live_hash_cache(game_path);
    let verification_path = game_path.to_path_buf();
    let (total_files, _present_files, new_cache, downloads) =
        tokio::task::spawn_blocking(move || {
            build_live_sync_plan(&verification_path, &old_cache, live_files_by_path)
        })
        .await
        .map_err(|error| anyhow!("Live verification worker failed: {}", error))??;

    log::info!(
        "[LiveUpdater] parsed {} live files; {} need synchronization",
        total_files,
        downloads.len()
    );
    Ok(LiveUpdatePlan {
        file_repo,
        new_cache,
        downloads,
    })
}

async fn execute_live_client_update(
    client: &reqwest::Client,
    game_path: &Path,
    plan: LiveUpdatePlan,
    progress: &DownloadProgress,
    on_event: &Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let LiveUpdatePlan {
        file_repo,
        mut new_cache,
        downloads,
    } = plan;
    save_live_hash_cache(game_path, &new_cache);

    if downloads.is_empty() {
        save_live_hash_cache(game_path, &new_cache);
        return Ok(());
    }

    let worker_count = downloads.len().min(LIVE_DOWNLOAD_CONCURRENCY);
    log::info!(
        "[LiveUpdater] downloading {} live files with {} workers",
        downloads.len(),
        worker_count
    );

    let results = stream::iter(downloads.into_iter().enumerate().map(
        |(index, (package, file))| {
            let client = client.clone();
            let file_repo = file_repo.clone();
            let game_path = game_path.to_path_buf();
            let progress = progress.clone();
            let on_event = on_event.clone();

            async move {
                let local_path = match ensure_relative_manifest_path(&file.path) {
                    Ok(relative_path) => game_path.join(relative_path),
                    Err(error) => {
                        let _ = on_event.send(ClientFileDownloadEvent::Finished { success: false });
                        return (file, Err(error));
                    }
                };

                let result = download_live_file(
                    &client,
                    &file_repo,
                    &package,
                    &file,
                    &local_path,
                    index + 1,
                    &progress,
                    &on_event,
                )
                .await;
                if result.is_err() {
                    let _ = on_event.send(ClientFileDownloadEvent::Finished { success: false });
                }
                (file, result)
            }
        },
    ))
    .buffer_unordered(worker_count)
    .collect::<Vec<_>>()
    .await;

    let mut first_error = None;
    for (file, result) in results {
        let digest = match result {
            Ok(digest) => digest,
            Err(error) => {
                if first_error.is_none() {
                    first_error = Some(error);
                }
                continue;
            }
        };

        let local_path = game_path.join(ensure_relative_manifest_path(&file.path)?);
        if let Some((size, mtime_ms)) = file_stat_key(&local_path) {
            new_cache.insert(
                file.path.clone(),
                LiveHashCacheEntry {
                    version: LIVE_HASH_CACHE_VERSION,
                    size,
                    mtime_ms,
                    uncompressed_size: file.uncompressed_size,
                    compressed_size: file.compressed_size,
                    timestamp: file.timestamp,
                    sha256: digest_to_hex(&digest),
                    signature_id: file.signature_id,
                    signature: BASE64_STANDARD.encode(&file.signature),
                },
            );
        }
    }

    if let Some(error) = first_error {
        return Err(error);
    }

    save_live_hash_cache(game_path, &new_cache);
    Ok(())
}

#[derive(Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct LiveClientStatus {
    pub needs_install: bool,
    pub missing_files: usize,
    pub blackthorn_missing_files: usize,
    pub present_files: usize,
    pub total_files: usize,
}

pub async fn check_live_client_status(game_path: &Path) -> Result<LiveClientStatus> {
    fs::create_dir_all(game_path)?;
    let client = update_http_client()?;
    let delete_manifest = fetch_delete_manifest(&client, "client.blackthorn-daoc.com").await?;
    apply_delete_manifest(game_path, &delete_manifest)?;
    let delete_filter = delete_manifest.filter();
    let product = fetch_live_product(&client).await?;
    let blackthorn_files = fetch_blackthorn_manifest(&client).await?;
    let (_, live_files_by_path) =
        get_live_files_from_product(&client, &product, &blackthorn_files, &delete_filter).await?;
    let old_cache = load_live_hash_cache(game_path);
    let verification_path = game_path.to_path_buf();
    let (total_files, present_files, new_cache, downloads) =
        tokio::task::spawn_blocking(move || {
            build_live_sync_plan(&verification_path, &old_cache, live_files_by_path)
        })
        .await
        .map_err(|error| anyhow!("Live verification worker failed: {}", error))??;
    save_live_hash_cache(game_path, &new_cache);

    log::info!(
        "[LiveUpdater] preflight found {} live files, {} present, {} need installation",
        total_files,
        present_files,
        downloads.len()
    );
    let blackthorn_missing_files = tokio::task::spawn_blocking({
        let verification_path = game_path.to_path_buf();
        let blackthorn_files = blackthorn_files.clone();
        let delete_filter = delete_filter.clone();
        move || {
            count_missing_blackthorn_files(&verification_path, &blackthorn_files, &delete_filter)
        }
    })
    .await
    .map_err(|error| anyhow!("Blackthorn presence worker failed: {}", error))??;

    Ok(LiveClientStatus {
        needs_install: !downloads.is_empty() || blackthorn_missing_files > 0,
        missing_files: downloads.len(),
        blackthorn_missing_files,
        present_files,
        total_files,
    })
}

fn ensure_relative_manifest_path(path: &str) -> Result<&Path> {
    let candidate = Path::new(path);
    if candidate.as_os_str().is_empty() {
        return Err(anyhow!("Manifest path must not be empty"));
    }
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

async fn fetch_delete_manifest(client: &reqwest::Client, domain: &str) -> Result<DeleteManifest> {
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
    progress: DownloadProgress,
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

    log::debug!("Receiving file: {} ({} bytes)", path, size);
    let _ = on_event.send(ClientFileDownloadEvent::Started {
        file: path.clone(),
        file_number: progress.file_offset + file_number,
        total: progress.total,
        content_length: size,
        stage: progress.stage,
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
    }

    let local_hash = hash_file(&local_path)?;
    let server_hash = &server_files_map
        .get(&path)
        .ok_or_else(|| anyhow!("Server sent an unlisted file '{}'.", path))?
        .hash;

    if &local_hash == server_hash {
        log::debug!("Successfully verified hash for '{}'", path);
        send.write_all(&[1]).await?; // ACK
        send.finish()?;
        let _ = on_event.send(ClientFileDownloadEvent::Finished { success: true });
        Ok((path, true))
    } else {
        log::warn!("Hash mismatch for '{}'. Deleting corrupt file.", path);
        fs::remove_file(&local_path)?;
        send.write_all(&[0]).await?; // NACK
        send.finish()?;
        let _ = on_event.send(ClientFileDownloadEvent::Finished { success: false });
        Ok((path, false))
    }
}

fn build_blackthorn_sync_plan(
    game_path: &Path,
    server_files_map: &HashMap<String, FileHashInfo>,
    old_cache: &HashMap<String, HashCacheEntry>,
    delete_filter: &DeletePathFilter,
) -> Result<(HashMap<String, HashCacheEntry>, Vec<FileHashInfo>)> {
    let mut new_cache = HashMap::new();
    let mut downloads_needed = Vec::new();
    let mut hash_tasks = Vec::new();
    let mut cache_hits = 0usize;
    let mut files_hashed = 0usize;
    let mut detail_logs = 0usize;

    for (path, info) in server_files_map {
        if path == CLIENT_MANIFEST_PATH
            || path == DELETE_MANIFEST_PATH
            || delete_filter.contains_path(path)
        {
            continue;
        }

        let local_path = game_path.join(ensure_relative_manifest_path(path)?);
        let Some((size, mtime_ms)) = file_stat_key(&local_path) else {
            log_blackthorn_scan_detail(
                format!("File '{}' is missing. Queuing for download.", path),
                &mut detail_logs,
            );
            downloads_needed.push(info.clone());
            continue;
        };

        if let Some(hash) = old_cache
            .get(path)
            .filter(|entry| entry.size == size && entry.mtime_ms == mtime_ms)
            .map(|entry| entry.hash.clone())
        {
            cache_hits += 1;
            if hash == info.hash {
                new_cache.insert(
                    path.clone(),
                    HashCacheEntry {
                        size,
                        mtime_ms,
                        hash,
                    },
                );
            } else {
                log_blackthorn_scan_detail(
                    format!(
                        "File '{}' is outdated or corrupt. Queuing for download.",
                        path
                    ),
                    &mut detail_logs,
                );
                downloads_needed.push(info.clone());
            }
            continue;
        }

        hash_tasks.push(BlackthornHashTask {
            path: path.clone(),
            info: info.clone(),
            local_path,
            size,
            mtime_ms,
        });
    }

    let worker_count = live_hash_worker_count(hash_tasks.len());
    if worker_count > 0 {
        log::info!(
            "[Updater] Hashing {} uncached Blackthorn files with {} workers",
            hash_tasks.len(),
            worker_count
        );
        let chunk_size = (hash_tasks.len() + worker_count - 1) / worker_count;
        let hash_results = std::thread::scope(|scope| {
            let mut handles = Vec::with_capacity(worker_count);
            for chunk in hash_tasks.chunks(chunk_size) {
                handles.push(scope.spawn(move || {
                    chunk
                        .iter()
                        .map(|task| hash_file(&task.local_path).map_err(|error| error.to_string()))
                        .collect::<Vec<_>>()
                }));
            }

            let mut results = Vec::with_capacity(hash_tasks.len());
            for handle in handles {
                let worker_results = handle
                    .join()
                    .map_err(|_| anyhow!("Blackthorn hash worker thread panicked"))?;
                results.extend(worker_results);
            }
            Ok::<_, anyhow::Error>(results)
        })?;

        for (task, result) in hash_tasks.into_iter().zip(hash_results) {
            match result {
                Ok(hash) if hash == task.info.hash => {
                    files_hashed += 1;
                    new_cache.insert(
                        task.path,
                        HashCacheEntry {
                            size: task.size,
                            mtime_ms: task.mtime_ms,
                            hash,
                        },
                    );
                }
                Ok(_) => {
                    files_hashed += 1;
                    log_blackthorn_scan_detail(
                        format!(
                            "File '{}' is outdated or corrupt. Queuing for download.",
                            task.path
                        ),
                        &mut detail_logs,
                    );
                    downloads_needed.push(task.info);
                }
                Err(error) => {
                    log_blackthorn_scan_detail(
                        format!(
                            "File '{}' could not be hashed ({}). Queuing for download.",
                            task.path, error
                        ),
                        &mut detail_logs,
                    );
                    downloads_needed.push(task.info);
                }
            }
        }
    }

    log::info!(
        "[Updater] Blackthorn scan: {} cache hits, {} files hashed, {} to download",
        cache_hits,
        files_hashed,
        downloads_needed.len()
    );
    Ok((new_cache, downloads_needed))
}

fn count_missing_blackthorn_files(
    game_path: &Path,
    server_files_map: &HashMap<String, FileHashInfo>,
    delete_filter: &DeletePathFilter,
) -> Result<usize> {
    let mut missing_files = 0usize;
    let mut detail_logs = 0usize;

    for path in server_files_map.keys() {
        if path == CLIENT_MANIFEST_PATH
            || path == DELETE_MANIFEST_PATH
            || delete_filter.contains_path(path)
        {
            continue;
        }

        let local_path = game_path.join(ensure_relative_manifest_path(path)?);
        if file_stat_key(&local_path).is_none() {
            missing_files += 1;
            log_blackthorn_scan_detail(
                format!("File '{}' is missing. Queuing for download.", path),
                &mut detail_logs,
            );
        }
    }

    log::info!(
        "[Updater] Blackthorn presence preflight: {} missing files",
        missing_files
    );
    Ok(missing_files)
}

async fn prepare_blackthorn_update(
    game_path: &Path,
    server_files_map: Arc<HashMap<String, FileHashInfo>>,
    delete_filter: &DeletePathFilter,
) -> Result<BlackthornUpdatePlan> {
    log::info!(
        "Successfully fetched and parsed {} file entries.",
        server_files_map.len()
    );

    fs::create_dir_all(game_path)?;

    let old_cache = load_hash_cache(game_path);
    let verification_path = game_path.to_path_buf();
    let server_files_for_scan = Arc::clone(&server_files_map);
    let delete_filter_for_scan = delete_filter.clone();
    let (new_cache, downloads_needed) = tokio::task::spawn_blocking(move || {
        build_blackthorn_sync_plan(
            &verification_path,
            &server_files_for_scan,
            &old_cache,
            &delete_filter_for_scan,
        )
    })
    .await
    .map_err(|error| anyhow!("Blackthorn verification worker failed: {}", error))??;
    Ok(BlackthornUpdatePlan {
        game_path: game_path.to_path_buf(),
        server_files_map,
        new_cache,
        downloads: downloads_needed,
    })
}

async fn execute_blackthorn_update(
    plan: BlackthornUpdatePlan,
    progress: &DownloadProgress,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let domain = "client.blackthorn-daoc.com";
    let BlackthornUpdatePlan {
        game_path,
        server_files_map,
        mut new_cache,
        downloads,
    } = plan;
    save_hash_cache(&game_path, &new_cache);

    if downloads.is_empty() {
        return Ok(());
    }
    let downloads_started = downloads.clone();
    let mut downloads_to_request = downloads;
    for i in 0..=MAX_RETRIES {
        if downloads_to_request.is_empty() {
            break;
        }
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
        let mut addresses = "client.blackthorn-daoc.com:443".to_socket_addrs().unwrap();
        let remote_addr = addresses.next().unwrap();
        let connecting = match endpoint.connect(remote_addr, domain) {
            Ok(connection) => connection,
            Err(error) => {
                log::error!("[Installer] QUIC connect failed: {}", error);
                break;
            }
        };
        let connection = match timeout(Duration::from_secs(8), connecting).await {
            Ok(Ok(connection)) => connection,
            Ok(Err(error)) => {
                log::error!("[Installer] QUIC handshake failed: {}", error);
                break;
            }
            Err(_) => {
                log::error!("[Installer] QUIC connection timed out");
                break;
            }
        };

        let paths_to_request: Vec<String> = downloads_to_request
            .iter()
            .map(|file| file.path.clone())
            .collect();
        let request_body = serde_json::to_vec(&paths_to_request)?;
        let (mut send, mut recv) = connection.open_bi().await?;
        send.write_all(&request_body).await?;
        send.finish()?;
        if recv.read_u8().await? != 1 {
            return Err(anyhow!("Server rejected file list."));
        }

        let mut download_futures = Vec::new();
        for (file_number, requested_path) in paths_to_request.iter().enumerate() {
            let connection_clone = connection.clone();
            let on_event_clone = on_event.clone();
            let server_files_map_clone = server_files_map.clone();
            let requested_path_clone = requested_path.clone();
            let progress_clone = progress.clone();
            let dir = game_path.to_string_lossy().to_string();
            download_futures.push(tokio::spawn(async move {
                let result = match connection_clone.accept_bi().await {
                    Ok(stream) => receive_and_verify_file(
                        stream,
                        server_files_map_clone,
                        dir,
                        file_number + 1,
                        progress_clone,
                        on_event_clone,
                    )
                    .await
                    .map(|(_, success)| success),
                    Err(error) => Err(error.into()),
                };
                (requested_path_clone, result)
            }));
        }

        let results = join_all(download_futures).await;
        let mut failed_downloads = Vec::new();
        for result in results {
            match result {
                Ok((_, Ok(true))) => {}
                Ok((path, Ok(false))) | Ok((path, Err(_))) => {
                    if let Some(file) = server_files_map.get(&path) {
                        failed_downloads.push(file.clone());
                    }
                }
                Err(error) => log::error!("[Installer] download task failed: {}", error),
            }
        }
        downloads_to_request = failed_downloads;
        log::info!(
            "[Installer] Blackthorn download attempt {} finished; {} remaining",
            i + 1,
            downloads_to_request.len()
        );
    }

    if !downloads_to_request.is_empty() {
        return Err(anyhow!("Blackthorn sync failed."));
    }

    for info in &downloads_started {
        let local_path = game_path.join(ensure_relative_manifest_path(&info.path)?);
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
    Ok(())
}

pub async fn start_game_install(
    game_path: &Path,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let _ = rustls::crypto::ring::default_provider().install_default();
    let _ = on_event.send(ClientFileDownloadEvent::Stage {
        stage: LIVE_STAGE_NAME.to_string(),
    });
    let client = update_http_client()?;
    let server_files_map = Arc::new(fetch_blackthorn_manifest(&client).await?);
    let delete_manifest = fetch_delete_manifest(&client, "client.blackthorn-daoc.com").await?;
    apply_delete_manifest(game_path, &delete_manifest)?;
    let delete_filter = delete_manifest.filter();
    let live_plan =
        prepare_live_client_update(&client, game_path, &server_files_map, &delete_filter).await?;
    let blackthorn_plan =
        prepare_blackthorn_update(game_path, server_files_map, &delete_filter).await?;
    let total = live_plan.downloads.len() + blackthorn_plan.downloads.len();
    log::info!(
        "[Installer] combined plan: {} live + {} Blackthorn = {} files",
        live_plan.downloads.len(),
        blackthorn_plan.downloads.len(),
        total
    );

    let live_progress = DownloadProgress {
        stage: LIVE_STAGE_NAME.to_string(),
        total,
        file_offset: 0,
    };
    let blackthorn_progress = DownloadProgress {
        stage: LIVE_STAGE_NAME.to_string(),
        total,
        file_offset: live_plan.downloads.len(),
    };
    log::info!(
        "[Installer] starting live and Blackthorn downloads concurrently; their file sets are disjoint"
    );
    let (live_result, blackthorn_result) = tokio::join!(
        execute_live_client_update(&client, game_path, live_plan, &live_progress, &on_event),
        execute_blackthorn_update(blackthorn_plan, &blackthorn_progress, on_event.clone()),
    );
    live_result?;
    blackthorn_result
}

/// Verifies and patches an existing client in the same two stages shown by
/// the launcher: official live files first, then Blackthorn overrides.
///
/// The Blackthorn manifest is fetched once and shared with the live stage so
/// Enter the Realm does not repeat the network request.
pub async fn start_combined_client_update(
    state: State<'_, ConfigState>,
    on_event: Channel<ClientFileDownloadEvent>,
) -> Result<()> {
    let _ = rustls::crypto::ring::default_provider().install_default();
    let config = get_config(state);
    let game_path = PathBuf::from(&config.game_path);
    fs::create_dir_all(&game_path)?;

    let _ = on_event.send(ClientFileDownloadEvent::Stage {
        stage: LIVE_STAGE_NAME.to_string(),
    });
    let client = update_http_client()?;
    let server_files_map = Arc::new(fetch_blackthorn_manifest(&client).await?);
    let delete_manifest = fetch_delete_manifest(&client, "client.blackthorn-daoc.com").await?;
    apply_delete_manifest(&game_path, &delete_manifest)?;
    let delete_filter = delete_manifest.filter();
    let live_plan =
        prepare_live_client_update(&client, &game_path, &server_files_map, &delete_filter).await?;
    let live_progress = DownloadProgress {
        stage: LIVE_STAGE_NAME.to_string(),
        total: live_plan.downloads.len(),
        file_offset: 0,
    };
    execute_live_client_update(&client, &game_path, live_plan, &live_progress, &on_event).await?;

    let _ = on_event.send(ClientFileDownloadEvent::Stage {
        stage: BLACKTHORN_STAGE_NAME.to_string(),
    });
    let blackthorn_plan =
        prepare_blackthorn_update(&game_path, server_files_map, &delete_filter).await?;
    let blackthorn_progress = DownloadProgress {
        stage: BLACKTHORN_STAGE_NAME.to_string(),
        total: blackthorn_plan.downloads.len(),
        file_offset: 0,
    };
    execute_blackthorn_update(blackthorn_plan, &blackthorn_progress, on_event).await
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
    let delete_filter = delete_manifest.filter();

    let old_cache = load_hash_cache(&game_path);
    // Rebuilt from scratch each run so entries for files no longer in the
    // manifest (or deleted via delete.json) drop out automatically.
    let verification_path = game_path.clone();
    let server_files_for_scan = Arc::clone(&server_files_map);
    let delete_filter_for_scan = delete_filter.clone();
    let (mut new_cache, downloads_needed) = tokio::task::spawn_blocking(move || {
        build_blackthorn_sync_plan(
            &verification_path,
            &server_files_for_scan,
            &old_cache,
            &delete_filter_for_scan,
        )
    })
    .await
    .map_err(|error| anyhow!("Blackthorn verification worker failed: {}", error))??;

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
            let progress = DownloadProgress {
                stage: BLACKTHORN_STAGE_NAME.to_string(),
                total: total_clone,
                file_offset: 0,
            };
            let future = tokio::spawn(async move {
                let result = match connection_clone.accept_bi().await {
                    Ok(stream) => receive_and_verify_file(
                        stream,
                        server_files_map_clone,
                        dir,
                        file_number + 1,
                        progress,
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
        build_blackthorn_sync_plan, build_live_sync_plan, count_missing_blackthorn_files,
        digest_from_hex, digest_to_hex, exclude_blackthorn_overlaps, hash_file, live_file_url,
        live_timestamp_matches, mythic_file_hash, parse_live_file_manifest,
        parse_live_package_manifest, parse_live_product_manifest, verify_live_digest,
        DeleteManifest, DeletePathFilter, FileHashInfo, LiveFileInfo, LivePackage,
        LIVE_SIGNATURE_ID,
    };
    use base64::Engine;
    use sha2::{Digest, Sha256};
    use std::collections::HashMap;
    use std::fs;
    use tempfile::tempdir;
    use url::Url;

    #[test]
    fn mythic_hash_matches_the_live_game_dll_path() {
        assert_eq!(mythic_file_hash("game.dll"), (0x0a3974a4, 0x04406bd3));
    }

    #[test]
    fn blackthorn_presence_preflight_detects_deleted_files() {
        let directory = tempdir().unwrap();
        fs::write(directory.path().join("game.dll"), b"present").unwrap();

        let mut files = HashMap::new();
        files.insert(
            "game.dll".to_string(),
            FileHashInfo {
                path: "game.dll".to_string(),
                hash: String::new(),
                size: 0,
            },
        );
        files.insert(
            "game1127.dll".to_string(),
            FileHashInfo {
                path: "game1127.dll".to_string(),
                hash: String::new(),
                size: 0,
            },
        );

        assert_eq!(
            count_missing_blackthorn_files(directory.path(), &files, &DeletePathFilter::default())
                .unwrap(),
            1
        );
    }

    #[test]
    fn blackthorn_repair_plan_only_queues_missing_or_invalid_files() {
        let directory = tempdir().unwrap();
        let present_path = directory.path().join("present.bin");
        fs::write(&present_path, b"already repaired").unwrap();
        let present_hash = hash_file(&present_path).unwrap();

        let mut files = HashMap::new();
        files.insert(
            "present.bin".to_string(),
            FileHashInfo {
                path: "present.bin".to_string(),
                hash: present_hash,
                size: 15,
            },
        );
        files.insert(
            "missing.bin".to_string(),
            FileHashInfo {
                path: "missing.bin".to_string(),
                hash: String::new(),
                size: 0,
            },
        );

        let (cache, downloads) = build_blackthorn_sync_plan(
            directory.path(),
            &files,
            &HashMap::new(),
            &DeletePathFilter::default(),
        )
        .unwrap();
        assert!(cache.contains_key("present.bin"));
        assert_eq!(downloads.len(), 1);
        assert_eq!(downloads[0].path, "missing.bin");
    }

    #[test]
    fn delete_manifest_excludes_files_and_folders_from_both_plans() {
        let mut delete_manifest = DeleteManifest::default();
        delete_manifest.files.push("old/file.bin".to_string());
        delete_manifest.folders.push("Legacy".to_string());
        let delete_filter = delete_manifest.filter();

        let mut blackthorn_files = HashMap::new();
        for path in ["old/file.bin", "Legacy/sub/file.bin", "keep.bin"] {
            blackthorn_files.insert(
                path.to_string(),
                FileHashInfo {
                    path: path.to_string(),
                    hash: String::new(),
                    size: 0,
                },
            );
        }
        let (_, downloads) = build_blackthorn_sync_plan(
            tempdir().unwrap().path(),
            &blackthorn_files,
            &HashMap::new(),
            &delete_filter,
        )
        .unwrap();
        assert_eq!(downloads.len(), 1);
        assert_eq!(downloads[0].path, "keep.bin");

        let make_live_file = |path: &str| {
            (
                LivePackage {
                    rpath: "base".to_string(),
                    manifest_name: "pkg.mft".to_string(),
                    verify_unpacked: false,
                },
                LiveFileInfo {
                    path: path.to_string(),
                    uncompressed_size: 1,
                    compressed_size: 1,
                    compressed: false,
                    timestamp: None,
                    signature_id: LIVE_SIGNATURE_ID,
                    signature: Vec::new(),
                    expected_sha256: None,
                },
            )
        };
        let mut live_files = HashMap::new();
        for path in ["OLD\\FILE.BIN", "legacy/sub/file.bin", "keep.bin"] {
            live_files.insert(path.to_string(), make_live_file(path));
        }

        let filtered = exclude_blackthorn_overlaps(live_files, &HashMap::new(), &delete_filter);
        assert_eq!(filtered.len(), 1);
        assert!(filtered.contains_key("keep.bin"));
    }

    #[test]
    fn live_file_url_uses_the_package_rpath_and_hash_name() {
        let repo =
            Url::parse("http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/").unwrap();
        let url = live_file_url(&repo, "base", "game.dll").unwrap();
        assert_eq!(
            url.as_str(),
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/0a3974a404406bd3"
        );
    }

    #[test]
    fn live_file_url_hashes_the_canonical_lowercase_path() {
        let repo =
            Url::parse("http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/").unwrap();
        let url = live_file_url(&repo, "base", "items/B_Shield_LBlock.NIF").unwrap();
        assert_eq!(
            url.as_str(),
            "http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/base/unpacked/5961131281c9463b"
        );
    }

    #[test]
    fn live_file_url_hashes_decoded_ampersands() {
        let repo =
            Url::parse("http://patch.ak-cdn.eamythic.com/daocpatch/322/live/daoc/files/").unwrap();
        let url = live_file_url(&repo, "base", "effects/sfx_epic_friar_staff&crush.nif").unwrap();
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
                        <stage name="notes" verifyunpacked="0">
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
        assert!(!parsed.packages[0].verify_unpacked);
    }

    #[test]
    fn file_manifest_decodes_xml_entities_in_paths() {
        let manifest = br#"
            <MythicMFT>
                <files>
                    <f n="effects/sfx_epic_friar_staff&amp;crush.nif" ul="10">
                        <sig id="30" v="AIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==" />
                    </f>
                </files>
            </MythicMFT>
        "#;

        assert_eq!(
            parse_live_file_manifest(manifest).unwrap()[0].path,
            "effects/sfx_epic_friar_staff&crush.nif"
        );
    }

    #[test]
    fn file_manifest_accepts_variable_length_rsa_payloads() {
        let mut signature = vec![0, 127];
        signature.extend(vec![0u8; 127]);
        let encoded = base64::engine::general_purpose::STANDARD.encode(signature);
        let manifest = format!(
            r#"<MythicMFT><files><f n="game.dll" ul="1"><sig id="30" v="{encoded}" /></f></files></MythicMFT>"#
        );

        let parsed = parse_live_file_manifest(manifest.as_bytes()).unwrap();
        assert_eq!(parsed[0].signature[0..2], [0, 127]);
        assert_eq!(parsed[0].signature.len(), 129);
    }

    #[test]
    fn official_live_signature_verifies_sha256_and_rejects_tampering() {
        let signature = base64::engine::general_purpose::STANDARD
            .decode("AIDldoR6QjSFefGSP2X1Ep5mYJHoTCq+jLi6sGDmnichELZQavlxXLBz+Jmzv9xXZRl7ABfJyEDanHcaJH6prldHVdK6yOP+/onRCU3WDsw8FA6DrCWWRTeg7ng8FynEyTbUGaUSJYXNnlSr7HyyhaGTLGScVWXKJ9ReT9fcw6caNw==")
            .unwrap();
        let file = LiveFileInfo {
            path: "notes/english/patcher.css".to_string(),
            uncompressed_size: 5438,
            compressed_size: 1302,
            compressed: true,
            timestamp: None,
            signature_id: 30,
            signature,
            expected_sha256: None,
        };
        let digest =
            digest_from_hex("1d9ee3128cf101c2385ddad736875b354bd8b5de35ee2e89e6a227d39b27d862")
                .unwrap();
        verify_live_digest(&file, &digest).unwrap();

        let mut tampered = digest;
        tampered[0] ^= 0x01;
        assert!(verify_live_digest(&file, &tampered).is_err());
    }

    #[test]
    fn live_preflight_hashes_existing_files_when_cache_is_empty() {
        let directory = tempdir().unwrap();
        let path = directory.path().join("game.dll");
        let contents = b"official live file";
        fs::write(&path, contents).unwrap();

        let expected_sha256: [u8; 32] = Sha256::digest(contents).into();
        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: contents.len() as u64,
            compressed_size: contents.len() as u64,
            compressed: false,
            timestamp: None,
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: Some(expected_sha256),
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: true,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));

        let (total, present, cache, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!((total, present, downloads.len()), (1, 1, 0));
        assert_eq!(cache["game.dll"].sha256, digest_to_hex(&expected_sha256));
    }

    #[test]
    fn live_preflight_queues_same_size_file_with_wrong_hash() {
        let directory = tempdir().unwrap();
        let path = directory.path().join("game.dll");
        fs::write(&path, b"local file").unwrap();

        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: 10,
            compressed_size: 10,
            compressed: false,
            timestamp: None,
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: Some([0u8; 32]),
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: true,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));

        let (_, present, _, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!(present, 1);
        assert_eq!(downloads.len(), 1);
    }

    #[test]
    fn official_mft_state_still_detects_missing_loose_files() {
        let directory = tempdir().unwrap();
        fs::write(directory.path().join("mft.myp"), b"MYP\0\x05\0\0\0archive").unwrap();

        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: 10,
            compressed_size: 10,
            compressed: false,
            timestamp: None,
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: Some([0u8; 32]),
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: false,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));

        let (total, present, _, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!((total, present, downloads.len()), (1, 0, 1));

        fs::write(directory.path().join("game.dll"), b"local file").unwrap();
        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: 10,
            compressed_size: 10,
            compressed: false,
            timestamp: None,
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: Some([0u8; 32]),
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: false,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));
        let (total, present, _, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!((total, present, downloads.len()), (1, 1, 0));
    }

    #[test]
    fn unpacked_stage_uses_size_contract_when_manifest_has_no_timestamp() {
        let directory = tempdir().unwrap();
        fs::write(directory.path().join("game.dll"), b"local file").unwrap();

        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: 10,
            compressed_size: 10,
            compressed: false,
            timestamp: None,
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: Some([0u8; 32]),
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: false,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));

        let (_, present, _, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!(present, 1);
        assert_eq!(downloads.len(), 0);
    }

    #[test]
    fn unpacked_stage_queues_same_size_file_after_content_edit() {
        let directory = tempdir().unwrap();
        let path = directory.path().join("game.dll");
        fs::write(&path, b"edited file").unwrap();
        let current_seconds = fs::metadata(&path)
            .unwrap()
            .modified()
            .unwrap()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap()
            .as_secs();

        let file = LiveFileInfo {
            path: "game.dll".to_string(),
            uncompressed_size: 11,
            compressed_size: 11,
            compressed: false,
            timestamp: Some(current_seconds + 7_200),
            signature_id: LIVE_SIGNATURE_ID,
            signature: Vec::new(),
            expected_sha256: None,
        };
        let package = LivePackage {
            rpath: "base".to_string(),
            manifest_name: "pkg.mft".to_string(),
            verify_unpacked: false,
        };
        let mut live_files = HashMap::new();
        live_files.insert("game.dll".to_string(), (package, file));

        let (_, present, _, downloads) =
            build_live_sync_plan(directory.path(), &HashMap::new(), live_files).unwrap();
        assert_eq!(present, 1);
        assert_eq!(downloads.len(), 1);
    }

    #[test]
    fn unpacked_stage_detects_same_size_file_with_different_timestamp() {
        let mtime_seconds = 1_700_000_000u64;
        assert!(live_timestamp_matches(
            mtime_seconds as u128 * 1_000,
            Some(mtime_seconds)
        ));
        assert!(live_timestamp_matches(
            (mtime_seconds + 3_600) as u128 * 1_000,
            Some(mtime_seconds)
        ));
        assert!(!live_timestamp_matches(
            (mtime_seconds + 1) as u128 * 1_000,
            Some(mtime_seconds)
        ));
        assert!(live_timestamp_matches(
            (mtime_seconds + 1) as u128 * 1_000,
            None
        ));
    }
}
