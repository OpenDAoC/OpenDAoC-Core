use std::collections::HashSet;
use std::ffi::c_void;

use serde::{Deserialize, Serialize};
use windows::Win32::Foundation::{CloseHandle, HANDLE};
use windows::Win32::System::Diagnostics::Debug::ReadProcessMemory;
use windows::Win32::System::Memory::{
    VirtualQueryEx, MEMORY_BASIC_INFORMATION, MEM_COMMIT, PAGE_EXECUTE_READ,
    PAGE_EXECUTE_READWRITE, PAGE_EXECUTE_WRITECOPY, PAGE_GUARD, PAGE_NOACCESS, PAGE_READONLY,
    PAGE_READWRITE, PAGE_WRITECOPY,
};
use windows::Win32::System::Threading::{
    OpenProcess, PROCESS_QUERY_INFORMATION, PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_VM_READ,
};

const MAX_32_BIT_USER_ADDRESS: usize = 0x7fff0000;
const MAX_CHUNK_BYTES: usize = 1024 * 1024;
const CHAT_ENTRY_LOCAL_Y: i32 = 0;
const DEFAULT_CHAT_TEXT_MAX_CHARS: usize = 256;

// DAoC 1.127e UI text adapters are 0x24-byte objects with an MSVC std::string
// at +0x8. The main UI object stores the chat input adapter at +0x994.
const TEXT_ADAPTER_VTABLE: u32 = 0x0095_2154;
const TEXT_ADAPTER_OBJECT_SIZE: usize = 0x24;
const TEXT_ADAPTER_STRING_OFFSET: usize = 0x8;
const CHAT_ENTRY_ADAPTER_FIELD_OFFSET: usize = 0x994;
const UI_ROOT_SCAN_BYTES: usize = 0x1200;
const MIN_UI_ROOT_TEXT_ADAPTER_POINTERS: usize = 40;

#[derive(Debug, Clone, Copy, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum ChatInputTextEncoding {
    Latin1,
    Utf16,
}

