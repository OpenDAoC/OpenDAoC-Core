use std::{fs::File, io::Read, path::Path};

use anyhow::Result;
use sha2::{Digest, Sha256};

pub fn hash_text(text: &str) -> Result<String> {
    let mut hasher = blake3::Hasher::new();

    hasher.update(&text.as_bytes());

    Ok(hasher.finalize().to_hex().to_string())
}

pub fn keyed_hash_text(key: &[u8; 32], text: &str) -> Result<String> {
    let mut hasher = blake3::Hasher::new_keyed(key);

    hasher.update(&text.as_bytes());

    Ok(hasher.finalize().to_hex().to_string())
}

pub fn hash_file(path: &Path) -> Result<String> {
    let mut file = File::open(path)?;
    let mut hasher = blake3::Hasher::new();
    let mut buffer = [0; 8192];
    loop {
        let bytes_read = file.read(&mut buffer)?;
        if bytes_read == 0 {
            break;
        }
        hasher.update(&buffer[..bytes_read]);
    }
    Ok(hasher.finalize().to_hex().to_string())
}

/// Computes the SHA-256 digest used by the official DAoC live manifest.
///
/// The file is read incrementally so verification does not allocate a buffer
/// proportional to the file size.
pub fn sha256_file(path: &Path) -> Result<[u8; 32]> {
    let mut file = File::open(path)?;
    let mut hasher = Sha256::new();
    let mut buffer = [0u8; 64 * 1024];
    loop {
        let bytes_read = file.read(&mut buffer)?;
        if bytes_read == 0 {
            break;
        }
        hasher.update(&buffer[..bytes_read]);
    }
    Ok(hasher.finalize().into())
}
