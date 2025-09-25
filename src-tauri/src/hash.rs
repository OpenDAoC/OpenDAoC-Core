use std::{fs::File, io::Read, path::Path};

use anyhow::Result;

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
