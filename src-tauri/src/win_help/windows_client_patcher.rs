use anyhow::{anyhow, Result};
use include_dir::{include_dir, Dir};
use std::fs::{self};
use std::path::{Path, PathBuf};
use tauri::{Emitter, State};

use crate::commands::{get_config, shell_launch_file};
use crate::ConfigState;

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
    launch_camelot_exe(&target_path)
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
