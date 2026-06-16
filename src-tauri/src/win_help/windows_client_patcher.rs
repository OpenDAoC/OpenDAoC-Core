use anyhow::{anyhow, Result};
use include_dir::{include_dir, Dir};
use std::fs::{self};
use std::path::{Path, PathBuf};
use std::thread;
use std::time::{Duration, Instant};
use tauri::{Emitter, State};

use crate::commands::{get_config, shell_launch_file};
use crate::ConfigState;

#[cfg(windows)]
use regex::Regex;
#[cfg(windows)]
use sysinfo::System;
#[cfg(windows)]
use windows::core::BOOL;
use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
#[cfg(windows)]
use windows::Win32::Foundation::CloseHandle;
#[cfg(windows)]
use windows::Win32::System::Threading::{OpenProcess, TerminateProcess, PROCESS_TERMINATE};
#[cfg(windows)]
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindowTextW, GetWindowThreadProcessId, IsWindowVisible, PostMessageW, WM_CLOSE,
};

static EMBEDDED_CLIENT_INSTALLER: Dir<'_> =
    include_dir!("$CARGO_MANIFEST_DIR/resources/client-installer");

fn extract_embedded_dir(dir: &Dir<'_>, dst: &Path) -> Result<()> {
    fs::create_dir_all(dst)?;

    for file in dir.files() {
        let dst_path = dst.join(file.path());
        if let Some(parent) = dst_path.parent() {
            fs::create_dir_all(parent)?;
        }

        fs::write(&dst_path, file.contents())
            .map_err(|e| anyhow!("Failed to write {}: {}", dst_path.display(), e))?;
    }

    for child in dir.dirs() {
        let child_dst = dst.join(child.path());
        extract_embedded_dir(child, &child_dst)?;
    }

    Ok(())
}

fn move_dir_contents(src: &Path, dst: &Path) -> Result<()> {
    fs::create_dir_all(dst)?;
    for entry in
        fs::read_dir(src).map_err(|e| anyhow!("Failed to read dir {}: {}", src.display(), e))?
    {
        let entry = entry?;
        let src_path = entry.path();
        let dst_path = dst.join(entry.file_name());
        if src_path.is_dir() {
            move_dir_contents(&src_path, &dst_path)?;
        } else if fs::rename(&src_path, &dst_path).is_err() {
            fs::copy(&src_path, &dst_path)
                .map_err(|e| anyhow!("Failed to copy {}: {}", src_path.display(), e))?;
            fs::remove_file(&src_path)
                .map_err(|e| anyhow!("Failed to remove {}: {}", src_path.display(), e))?;
        }
    }
    Ok(())
}

