use base64::Engine;
use once_cell::sync::Lazy;
use std::sync::Mutex;
use std::thread;
use std::time::{Duration, Instant};
use windows::core::BOOL;
use windows::core::HSTRING;
use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
use windows::Win32::UI::WindowsAndMessaging::{
    CreateIconFromResourceEx, EnumWindows, GetWindowThreadProcessId, IsWindowVisible, SendMessageW,
    SetClassLongPtrW, SetWindowTextW, GCLP_HICON, GCLP_HICONSM, HICON, ICON_BIG, ICON_SMALL,
    IMAGE_FLAGS, LR_DEFAULTCOLOR, WM_SETICON,
};

const IMAGE_BASE: usize = 0x0040_0000;
const ICON_ID1_LANG_EN_US_VA: usize = 0x0207_B0F0;
const GROUP_LANG_EN_US_VA: usize = 0x0207_B998;
const WINDOW_TITLE_VA: usize = 0x0541_540;
const ICON_ID1_LANG_EN_US_SIZE: usize = 2216;
const GROUP_LANG_EN_US_SIZE: usize = 20;
const WINDOW_TITLE_SIZE: usize = 73;
const BRANDED_GAME_WINDOW_TITLE: &str = "Blackthorn DAoC";

// This fits the mapped startup RT_ICON slot, so we can replace the original icon
// before the suspended process is resumed and avoid any original-icon flash.
const GAME_ICON_32_8BPP_BASE64: &str = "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";
static ICO_BYTES: &[u8] = include_bytes!("../../icons/icon_game.ico");
static LIVE_ICON_HANDLES: Lazy<Mutex<Vec<isize>>> = Lazy::new(|| Mutex::new(Vec::new()));

struct PatchBytes {
    address: usize,
    bytes: Vec<u8>,
    label: &'static str,
}

struct IcoEntry<'a> {
    width: u16,
    height: u16,
    bits_per_pixel: u16,
    bytes: &'a [u8],
}

struct WindowSearch {
    process_id: u32,
    hwnd: Option<HWND>,
}

extern "system" fn enum_window_callback(hwnd: HWND, lparam: LPARAM) -> BOOL {
    let search = unsafe { &mut *(lparam.0 as *mut WindowSearch) };
    let mut window_process_id = 0u32;
    unsafe { GetWindowThreadProcessId(hwnd, Some(&mut window_process_id)) };

    if window_process_id == search.process_id && unsafe { IsWindowVisible(hwnd) }.as_bool() {
        search.hwnd = Some(hwnd);
        return BOOL(0);
    }

    BOOL(1)
}

fn decode_icon_32_8bpp() -> Result<Vec<u8>, String> {
    base64::engine::general_purpose::STANDARD
        .decode(GAME_ICON_32_8BPP_BASE64)
        .map_err(|error| format!("failed to decode embedded 32x32 icon payload: {}", error))
}

fn zero_pad(bytes: &[u8], expected_len: usize, label: &str) -> Result<Vec<u8>, String> {
    if bytes.len() > expected_len {
        return Err(format!(
            "{} replacement is too large: {} > {}",
            label,
            bytes.len(),
            expected_len
        ));
    }

    let mut padded = vec![0u8; expected_len];
    padded[..bytes.len()].copy_from_slice(bytes);
    Ok(padded)
}

fn build_group_icon_32_8bpp(image_len: u32) -> [u8; GROUP_LANG_EN_US_SIZE] {
    let mut bytes = [0u8; GROUP_LANG_EN_US_SIZE];
    bytes[0..2].copy_from_slice(&0u16.to_le_bytes());
    bytes[2..4].copy_from_slice(&1u16.to_le_bytes());
    bytes[4..6].copy_from_slice(&1u16.to_le_bytes());
    bytes[6] = 32;
    bytes[7] = 32;
    bytes[8] = 0;
    bytes[9] = 0;
    bytes[10..12].copy_from_slice(&1u16.to_le_bytes());
    bytes[12..14].copy_from_slice(&8u16.to_le_bytes());
    bytes[14..18].copy_from_slice(&image_len.to_le_bytes());
    bytes[18..20].copy_from_slice(&1u16.to_le_bytes());
    bytes
}

