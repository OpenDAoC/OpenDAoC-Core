use anyhow::{anyhow, Result};
use include_dir::{include_dir, Dir};
use tauri::{Emitter, Manager, State};

use std::fs::{self, File};
use std::io;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::time::Duration;
use winreg::enums::*;
use winreg::RegKey;

use crate::commands::{get_config, shell_launch_file};
use crate::ConfigState;

const CLIENT_INSTALLER_DIR_NAME: &str = "client-installer";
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
    for entry in fs::read_dir(src).map_err(|e| anyhow!("Failed to read dir {}: {}", src.display(), e))? {
        let entry = entry?;
        let src_path = entry.path();
        let dst_path = dst.join(entry.file_name());
        if src_path.is_dir() {
            move_dir_contents(&src_path, &dst_path)?;
        } else {
            if fs::rename(&src_path, &dst_path).is_err() {
                fs::copy(&src_path, &dst_path)
                    .map_err(|e| anyhow!("Failed to copy {}: {}", src_path.display(), e))?;
                fs::remove_file(&src_path)
                    .map_err(|e| anyhow!("Failed to remove {}: {}", src_path.display(), e))?;
            }
        }
    }
    Ok(())
}

fn copy_dir_contents(src: &Path, dst: &Path) -> Result<()> {
    fs::create_dir_all(dst)?;
    for entry in fs::read_dir(src).map_err(|e| anyhow!("Failed to read dir {}: {}", src.display(), e))? {
        let entry = entry?;
        let src_path = entry.path();
        let dst_path = dst.join(entry.file_name());
        if src_path.is_dir() {
            copy_dir_contents(&src_path, &dst_path)?;
        } else {
            if let Some(parent) = dst_path.parent() {
                fs::create_dir_all(parent)?;
            }
            fs::copy(&src_path, &dst_path)
                .map_err(|e| anyhow!("Failed to copy {}: {}", src_path.display(), e))?;
        }
    }
    Ok(())
}

fn copy_embedded_client_installer(dst: &Path) -> Result<()> {
    extract_embedded_dir(&EMBEDDED_CLIENT_INSTALLER, dst)
}

fn launch_camelot_exe_with_wait(target_path: &Path, wait: bool) -> Result<()> {
    let camelot = target_path.join("camelot.exe");
    if !camelot.exists() {
        return Err(anyhow!(
            "camelot.exe was not found in '{}' after copying the bundled client files.",
            target_path.display()
        ));
    }

    log::info!(
        "Launching camelot.exe directly from '{}'{}.",
        target_path.display(),
        if wait { " and waiting for it to finish" } else { "" }
    );
    shell_launch_file(&camelot, Some(target_path), false, wait).map_err(|e| anyhow!(e))
}

pub(crate) fn launch_camelot_exe(target_path: &Path) -> Result<()> {
    launch_camelot_exe_with_wait(target_path, false)
}

pub(crate) fn launch_camelot_exe_and_wait(target_path: &Path) -> Result<()> {
    launch_camelot_exe_with_wait(target_path, true)
}