fn normalize_game_directory(target_path: &Path) -> Result<()> {
    if !target_path.exists() {
        fs::create_dir_all(target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    let ea_daoc_dir = target_path
        .join("Electronic Arts")
        .join("Dark Age of Camelot");
    if ea_daoc_dir.join("camelot.exe").exists() {
        log::info!(
            "Found DAoC in EA subdirectory '{}'. Moving files to '{}'...",
            ea_daoc_dir.display(),
            target_path.display()
        );
        move_dir_contents(&ea_daoc_dir, target_path)?;
        fs::remove_dir_all(target_path.join("Electronic Arts"))
            .map_err(|e| anyhow!("Failed to remove Electronic Arts directory: {}", e))?;
        log::info!("Directory cleanup complete.");
    }

    Ok(())
}

pub(crate) fn has_camelot_exe(target_path: &Path) -> bool {
    target_path.join("camelot.exe").exists()
}

#[cfg(windows)]
fn is_camelot_patcher_process_name(value: &str) -> bool {
    value.eq_ignore_ascii_case("camelot.exe") || value.eq_ignore_ascii_case("camelot.bin")
}

pub(crate) fn launch_camelot_exe(target_path: &Path) -> Result<()> {
    let camelot = target_path.join("camelot.exe");
    if !camelot.exists() {
        return Err(anyhow!(
            "camelot.exe was not found in '{}'.",
            target_path.display()
        ));
    }

    log::info!(
        "Launching camelot.exe directly from '{}'.",
        target_path.display()
    );
    shell_launch_file(&camelot, Some(target_path), false, false).map_err(anyhow::Error::msg)
}

#[cfg(windows)]
#[derive(Default)]
struct PatcherWindowSearch {
    window_handle: Option<HWND>,
    window_title: Option<String>,
}

#[cfg(windows)]
extern "system" fn enum_patcher_window_callback(hwnd: HWND, lparam: LPARAM) -> BOOL {
    let search = unsafe { &mut *(lparam.0 as *mut PatcherWindowSearch) };
    if !unsafe { IsWindowVisible(hwnd) }.as_bool() {
        return BOOL(1);
    }

    let mut title_buffer = vec![0u16; 512];
    let title_length = unsafe { GetWindowTextW(hwnd, title_buffer.as_mut()) };
    if title_length <= 0 {
        return BOOL(1);
    }

    let window_title = String::from_utf16_lossy(&title_buffer[..title_length as usize]);
    if !window_title.to_ascii_lowercase().contains("mythic patcher") {
        return BOOL(1);
    }

    search.window_handle = Some(hwnd);
    search.window_title = Some(window_title);
    BOOL(0)
}

#[cfg(windows)]
fn find_camelot_patcher_window() -> Option<(HWND, String)> {
    let mut search = PatcherWindowSearch {
        window_handle: None,
        window_title: None,
    };

    unsafe {
        let _ = EnumWindows(
            Some(enum_patcher_window_callback),
            LPARAM(&mut search as *mut _ as isize),
        );
    }

    search
        .window_handle
        .zip(search.window_title)
}

#[cfg(windows)]
fn patcher_window_process_id(hwnd: HWND) -> Option<u32> {
    let mut process_id = 0u32;
    unsafe {
        GetWindowThreadProcessId(hwnd, Some(&mut process_id));
    }
    (process_id != 0).then_some(process_id)
}

#[cfg(windows)]
fn camelot_process_ids(system: &System) -> Vec<u32> {
    system
        .processes()
        .iter()
        .filter_map(|(pid, process)| {
            let process_name = process.name().to_string_lossy();
            let matches = is_camelot_patcher_process_name(&process_name)
                || process
                    .exe()
                    .and_then(|path| path.file_name())
                    .map(|name| is_camelot_patcher_process_name(&name.to_string_lossy()))
                    .unwrap_or(false);
            matches.then_some(pid.as_u32())
        })
        .collect()
}

#[cfg(windows)]
fn terminate_processes(process_ids: &[u32]) {
    for process_id in process_ids {
        unsafe {
            match OpenProcess(PROCESS_TERMINATE, false, *process_id) {
                Ok(handle) => {
                    let _ = TerminateProcess(handle, 0);
                    let _ = CloseHandle(handle);
                }
                Err(error) => {
                    log::warn!(
                        "[Installer] Failed to open camelot.exe for termination pid={} error={}",
                        process_id,
                        error
                    );
                }
            }
        }
    }
}

#[cfg(windows)]
fn spawn_camelot_patcher_monitor(app: tauri::AppHandle) {
    thread::spawn(move || {
        let percent_regex = Regex::new(r"(?i)(\d{1,3})%\s+mythic patcher").ok();
        let mut system = System::new_all();
        let mut has_seen_patcher_window = false;
        let mut last_status = String::new();
        let started_at = Instant::now();

        loop {
            if started_at.elapsed() > Duration::from_secs(30 * 60) {
                let _ = app.emit("install-game-status", "installing");
                break;
            }

            if let Some((hwnd, window_title)) = find_camelot_patcher_window() {
                has_seen_patcher_window = true;
                let normalized_title = window_title.trim().to_string();

                if normalized_title != last_status {
                    let status = if let Some(regex) = &percent_regex {
                        if let Some(captures) = regex.captures(&normalized_title) {
                            let percent = captures.get(1).map(|m| m.as_str()).unwrap_or("0");
                            format!("patching:{percent}")
                        } else {
                            "installing".to_string()
                        }
                    } else {
                        "installing".to_string()
                    };

                    last_status = normalized_title.clone();
                    let _ = app.emit("install-game-status", status);
                }

                let patch_complete = percent_regex
                    .as_ref()
                    .and_then(|regex| regex.captures(&normalized_title))
                    .and_then(|captures| captures.get(1))
                    .and_then(|value| value.as_str().parse::<u32>().ok())
                    .map(|percent| percent >= 100)
                    .unwrap_or(false);

                if patch_complete {
                    let _ = app.emit("install-game-status", "closing");
                    system.refresh_all();
                    let process_ids_before_close = camelot_process_ids(&system);
                    unsafe {
                        let _ = PostMessageW(Some(hwnd), WM_CLOSE, WPARAM(0), LPARAM(0));
                    }
                    let close_deadline = Instant::now() + Duration::from_secs(1);
                    loop {
                        thread::sleep(Duration::from_millis(100));
                        system.refresh_all();
                        let remaining_process_ids = camelot_process_ids(&system);
                        if remaining_process_ids.is_empty() {
                            return;
                        }

                        if Instant::now() >= close_deadline {
                            log::warn!(
                            "[Installer] camelot.exe ignored WM_CLOSE; terminating remaining processes {:?}",
                            remaining_process_ids
                        );
                            let mut termination_targets = Vec::new();
                            if let Some(window_process_id) = patcher_window_process_id(hwnd) {
                                termination_targets.push(window_process_id);
                            }
                            for process_id in &remaining_process_ids {
                                if !termination_targets.contains(process_id) {
                                    termination_targets.push(*process_id);
                                }
                            }
                            if termination_targets.is_empty() {
                                termination_targets = process_ids_before_close;
                            }
                            terminate_processes(&termination_targets);
                            thread::sleep(Duration::from_secs(1));
                            if find_camelot_patcher_window().is_some() {
                                log::warn!(
                                    "[Installer] Mythic Patcher window still visible after process termination fallback"
                                );
                                let _ = app.emit("install-game-status", "close_failed");
                            }
                            return;
                        }
                    }
                }
            } else if has_seen_patcher_window {
                system.refresh_all();
                let camelot_still_running = !camelot_process_ids(&system).is_empty();

                if !camelot_still_running {
                    break;
                }
            }

            thread::sleep(Duration::from_secs(1));
        }
    });
}

pub(crate) fn ensure_embedded_client_files(target_path: &Path) -> Result<()> {
    if !target_path.exists() {
        fs::create_dir_all(target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    if has_camelot_exe(target_path) {
        return Ok(());
    }

    log::info!(
        "camelot.exe missing in '{}', extracting embedded client files from launcher binary.",
        target_path.display()
    );
    extract_embedded_dir(&EMBEDDED_CLIENT_INSTALLER, target_path)
}

pub async fn install_daoc_from_bundled_client(
    app: &tauri::AppHandle,
    state: State<'_, ConfigState>,
) -> Result<()> {
    let conf = get_config(state.clone());
    if conf.game_path.trim().is_empty() {
        return Err(anyhow!("Game path is empty."));
    }

    let target_path = PathBuf::from(conf.game_path.clone());
    normalize_game_directory(&target_path)?;

    let _ = app.emit("install-game-status", "installing");
    ensure_embedded_client_files(&target_path)?;
    launch_camelot_exe(&target_path)?;
    spawn_camelot_patcher_monitor(app.clone());
    Ok(())
}

pub async fn setup_daoc_base_client(
    _app: &tauri::AppHandle,
    state: State<'_, ConfigState>,
) -> Result<()> {
    let conf = get_config(state.clone());
    if conf.game_path.trim().is_empty() {
        return Err(anyhow!("Game path is empty."));
    }

    let target_path = PathBuf::from(conf.game_path.clone());
    normalize_game_directory(&target_path)?;

    if has_camelot_exe(&target_path) {
        log::info!(
            "camelot.exe found in '{}'. Base client bootstrap is ready.",
            conf.game_path
        );
        return Ok(());
    }

    Err(anyhow!(
        "camelot.exe was not found in '{}'. Click Install Game first.",
        conf.game_path
    ))
}
