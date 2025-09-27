//! src/patcher_linux.rs
use nix::sys::uio::{process_vm_readv, process_vm_writev, RemoteIoVec};
use nix::unistd::Pid;
use std::collections::HashMap;
use std::fs::File;
use std::io::{BufRead, BufReader, Error as IoError, ErrorKind, IoSlice, IoSliceMut};

#[derive(Debug)]
pub enum PatcherError {
    Io(std::io::Error),
    Nix(nix::Error),
    ModuleNotFound(String),
    SignatureNotFound,
    MultipleSignaturesFound,
}

// ... (keep the From implementations) ...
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

/// Helper function to read a chunk of memory from the target process.
pub fn read_memory(pid: Pid, address: usize, buffer: &mut [u8]) -> Result<usize, PatcherError> {
    let remote_iov = RemoteIoVec {
        base: address,
        len: buffer.len(),
    };
    let local_iov = IoSliceMut::new(buffer);
    let bytes_read = process_vm_readv(pid, &mut [local_iov], &[remote_iov])?;
    Ok(bytes_read)
}

/// Helper function to write a chunk of memory to the target process.
pub fn write_memory(pid: Pid, address: usize, new_bytes: &mut [u8]) -> Result<usize, PatcherError> {
    let remote_iov = RemoteIoVec {
        base: address,
        len: new_bytes.len(),
    };
    let local_iov = IoSlice::new(new_bytes);
    let bytes_written = process_vm_writev(pid, &[local_iov], &[remote_iov])?;
    Ok(bytes_written)
}

/// Finds the base address of a module in a running process by parsing /proc/[pid]/maps.
pub fn find_module_base(pid: Pid, module_name: &str) -> Result<usize, PatcherError> {
    // ... (this function remains the same as before) ...
    let maps_path = format!("/proc/{}/maps", pid);
    let file = File::open(maps_path)?;
    let reader = BufReader::new(file);

    for line in reader.lines() {
        let line = line?;
        if line.contains(module_name) && line.contains("r-xp") {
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
    let base_addr = find_module_base(pid, module_name)?;
    let scan_start_addr = base_addr;
    let scan_size = 2 * 1024 * 1024; // 2MB scan size

    let mut buffer = vec![0u8; scan_size];
    read_memory(pid, scan_start_addr, &mut buffer)?;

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

    for (change_offset, value) in &patch.changes {
        let target_addr = absolute_match_addr + change_offset;
        let byte_slice = &mut [*value];
        write_memory(pid, target_addr, byte_slice)?;
    }

    Ok(absolute_match_addr)
}
