//! src/patcher.rs
use std::collections::HashMap;
use windows::Win32::Foundation::HANDLE;
use windows::Win32::System::Diagnostics::Debug::{ReadProcessMemory, WriteProcessMemory};

#[derive(Debug)]
pub enum PatcherError {
    Memory(String),
    SignatureNotFound,
    MultipleSignaturesFound,
}

#[derive(Debug, Clone, Default)]
pub struct Patch {
    pub name: String,
    pub start: usize,
    pub end: usize,
    pub signature: Vec<Option<u8>>,
    pub changes: HashMap<usize, u8>,
    pub found_at: Option<usize>,
}

pub struct MemorySegment {
    process_handle: HANDLE,
    start_address: usize,
    data: Vec<u8>,
}

impl MemorySegment {
    pub fn new(process_handle: HANDLE, start: usize, length: usize) -> Result<Self, PatcherError> {
        let mut data = vec![0u8; length];
        let mut bytes_read = 0;
        unsafe {
            ReadProcessMemory(
                process_handle,
                start as *const _,
                data.as_mut_ptr() as *mut _,
                length,
                Some(&mut bytes_read),
            )
            .map_err(|e| PatcherError::Memory(format!("ReadProcessMemory failed: {}", e)))?;
        }

        if bytes_read != length {
            return Err(PatcherError::Memory(format!(
                "Could not read all requested memory. Wanted {}, got {}",
                length, bytes_read
            )));
        }

        Ok(Self {
            process_handle,
            start_address: start,
            data,
        })
    }

    pub fn matching_signature_address(
        &self,
        signature: &[Option<u8>],
    ) -> Result<usize, PatcherError> {
        let addresses: Vec<usize> = find_signature(&self.data, signature).collect();
        match addresses.len() {
            0 => Err(PatcherError::SignatureNotFound),
            1 => Ok(addresses[0]),
            _ => Err(PatcherError::MultipleSignaturesFound),
        }
    }
}

impl Drop for MemorySegment {
    fn drop(&mut self) {
        let mut bytes_written = 0;
        unsafe {
            let _ = WriteProcessMemory(
                self.process_handle,
                self.start_address as *const _,
                self.data.as_ptr() as *const _,
                self.data.len(),
                Some(&mut bytes_written),
            );
        }
    }
}

impl std::ops::Index<usize> for MemorySegment {
    type Output = u8;
    fn index(&self, index: usize) -> &Self::Output {
        &self.data[index]
    }
}

impl std::ops::IndexMut<usize> for MemorySegment {
    fn index_mut(&mut self, index: usize) -> &mut Self::Output {
        &mut self.data[index]
    }
}

pub fn apply(process_handle: HANDLE, patch: &mut Patch) -> Result<usize, PatcherError> {
    let mut offset = 0;
    if !patch.signature.is_empty() {
        let memory = MemorySegment::new(process_handle, patch.start, patch.end - patch.start)?;
        offset = memory.matching_signature_address(&patch.signature)?;
        patch.found_at = Some(offset);
    }

    let change_keys: Vec<usize> = patch.changes.keys().cloned().collect();
    if let (Some(min_offset), Some(max_offset)) =
        (change_keys.iter().min(), change_keys.iter().max())
    {
        let patch_start_addr = patch.start + offset + min_offset;
        let patch_len = max_offset - min_offset + 1;

        if patch_len > 0 {
            let mut mem_to_patch = MemorySegment::new(process_handle, patch_start_addr, patch_len)?;
            for (change_offset, value) in &patch.changes {
                let relative_offset = change_offset - min_offset;
                mem_to_patch[relative_offset] = *value;
            }
        }
    }
    Ok(patch.start + offset)
}

pub fn find_signature<'a>(
    data: &'a [u8],
    signature: &'a [Option<u8>],
) -> impl Iterator<Item = usize> + 'a {
    data.windows(signature.len())
        .enumerate()
        .filter_map(move |(i, window)| {
            let is_match = signature
                .iter()
                .zip(window.iter())
                .all(|(sig_byte, data_byte)| sig_byte.map_or(true, |b| b == *data_byte));
            if is_match {
                Some(i)
            } else {
                None
            }
        })
}