impl ChatInputTextEncoding {
    pub fn from_label(value: &str) -> Option<Self> {
        match value.trim().to_ascii_lowercase().as_str() {
            "latin1" | "latin-1" | "ansi" => Some(Self::Latin1),
            "utf16" | "utf-16" | "unicode" => Some(Self::Utf16),
            _ => None,
        }
    }
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct ChatInputTextAddress {
    pub address: u64,
    pub address_hex: String,
    pub encoding: ChatInputTextEncoding,
    pub current_text: String,
    pub adapter_address: Option<u64>,
    pub adapter_address_hex: Option<String>,
}

#[derive(Debug, Clone, Copy)]
struct ChatRectCandidate {
    x: i32,
    y: i32,
    width: i32,
    height: i32,
}

#[derive(Debug, Clone, Copy)]
struct MsvcStringInfo {
    buffer_address: usize,
    length: usize,
    capacity: usize,
}

struct ProcessHandle {
    handle: HANDLE,
    owned: bool,
}

impl ProcessHandle {
    fn open(process_id: u32) -> Result<Self, String> {
        if let Some(handle) = crate::win_help::patcher::trusted_process_handle(process_id) {
            return Ok(Self {
                handle,
                owned: false,
            });
        }

        let handle = unsafe {
            OpenProcess(
                PROCESS_VM_READ | PROCESS_QUERY_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION,
                false,
                process_id,
            )
        }
        .map_err(|err| format!("OpenProcess failed for PID {process_id}: {err}"))?;

        Ok(Self {
            handle,
            owned: true,
        })
    }
}

impl Drop for ProcessHandle {
    fn drop(&mut self) {
        if self.owned {
            unsafe {
                let _ = CloseHandle(self.handle);
            }
        }
    }
}

pub fn read_chat_input_top_y(process_id: u32) -> Result<Option<i32>, String> {
    if process_id == 0 {
        return Ok(None);
    }

    let handle = ProcessHandle::open(process_id)?;
    let candidates = find_chat_rect_candidates(handle.handle)?;
    let Some(candidate) = choose_primary_chat_rect(&candidates) else {
        return Ok(None);
    };

    log::debug!(
        "[ChatInput] selected chat rect x={} y={} width={} height={} from {} candidate(s)",
        candidate.x,
        candidate.y,
        candidate.width,
        candidate.height,
        candidates.len()
    );

    Ok(Some(candidate.y + CHAT_ENTRY_LOCAL_Y))
}

pub fn find_chat_input_text_address(
    process_id: u32,
    probe: &str,
) -> Result<Option<ChatInputTextAddress>, String> {
    if process_id == 0 || probe.is_empty() {
        return Ok(None);
    }

    let handle = ProcessHandle::open(process_id)?;
    let mut candidates = find_text_candidates(handle.handle, probe)?;
    candidates.sort_by_key(|candidate| match candidate.encoding {
        ChatInputTextEncoding::Utf16 => 0,
        ChatInputTextEncoding::Latin1 => 1,
    });

    Ok(candidates.into_iter().next())
}

pub fn get_chat_input_text_address(
    process_id: u32,
) -> Result<Option<ChatInputTextAddress>, String> {
    if process_id == 0 {
        return Ok(None);
    }

    let handle = ProcessHandle::open(process_id)?;
    let Some(adapter_address) = find_chat_entry_text_adapter(handle.handle)? else {
        return Ok(None);
    };

    let string_info = read_adapter_string_info(handle.handle, adapter_address)?;
    let current_text = read_msvc_string(handle.handle, string_info, DEFAULT_CHAT_TEXT_MAX_CHARS)?;

    log::debug!(
        "[ChatInput] selected chat_entry text adapter=0x{adapter_address:X} buffer=0x{:X} length={} capacity={}",
        string_info.buffer_address,
        string_info.length,
        string_info.capacity
    );

    Ok(Some(ChatInputTextAddress {
        address: string_info.buffer_address as u64,
        address_hex: format!("0x{:X}", string_info.buffer_address),
        encoding: ChatInputTextEncoding::Latin1,
        current_text,
        adapter_address: Some(adapter_address as u64),
        adapter_address_hex: Some(format!("0x{adapter_address:X}")),
    }))
}

pub fn read_chat_input_text(
    process_id: u32,
    address: u64,
    encoding: ChatInputTextEncoding,
    max_chars: Option<usize>,
) -> Result<String, String> {
    if process_id == 0 || address == 0 {
        return Ok(String::new());
    }

    let handle = ProcessHandle::open(process_id)?;
    let max_chars = max_chars
        .unwrap_or(DEFAULT_CHAT_TEXT_MAX_CHARS)
        .clamp(1, 4096);
    read_chat_text_at(handle.handle, address as usize, encoding, max_chars)
}

fn choose_primary_chat_rect(candidates: &[ChatRectCandidate]) -> Option<ChatRectCandidate> {
    candidates
        .iter()
        .copied()
        .min_by_key(|candidate| (candidate.y, candidate.x))
}

fn find_chat_rect_candidates(handle: HANDLE) -> Result<Vec<ChatRectCandidate>, String> {
    let mut candidates = Vec::new();
    let mut cursor = 0x10000usize;
    let mbi_size = std::mem::size_of::<MEMORY_BASIC_INFORMATION>();

    while cursor < MAX_32_BIT_USER_ADDRESS {
        let mut info = MEMORY_BASIC_INFORMATION::default();
        let queried =
            unsafe { VirtualQueryEx(handle, Some(cursor as *const c_void), &mut info, mbi_size) };

        if queried == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_start = info.BaseAddress as usize;
        let region_size = info.RegionSize;
        if region_size == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_end = region_start.saturating_add(region_size);
        if is_readable_region(&info) {
            scan_region_for_chat_rects(handle, region_start, region_end, &mut candidates)?;
        }

        cursor = if region_end > cursor {
            region_end
        } else {
            cursor.saturating_add(0x1000)
        };
    }

    candidates
        .sort_by_key(|candidate| (candidate.x, candidate.y, candidate.width, candidate.height));
    candidates
        .dedup_by_key(|candidate| (candidate.x, candidate.y, candidate.width, candidate.height));

    Ok(candidates)
}

fn find_text_candidates(handle: HANDLE, probe: &str) -> Result<Vec<ChatInputTextAddress>, String> {
    let needles = [
        (
            ChatInputTextEncoding::Utf16,
            probe
                .encode_utf16()
                .flat_map(u16::to_le_bytes)
                .collect::<Vec<u8>>(),
        ),
        (
            ChatInputTextEncoding::Latin1,
            probe
                .chars()
                .map(|character| {
                    if character as u32 <= 0xff {
                        character as u8
                    } else {
                        b'?'
                    }
                })
                .collect::<Vec<u8>>(),
        ),
    ];

    let max_needle_len = needles
        .iter()
        .map(|(_, needle)| needle.len())
        .max()
        .unwrap_or(0);
    if max_needle_len == 0 {
        return Ok(Vec::new());
    }

    let mut candidates = Vec::new();
    let mut cursor = 0x10000usize;
    let mbi_size = std::mem::size_of::<MEMORY_BASIC_INFORMATION>();

    while cursor < MAX_32_BIT_USER_ADDRESS {
        let mut info = MEMORY_BASIC_INFORMATION::default();
        let queried =
            unsafe { VirtualQueryEx(handle, Some(cursor as *const c_void), &mut info, mbi_size) };

        if queried == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_start = info.BaseAddress as usize;
        let region_size = info.RegionSize;
        if region_size == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_end = region_start.saturating_add(region_size);
        if is_readable_region(&info) {
            scan_region_for_text_candidates(
                handle,
                region_start,
                region_end,
                &needles,
                max_needle_len,
                &mut candidates,
            )?;
        }

        cursor = if region_end > cursor {
            region_end
        } else {
            cursor.saturating_add(0x1000)
        };
    }

    candidates.sort_by_key(|candidate| (candidate.address, candidate.encoding_priority()));
    candidates.dedup_by_key(|candidate| (candidate.address, candidate.encoding_priority()));

    Ok(candidates)
}

impl ChatInputTextAddress {
    fn encoding_priority(&self) -> u8 {
        match self.encoding {
            ChatInputTextEncoding::Utf16 => 0,
            ChatInputTextEncoding::Latin1 => 1,
        }
    }
}

fn scan_region_for_text_candidates(
    handle: HANDLE,
    region_start: usize,
    region_end: usize,
    needles: &[(ChatInputTextEncoding, Vec<u8>)],
    max_needle_len: usize,
    candidates: &mut Vec<ChatInputTextAddress>,
) -> Result<(), String> {
    let mut address = region_start;
    let mut carry = Vec::new();

    while address < region_end {
        let requested = MAX_CHUNK_BYTES.min(region_end - address);
        let mut buffer = vec![0u8; requested];
        let mut bytes_read = 0usize;

        let read = unsafe {
            ReadProcessMemory(
                handle,
                address as *const c_void,
                buffer.as_mut_ptr() as *mut c_void,
                requested,
                Some(&mut bytes_read),
            )
        };

        if read.is_err() || bytes_read == 0 {
            address = address.saturating_add(requested);
            carry.clear();
            continue;
        }

        buffer.truncate(bytes_read);
        let combined_address = address.saturating_sub(carry.len());
        let mut combined = Vec::with_capacity(carry.len() + buffer.len());
        combined.extend_from_slice(&carry);
        combined.extend_from_slice(&buffer);

        for (encoding, needle) in needles {
            if needle.is_empty() {
                continue;
            }

            for index in find_all_bytes(&combined, needle) {
                let absolute_address = combined_address + index;
                let current_text = read_chat_text_at(
                    handle,
                    absolute_address,
                    *encoding,
                    DEFAULT_CHAT_TEXT_MAX_CHARS,
                )
                .unwrap_or_default();

                candidates.push(ChatInputTextAddress {
                    address: absolute_address as u64,
                    address_hex: format!("0x{absolute_address:X}"),
                    encoding: *encoding,
                    current_text,
                    adapter_address: None,
                    adapter_address_hex: None,
                });
            }
        }

        let tail_len = combined.len().min(max_needle_len.saturating_sub(1));
        carry.clear();
        carry.extend_from_slice(&combined[combined.len() - tail_len..]);
        address = address.saturating_add(bytes_read);
    }

    Ok(())
}

fn find_chat_entry_text_adapter(handle: HANDLE) -> Result<Option<usize>, String> {
    let text_adapters = find_text_adapter_objects(handle)?;
    if text_adapters.is_empty() {
        return Ok(None);
    }

    let adapter_set = text_adapters.into_iter().collect::<HashSet<_>>();
    let mut best: Option<(usize, usize)> = None;
    let mut cursor = 0x10000usize;
    let mbi_size = std::mem::size_of::<MEMORY_BASIC_INFORMATION>();

    while cursor < MAX_32_BIT_USER_ADDRESS {
        let mut info = MEMORY_BASIC_INFORMATION::default();
        let queried =
            unsafe { VirtualQueryEx(handle, Some(cursor as *const c_void), &mut info, mbi_size) };

        if queried == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_start = info.BaseAddress as usize;
        let region_size = info.RegionSize;
        if region_size == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_end = region_start.saturating_add(region_size);
        if is_readable_region(&info) {
            let candidate =
                scan_region_for_chat_entry_adapter(handle, region_start, region_end, &adapter_set)?;

            if let Some((adapter_address, score)) = candidate {
                if best.map_or(true, |(_, best_score)| score > best_score) {
                    best = Some((adapter_address, score));
                }
            }
        }

        cursor = if region_end > cursor {
            region_end
        } else {
            cursor.saturating_add(0x1000)
        };
    }

    Ok(best.map(|(adapter_address, _)| adapter_address))
}

fn find_text_adapter_objects(handle: HANDLE) -> Result<Vec<usize>, String> {
    let mut adapters = Vec::new();
    let needle = TEXT_ADAPTER_VTABLE.to_le_bytes();
    let mut cursor = 0x10000usize;
    let mbi_size = std::mem::size_of::<MEMORY_BASIC_INFORMATION>();

    while cursor < MAX_32_BIT_USER_ADDRESS {
        let mut info = MEMORY_BASIC_INFORMATION::default();
        let queried =
            unsafe { VirtualQueryEx(handle, Some(cursor as *const c_void), &mut info, mbi_size) };

        if queried == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_start = info.BaseAddress as usize;
        let region_size = info.RegionSize;
        if region_size == 0 {
            cursor = cursor.saturating_add(0x1000);
            continue;
        }

        let region_end = region_start.saturating_add(region_size);
        if is_readable_region(&info) {
            scan_region_for_text_adapters(
                handle,
                region_start,
                region_end,
                &needle,
                &mut adapters,
            )?;
        }

        cursor = if region_end > cursor {
            region_end
        } else {
            cursor.saturating_add(0x1000)
        };
    }

    adapters.sort_unstable();
    adapters.dedup();
    Ok(adapters)
}

fn scan_region_for_text_adapters(
    handle: HANDLE,
    region_start: usize,
    region_end: usize,
    needle: &[u8; 4],
    adapters: &mut Vec<usize>,
) -> Result<(), String> {
    let mut address = region_start;
    let mut carry = Vec::new();

    while address < region_end {
        let requested = MAX_CHUNK_BYTES.min(region_end - address);
        let Some(mut buffer) = read_process_bytes(handle, address, requested) else {
            address = address.saturating_add(requested);
            carry.clear();
            continue;
        };

        let bytes_read = buffer.len();
        let combined_address = address.saturating_sub(carry.len());
        let mut combined = Vec::with_capacity(carry.len() + buffer.len());
        combined.extend_from_slice(&carry);
        combined.append(&mut buffer);

        for index in find_all_bytes(&combined, needle) {
            let adapter_address = combined_address + index;
            if adapter_address < 0x0100_0000 || adapter_address % 4 != 0 {
                continue;
            }

            if validate_text_adapter_object(handle, adapter_address) {
                adapters.push(adapter_address);
            }
        }

        let tail_len = combined
            .len()
            .min(TEXT_ADAPTER_OBJECT_SIZE.saturating_sub(1));
        carry.clear();
        carry.extend_from_slice(&combined[combined.len() - tail_len..]);
        address = address.saturating_add(bytes_read);
    }

    Ok(())
}

fn scan_region_for_chat_entry_adapter(
    handle: HANDLE,
    region_start: usize,
    region_end: usize,
    adapter_set: &HashSet<usize>,
) -> Result<Option<(usize, usize)>, String> {
    let mut best: Option<(usize, usize)> = None;
    let mut address = region_start;
    let mut carry = Vec::new();

    while address < region_end {
        let requested = MAX_CHUNK_BYTES.min(region_end - address);
        let Some(mut buffer) = read_process_bytes(handle, address, requested) else {
            address = address.saturating_add(requested);
            carry.clear();
            continue;
        };

        let bytes_read = buffer.len();
        let mut combined = Vec::with_capacity(carry.len() + buffer.len());
        combined.extend_from_slice(&carry);
        combined.append(&mut buffer);

        if combined.len() >= UI_ROOT_SCAN_BYTES {
            for offset in (0..=combined.len() - UI_ROOT_SCAN_BYTES).step_by(4) {
                let Some(adapter_address) =
                    read_u32(&combined, offset + CHAT_ENTRY_ADAPTER_FIELD_OFFSET)
                        .map(|value| value as usize)
                else {
                    continue;
                };

                if !adapter_set.contains(&adapter_address) {
                    continue;
                }

                let score = count_adapter_pointers(
                    &combined[offset..offset + UI_ROOT_SCAN_BYTES],
                    adapter_set,
                );
                if score < MIN_UI_ROOT_TEXT_ADAPTER_POINTERS {
                    continue;
                }

                if best.map_or(true, |(_, best_score)| score > best_score) {
                    best = Some((adapter_address, score));
                }
            }
        }

        let tail_len = combined.len().min(UI_ROOT_SCAN_BYTES.saturating_sub(1));
        carry.clear();
        carry.extend_from_slice(&combined[combined.len() - tail_len..]);
        address = address.saturating_add(bytes_read);
    }

    Ok(best)
}

fn count_adapter_pointers(buffer: &[u8], adapter_set: &HashSet<usize>) -> usize {
    (0..=buffer.len().saturating_sub(4))
        .step_by(4)
        .filter(|offset| {
            read_u32(buffer, *offset)
                .map(|value| adapter_set.contains(&(value as usize)))
                .unwrap_or(false)
        })
        .count()
}

fn validate_text_adapter_object(handle: HANDLE, adapter_address: usize) -> bool {
    let Some(vtable) = read_process_u32(handle, adapter_address) else {
        return false;
    };
    if vtable != TEXT_ADAPTER_VTABLE {
        return false;
    }

    read_adapter_string_info(handle, adapter_address)
        .map(|info| info.capacity <= 0x10000 && info.length <= info.capacity)
        .unwrap_or(false)
}

fn read_adapter_string_info(
    handle: HANDLE,
    adapter_address: usize,
) -> Result<MsvcStringInfo, String> {
    let string_address = adapter_address.saturating_add(TEXT_ADAPTER_STRING_OFFSET);
    let Some(buffer) = read_process_bytes(handle, string_address, 0x1c) else {
        return Err(format!(
            "ReadProcessMemory failed at text adapter string 0x{string_address:X}"
        ));
    };

    if buffer.len() < 0x1c {
        return Err(format!(
            "Short read at text adapter string 0x{string_address:X}: {} byte(s)",
            buffer.len()
        ));
    }

    let length = read_u32(&buffer, 0x14)
        .map(|value| value as usize)
        .ok_or_else(|| {
            format!("Unable to read text adapter string length at 0x{string_address:X}")
        })?;
    let capacity = read_u32(&buffer, 0x18)
        .map(|value| value as usize)
        .ok_or_else(|| {
            format!("Unable to read text adapter string capacity at 0x{string_address:X}")
        })?;

    let buffer_address = if capacity < 16 {
        string_address + 4
    } else {
        read_u32(&buffer, 4)
            .map(|value| value as usize)
            .ok_or_else(|| {
                format!("Unable to read text adapter heap buffer at 0x{string_address:X}")
            })?
    };

    Ok(MsvcStringInfo {
        buffer_address,
        length,
        capacity,
    })
}

fn read_msvc_string(
    handle: HANDLE,
    info: MsvcStringInfo,
    max_chars: usize,
) -> Result<String, String> {
    let byte_count = info.length.min(max_chars);
    if byte_count == 0 {
        return Ok(String::new());
    }

    let Some(bytes) = read_process_bytes(handle, info.buffer_address, byte_count) else {
        return Err(format!(
            "ReadProcessMemory failed at text adapter buffer 0x{:X}",
            info.buffer_address
        ));
    };

    Ok(decode_latin1(&bytes))
}

fn read_process_u32(handle: HANDLE, address: usize) -> Option<u32> {
    let bytes = read_process_bytes(handle, address, 4)?;
    read_u32(&bytes, 0)
}

fn read_process_bytes(handle: HANDLE, address: usize, byte_count: usize) -> Option<Vec<u8>> {
    if byte_count == 0 {
        return Some(Vec::new());
    }

    let mut buffer = vec![0u8; byte_count];
    let mut bytes_read = 0usize;

    let read = unsafe {
        ReadProcessMemory(
            handle,
            address as *const c_void,
            buffer.as_mut_ptr() as *mut c_void,
            byte_count,
            Some(&mut bytes_read),
        )
    };

    if read.is_err() || bytes_read == 0 {
        return None;
    }

    buffer.truncate(bytes_read);
    Some(buffer)
}

fn find_all_bytes(haystack: &[u8], needle: &[u8]) -> Vec<usize> {
    if needle.is_empty() || haystack.len() < needle.len() {
        return Vec::new();
    }

    haystack
        .windows(needle.len())
        .enumerate()
        .filter_map(
            |(index, window)| {
                if window == needle {
                    Some(index)
                } else {
                    None
                }
            },
        )
        .collect()
}

fn read_chat_text_at(
    handle: HANDLE,
    address: usize,
    encoding: ChatInputTextEncoding,
    max_chars: usize,
) -> Result<String, String> {
    let byte_count = match encoding {
        ChatInputTextEncoding::Latin1 => max_chars,
        ChatInputTextEncoding::Utf16 => max_chars.saturating_mul(2),
    };
    let mut buffer = vec![0u8; byte_count];
    let mut bytes_read = 0usize;

    unsafe {
        ReadProcessMemory(
            handle,
            address as *const c_void,
            buffer.as_mut_ptr() as *mut c_void,
            buffer.len(),
            Some(&mut bytes_read),
        )
    }
    .map_err(|err| format!("ReadProcessMemory failed at 0x{address:X}: {err}"))?;

    buffer.truncate(bytes_read);
    Ok(match encoding {
        ChatInputTextEncoding::Latin1 => decode_latin1(&buffer),
        ChatInputTextEncoding::Utf16 => decode_utf16(&buffer),
    })
}

fn decode_latin1(bytes: &[u8]) -> String {
    let length = bytes
        .iter()
        .position(|byte| *byte == 0)
        .unwrap_or(bytes.len());

    clean_decoded_text(bytes[..length].iter().map(|byte| *byte as char).collect())
}

fn decode_utf16(bytes: &[u8]) -> String {
    let mut words = Vec::with_capacity(bytes.len() / 2);
    for pair in bytes.chunks_exact(2) {
        let word = u16::from_le_bytes([pair[0], pair[1]]);
        if word == 0 {
            break;
        }
        words.push(word);
    }

    clean_decoded_text(String::from_utf16_lossy(&words))
}

fn clean_decoded_text(value: String) -> String {
    value
        .chars()
        .take_while(|character| *character != '\0')
        .filter(|character| !character.is_control())
        .collect::<String>()
        .trim_end()
        .to_string()
}

fn scan_region_for_chat_rects(
    handle: HANDLE,
    region_start: usize,
    region_end: usize,
    candidates: &mut Vec<ChatRectCandidate>,
) -> Result<(), String> {
    let mut address = region_start;

    while address < region_end {
        let requested = MAX_CHUNK_BYTES.min(region_end - address);
        let mut buffer = vec![0u8; requested];
        let mut bytes_read = 0usize;

        let read = unsafe {
            ReadProcessMemory(
                handle,
                address as *const c_void,
                buffer.as_mut_ptr() as *mut c_void,
                requested,
                Some(&mut bytes_read),
            )
        };

        if read.is_err() || bytes_read == 0 {
            address = address.saturating_add(requested);
            continue;
        }

        buffer.truncate(bytes_read);
        scan_chunk_for_chat_rects(&buffer, candidates);
        address = address.saturating_add(bytes_read);
    }

    Ok(())
}

fn scan_chunk_for_chat_rects(buffer: &[u8], candidates: &mut Vec<ChatRectCandidate>) {
    const MIN_RECT_BYTES: usize = 48;

    if buffer.len() < MIN_RECT_BYTES {
        return;
    }

    for offset in (0..=buffer.len() - MIN_RECT_BYTES).step_by(4) {
        let Some(candidate) = parse_chat_rect_candidate(&buffer[offset..]) else {
            continue;
        };

        candidates.push(candidate);
    }
}

fn parse_chat_rect_candidate(bytes: &[u8]) -> Option<ChatRectCandidate> {
    let x = read_i32(bytes, 0)?;
    let y = read_i32(bytes, 4)?;
    let width = read_i32(bytes, 8)?;
    let height = read_i32(bytes, 12)?;
    let template_width = read_i32(bytes, 16)?;
    let template_height = read_i32(bytes, 20)?;
    let min_width = read_i32(bytes, 40)?;

    if template_width != 350 || template_height != 200 || min_width != 312 {
        return None;
    }

    if !(-100..=4000).contains(&x)
        || !(-100..=4000).contains(&y)
        || !(300..=2000).contains(&width)
        || !(80..=800).contains(&height)
    {
        return None;
    }

    Some(ChatRectCandidate {
        x,
        y,
        width,
        height,
    })
}

fn read_i32(bytes: &[u8], offset: usize) -> Option<i32> {
    let slice = bytes.get(offset..offset + 4)?;
    Some(i32::from_le_bytes(slice.try_into().ok()?))
}

fn read_u32(bytes: &[u8], offset: usize) -> Option<u32> {
    let slice = bytes.get(offset..offset + 4)?;
    Some(u32::from_le_bytes(slice.try_into().ok()?))
}

fn is_readable_region(info: &MEMORY_BASIC_INFORMATION) -> bool {
    if info.State != MEM_COMMIT {
        return false;
    }

    if (info.Protect & PAGE_GUARD) == PAGE_GUARD || (info.Protect & PAGE_NOACCESS) == PAGE_NOACCESS
    {
        return false;
    }

    (info.Protect & PAGE_READONLY) == PAGE_READONLY
        || (info.Protect & PAGE_READWRITE) == PAGE_READWRITE
        || (info.Protect & PAGE_WRITECOPY) == PAGE_WRITECOPY
        || (info.Protect & PAGE_EXECUTE_READ) == PAGE_EXECUTE_READ
        || (info.Protect & PAGE_EXECUTE_READWRITE) == PAGE_EXECUTE_READWRITE
        || (info.Protect & PAGE_EXECUTE_WRITECOPY) == PAGE_EXECUTE_WRITECOPY
}
