use anyhow::{anyhow, Result};
use tauri::{Emitter, Manager, State};

use std::fs::{self, File};
use std::io;
use std::path::{Path, PathBuf};
use std::process::Command;
use winreg::enums::*;
use winreg::RegKey;

use crate::commands::get_config;
use crate::ConfigState;

const CLIENT_INSTALLER_DIR_NAME: &str = "client-installer";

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

fn bundled_client_installer_path(app: &tauri::AppHandle) -> Option<PathBuf> {
    let resource_dir = app.path().resource_dir().ok()?;
    let path = resource_dir.join(CLIENT_INSTALLER_DIR_NAME);
    path.exists().then_some(path)
}

pub(crate) fn launch_camelot_exe(target_path: &Path) -> Result<()> {
    let camelot = target_path.join("camelot.exe");
    if !camelot.exists() {
        return Err(anyhow!(
            "camelot.exe was not found in '{}' after copying the bundled client files.",
            target_path.display()
        ));
    }

    log::info!("Launching camelot.exe from '{}'.", target_path.display());
    Command::new("powershell")
        .args([
            "-NoProfile",
            "-Command",
            &format!(
                "Start-Process -FilePath '{}' -WorkingDirectory '{}' -Wait",
                camelot.display(),
                target_path.display()
            ),
        ])
        .spawn()
        .map_err(|e| anyhow!("Failed to launch camelot.exe: {}", e))?
        .wait()?;

    Ok(())
}

pub async fn install_daoc_from_bundled_client(
    app: &tauri::AppHandle,
    state: State<'_, ConfigState>,
) -> Result<()> {
    let conf = get_config(state.clone());
    let target_path = PathBuf::from(conf.game_path.clone());

    let bundled_client_dir = bundled_client_installer_path(app).ok_or_else(|| {
        anyhow!(
            "Missing bundled client installer resource directory: {}",
            CLIENT_INSTALLER_DIR_NAME
        )
    })?;

    if !target_path.exists() {
        fs::create_dir_all(&target_path)
            .map_err(|e| anyhow!("Failed to create game directory: {}", e))?;
    }

    let _ = app.emit("install-game-status", "launching");
    log::info!(
        "Copying bundled client files from '{}' to '{}'.",
        bundled_client_dir.display(),
        target_path.display()
    );
    copy_dir_contents(&bundled_client_dir, &target_path)?;

    launch_camelot_exe(&target_path)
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
        let _ = app.emit("install-game-status", "launching");
        Command::new("powershell")
            .args([
                "-NoProfile",
                "-Command",
                &format!(
                    "Start-Process -FilePath '{}' -WorkingDirectory '{}' -Wait",
                    target_path.join("camelot.exe").display(),
                    target_path.display()
                ),
            ])
            .spawn()
            .map_err(|e| anyhow!("Failed to launch camelot.exe: {}", e))?
            .wait()?;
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
    log::info!("Launching DAoC installer via PowerShell RunAs (elevation).");
    Command::new("powershell")
        .args([
            "-NoProfile",
            "-Command",
            &format!(
                "Start-Process -FilePath '{}' -Verb RunAs -Wait",
                installer_path.display()
            ),
        ])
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
        log::info!("Launching camelot.exe patcher from '{}'.", target_path.display());
        Command::new("powershell")
            .args([
                "-NoProfile",
                "-Command",
                &format!(
                    "Start-Process -FilePath '{}' -WorkingDirectory '{}' -Wait",
                    camelot.display(),
                    target_path.display()
                ),
            ])
            .spawn()
            .map_err(|e| anyhow!("Failed to launch camelot.exe: {}", e))?
            .wait()?;
    } else {
        log::warn!("camelot.exe not found after install.");
    }

    Ok(())
}