fn build_startup_patches() -> Result<Vec<PatchBytes>, String> {
    let startup_icon = decode_icon_32_8bpp()?;
    Ok(vec![
        PatchBytes {
            address: IMAGE_BASE + ICON_ID1_LANG_EN_US_VA,
            bytes: zero_pad(
                &startup_icon,
                ICON_ID1_LANG_EN_US_SIZE,
                "en-US mapped startup icon",
            )?,
            label: "en-US mapped startup icon",
        },
        PatchBytes {
            address: IMAGE_BASE + GROUP_LANG_EN_US_VA,
            bytes: build_group_icon_32_8bpp(startup_icon.len() as u32).to_vec(),
            label: "en-US startup group icon",
        },
        PatchBytes {
            address: IMAGE_BASE + WINDOW_TITLE_VA,
            bytes: zero_pad(
                BRANDED_GAME_WINDOW_TITLE.as_bytes(),
                WINDOW_TITLE_SIZE,
                "startup window title",
            )?,
            label: "startup window title",
        },
    ])
}

fn parse_ico_entries(bytes: &[u8]) -> Result<Vec<IcoEntry<'_>>, String> {
    if bytes.len() < 6 {
        return Err("icon_game.ico is too small".to_string());
    }

    let reserved = u16::from_le_bytes([bytes[0], bytes[1]]);
    let image_type = u16::from_le_bytes([bytes[2], bytes[3]]);
    let count = u16::from_le_bytes([bytes[4], bytes[5]]) as usize;
    if reserved != 0 || image_type != 1 {
        return Err(format!(
            "icon_game.ico header is invalid: reserved={} type={}",
            reserved, image_type
        ));
    }

    let mut entries = Vec::with_capacity(count);
    for index in 0..count {
        let offset = 6 + index * 16;
        if offset + 16 > bytes.len() {
            return Err("icon_game.ico directory is truncated".to_string());
        }

        let width = match bytes[offset] {
            0 => 256u16,
            value => value as u16,
        };
        let height = match bytes[offset + 1] {
            0 => 256u16,
            value => value as u16,
        };
        let bits_per_pixel = u16::from_le_bytes([bytes[offset + 6], bytes[offset + 7]]);
        let image_size = u32::from_le_bytes([
            bytes[offset + 8],
            bytes[offset + 9],
            bytes[offset + 10],
            bytes[offset + 11],
        ]) as usize;
        let image_offset = u32::from_le_bytes([
            bytes[offset + 12],
            bytes[offset + 13],
            bytes[offset + 14],
            bytes[offset + 15],
        ]) as usize;
        let image_end = image_offset.saturating_add(image_size);
        if image_end > bytes.len() {
            return Err(format!(
                "icon_game.ico {}x{} entry is truncated",
                width, height
            ));
        }

        entries.push(IcoEntry {
            width,
            height,
            bits_per_pixel,
            bytes: &bytes[image_offset..image_end],
        });
    }

    Ok(entries)
}

fn icon_entry<'a>(
    entries: &'a [IcoEntry<'a>],
    preferred_sizes: &[u16],
) -> Result<&'a IcoEntry<'a>, String> {
    for preferred_size in preferred_sizes {
        if let Some(entry) = entries
            .iter()
            .find(|entry| entry.width == *preferred_size && entry.height == *preferred_size)
        {
            return Ok(entry);
        }
    }

    Err(format!(
        "icon_game.ico does not contain any of the requested sizes: {:?}",
        preferred_sizes
    ))
}