pub(crate) fn ensure_embedded_client_files(target_path: &Path) -> Result<()> {
    if !target_path.exists() {
        fs::create_dir_all(target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    if target_path.join("camelot.exe").exists() {
        return Ok(());
    }

    log::info!(
        "camelot.exe missing in '{}', extracting embedded client files from launcher binary.",
        target_path.display()
    );
    copy_embedded_client_installer(target_path)
}

async fn wait_for_game_dll(target_path: &Path) -> Result<()> {
    let game_dll = target_path.join("game.dll");
    let timeout = Duration::from_secs(30 * 60);
    let interval = Duration::from_secs(1);
    let started = std::time::Instant::now();

    while started.elapsed() < timeout {
        if game_dll.exists() {
            log::info!(
                "game.dll detected in '{}' after camelot.exe patching.",
                target_path.display()
            );
            return Ok(());
        }

        tokio::time::sleep(interval).await;
    }

    Err(anyhow!(
        "Timed out waiting for game.dll to appear in '{}'.",
        target_path.display()
    ))
}

pub async fn install_daoc_from_bundled_client(
    app: &tauri::AppHandle,
    state: State<'_, ConfigState>,
) -> Result<()> {
    let conf = get_config(state.clone());
    let target_path = PathBuf::from(conf.game_path.clone());

    if !target_path.exists() {
        fs::create_dir_all(&target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    let _ = app.emit("install-game-status", "installing");
    log::info!("Preparing embedded client files in '{}'.", target_path.display());
    ensure_embedded_client_files(&target_path)?;

    launch_camelot_exe(&target_path)?;
    wait_for_game_dll(&target_path).await
}

pub async fn setup_daoc_base_client(app: &tauri::AppHandle, state: State<'_, ConfigState>) -> Result<()> {
    let conf = get_config(state.clone());
    let target_path = PathBuf::from(conf.game_path.clone());

    // 1. game.dll present → base client fully patched, nothing to do
    if target_path.join("game.dll").exists() {
        log::info!("DAoC base client already fully installed in '{}'. Skipping.", conf.game_path);
        return Ok(());
    }

    if !target_path.exists() {
        fs::create_dir_all(&target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    // 2. EA subdirectory present (installer just ran) → move files first
    let ea_daoc_dir = target_path
        .join("Electronic Arts")
        .join("Dark Age of Camelot");
    if ea_daoc_dir.join("camelot.exe").exists() {
        log::info!(
            "Found DAoC in EA subdirectory '{}'. Moving files to '{}'...",
            ea_daoc_dir.display(),
            target_path.display()
        );
        move_dir_contents(&ea_daoc_dir, &target_path)?;
        fs::remove_dir_all(target_path.join("Electronic Arts"))
            .map_err(|e| anyhow!("Failed to remove Electronic Arts directory: {}", e))?;
        log::info!("Directory cleanup complete.");
    }

    // 3. camelot.exe present but game.dll missing → patcher was cancelled, re-run it
    if target_path.join("camelot.exe").exists() {
        log::info!("camelot.exe found but game.dll missing — running DAoC patcher.");
        let _ = app.emit("install-game-status", "installing");
        launch_camelot_exe(&target_path)?;
        wait_for_game_dll(&target_path).await?;
        return Ok(());
    }

    // 4. Nothing present → download installer, run it, move files, run patcher
    log::info!("DAoC not found. Downloading installer...");
    let installer_url = "https://downloads.eamythic.com/daoc/installers/DAoCSetup.exe";
    let installer_path = target_path.join("DAoCSetup.exe");

    let _ = app.emit("install-game-status", "downloading");
    let response = reqwest::get(installer_url).await.expect("request failed");
    let body = response.bytes().await.expect("body invalid");
    {
        let mut file = File::create(&installer_path).expect("failed to create file");
        io::copy(&mut body.as_ref(), &mut file).expect("failed to copy content");
    }

    let _ = app.emit("install-game-status", "launching");
    log::info!(
        "Launching DAoC installer directly from '{}'.",
        installer_path.display()
    );
    Command::new(&installer_path)
        .current_dir(&target_path)
        .spawn()
        .map_err(|e| anyhow!("Failed to launch DAoC installer: {}", e))?
        .wait()?;
    log::info!("Installer finished.");
    let _ = fs::remove_file(&installer_path);

    // Move from EA subdir if the installer placed files there
    let ea_daoc_dir = target_path
        .join("Electronic Arts")
        .join("Dark Age of Camelot");
    if ea_daoc_dir.exists() {
        log::info!(
            "Moving files from '{}' to '{}'...",
            ea_daoc_dir.display(),
            target_path.display()
        );
        move_dir_contents(&ea_daoc_dir, &target_path)?;
        fs::remove_dir_all(target_path.join("Electronic Arts"))
            .map_err(|e| anyhow!("Failed to remove Electronic Arts directory: {}", e))?;
        log::info!("Directory cleanup complete.");
    } else {
        log::warn!(
            "Expected install dir '{}' not found. Installer may have used a different path.",
            ea_daoc_dir.display()
        );
    }

    let camelot = target_path.join("camelot.exe");
    if camelot.exists() {
        log::info!("Launching camelot.exe patcher directly from '{}'.", target_path.display());
        let _ = app.emit("install-game-status", "installing");
        launch_camelot_exe(&target_path)?;
        wait_for_game_dll(&target_path).await?;
    } else {
        log::warn!("camelot.exe not found after install.");
    }

    Ok(())
}
