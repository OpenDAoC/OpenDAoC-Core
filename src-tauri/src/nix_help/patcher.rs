//! src/nix_help/patcher.rs
use nix::sys::uio::{pread, pwrite};
use nix::unistd::Pid;
use std::collections::HashMap;
use std::fs::{File, OpenOptions};
use std::io::{BufRead, BufReader};
use std::os::unix::io::AsRawFd;

#[derive(Debug)]
pub enum PatcherError {
    Io(std::io::Error),
    Nix(nix::Error),
    ModuleNotFound(String),
    SignatureNotFound,
    MultipleSignaturesFound,
}

impl From<std::io::Error> for PatcherError {
    fn from(e: std::io::Error) -> Self {
        PatcherError::Io(e)
    }
}
impl From<nix::Error> for PatcherError {
    fn from(e: nix::Error) -> Self {
        PatcherError::Nix(e)
    }
}

#[derive(Debug, Clone, Default)]
pub struct Patch {
    pub name: String,
    pub signature: Vec<Option<u8>>,
    pub changes: HashMap<usize, u8>,
}

/// Finds the base address of a module in a running process by parsing /proc/[pid]/maps.
fn find_module_base(pid: Pid, module_name: &str) -> Result<usize, PatcherError> {
    let maps_path = format!("/proc/{}/maps", pid);
    let file = File::open(maps_path)?;
    let reader = BufReader::new(file);

    for line in reader.lines() {
        let line = line?;
        if line.contains(module_name) && line.contains("r-xp") {
            // Find the executable memory region
            let parts: Vec<&str> = line.split_whitespace().collect();
            if let Some(range) = parts.get(0) {
                let addrs: Vec<&str> = range.split('-').collect();
                if let Some(start_str) = addrs.get(0) {
                    if let Ok(start) = usize::from_str_radix(start_str, 16) {
                        return Ok(start);
                    }
                }
            }
        }
    }
    Err(PatcherError::ModuleNotFound(module_name.to_string()))
}

/// Applies a patch by finding a signature and writing changes to the process's memory.
pub fn apply(pid: Pid, module_name: &str, patch: &Patch) -> Result<usize, PatcherError> {
    // Wine memory addresses are 32-bit, so we don't need the full 0x40F000 offset.
    // The base address found in maps is what we scan from.
    let base_addr = find_module_base(pid, module_name)?;
    println!(
        "[Patcher] Found module '{}' in maps at 0x{:X}",
        module_name, base_addr
    );

    // We need to find the specific memory segment to scan.
    // In Wine, game.dll is often mapped around 0x400000.
    // Let's assume a reasonable scan size for the .text section, e.g., 2MB.
    let scan_start_addr = base_addr;
    let scan_size = 2 * 1024 * 1024; // 2MB

    let mem_path = format!("/proc/{}/mem", pid);
    let mem_file = OpenOptions::new().read(true).write(true).open(mem_path)?;
    let fd = mem_file.as_raw_fd();

    let mut buffer = vec![0u8; scan_size];
    pread(fd, &mut buffer, scan_start_addr as i64)?;

    let matches: Vec<usize> = buffer
        .windows(patch.signature.len())
        .enumerate()
        .filter_map(|(i, window)| {
            let is_match = patch
                .signature
                .iter()
                .zip(window.iter())
                .all(|(sig, data)| sig.map_or(true, |s| s == *data));
            if is_match {
                Some(i)
            } else {
                None
            }
        })
        .collect();

    if matches.len() != 1 {
        return Err(PatcherError::SignatureNotFound);
    }

    let match_offset = matches[0];
    let absolute_match_addr = scan_start_addr + match_offset;
    println!(
        "[Patcher] Found signature for '{}' at 0x{:X}",
        patch.name, absolute_match_addr
    );

    for (change_offset, value) in &patch.changes {
        let target_addr = absolute_match_addr + change_offset;
        let byte_slice = &[*value];
        pwrite(fd, byte_slice, target_addr as i64)?;
    }

    Ok(absolute_match_addr)
}

pub fn find_module_base(pid: Pid, module_name: &str) -> Result<usize, PatcherError> {
    let maps_path = format!("/proc/{}/maps", pid);
    let file = File::open(maps_path)?;
    let reader = BufReader::new(file);

    for line in reader.lines() {
        let line = line?;
        if line.contains(module_name) && line.contains("r-xp") {
            // Find the executable memory region
            let parts: Vec<&str> = line.split_whitespace().collect();
            if let Some(range) = parts.get(0) {
                let addrs: Vec<&str> = range.split('-').collect();
                if let Some(start_str) = addrs.get(0) {
                    if let Ok(start) = usize::from_str_radix(start_str, 16) {
                        return Ok(start);
                    }
                }
            }
        }
    }
    Err(PatcherError::ModuleNotFound(module_name.to_string()))
}