fn create_hicon(entry: &IcoEntry<'_>, desired_size: i32) -> Result<HICON, String> {
    unsafe {
        CreateIconFromResourceEx(
            entry.bytes,
            true,
            0x0003_0000,
            desired_size,
            desired_size,
            IMAGE_FLAGS(LR_DEFAULTCOLOR.0),
        )
        .map_err(|error| {
            format!(
                "CreateIconFromResourceEx failed for {}x{} {}bpp icon: {}",
                entry.width, entry.height, entry.bits_per_pixel, error
            )
        })
    }
}

fn find_visible_window(process_id: u32, timeout: Duration) -> Option<HWND> {
    let started_at = Instant::now();
    while started_at.elapsed() < timeout {
        let mut search = WindowSearch {
            process_id,
            hwnd: None,
        };

        unsafe {
            let _ = EnumWindows(
                Some(enum_window_callback),
                LPARAM(&mut search as *mut _ as isize),
            );
        }

        if search.hwnd.is_some() {
            return search.hwnd;
        }

        thread::sleep(Duration::from_millis(50));
    }

    None
}

fn retain_icon_handles(handles: [HICON; 2]) -> Result<(), String> {
    let mut retained = LIVE_ICON_HANDLES
        .lock()
        .map_err(|_| "failed to retain live icon handles".to_string())?;
    retained.extend(handles.into_iter().map(|icon| icon.0 as isize));
    Ok(())
}

fn apply_live_window_branding(process_id: u32) -> Result<(), String> {
    let hwnd = find_visible_window(process_id, Duration::from_secs(10))
        .ok_or_else(|| format!("no visible game window found for PID {}", process_id))?;

    let entries = parse_ico_entries(ICO_BYTES)?;
    let big_entry = icon_entry(&entries, &[256, 128, 96, 72, 64, 48, 32, 24, 16])?;
    let small_entry = icon_entry(&entries, &[32, 24, 16])?;

    let big_icon = create_hicon(big_entry, big_entry.width as i32)?;
    let small_icon = create_hicon(small_entry, small_entry.width as i32)?;

    unsafe {
        SendMessageW(
            hwnd,
            WM_SETICON,
            Some(WPARAM(ICON_BIG as usize)),
            Some(LPARAM(big_icon.0 as isize)),
        );
        SendMessageW(
            hwnd,
            WM_SETICON,
            Some(WPARAM(ICON_SMALL as usize)),
            Some(LPARAM(small_icon.0 as isize)),
        );
        SetClassLongPtrW(hwnd, GCLP_HICON, big_icon.0 as isize);
        SetClassLongPtrW(hwnd, GCLP_HICONSM, small_icon.0 as isize);
        SetWindowTextW(hwnd, &HSTRING::from(BRANDED_GAME_WINDOW_TITLE)).map_err(|error| {
            format!(
                "SetWindowTextW failed for '{}': {}",
                BRANDED_GAME_WINDOW_TITLE, error
            )
        })?;
    }

    retain_icon_handles([big_icon, small_icon])?;

    log::info!(
        "[GameIconPatch] Applied live window branding for pid={} hwnd={:?} title='{}' big={}x{} small={}x{}",
        process_id,
        hwnd,
        BRANDED_GAME_WINDOW_TITLE,
        big_entry.width,
        big_entry.height,
        small_entry.width,
        small_entry.height
    );

    Ok(())
}

pub fn apply_game_icon_resource_patch(process_id: u32) -> Result<(), String> {
    for patch in build_startup_patches()? {
        super::patcher::write_memory(process_id, patch.address, &patch.bytes).map_err(|error| {
            format!(
                "failed to patch {} at {:#x}: {}",
                patch.label, patch.address, error
            )
        })?;
    }

    log::info!(
        "[GameIconPatch] Applied startup icon patch for pid={} image_base={:#x}",
        process_id,
        IMAGE_BASE
    );

    Ok(())
}

pub fn spawn_live_window_icon_patch(process_id: u32) {
    thread::spawn(move || {
        if let Err(error) = apply_live_window_branding(process_id) {
            log::warn!(
                "[GameIconPatch] Live window branding upgrade skipped for pid={}: {}",
                process_id,
                error
            );
        }
    });
}
