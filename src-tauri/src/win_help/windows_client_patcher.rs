use anyhow::{anyhow, Result};
use tauri::State;

use std::fs::{self, File};
use std::io::{self, Write};
use std::path::{Path, PathBuf};
use std::process::Command;
use winreg::enums::*;
use winreg::RegKey;

use crate::commands::get_config;
use crate::ConfigState;

#[cfg(windows)]
fn get_daoc_install_path() -> Option<PathBuf> {
    let hklm = RegKey::predef(HKEY_LOCAL_MACHINE);

    // Try the common 64-bit Windows registry path for 32-bit apps
    let path_64 = r"SOFTWARE\WOW6432Node\Electronic Arts\EA Games\Dark Age of Camelot";
    if let Ok(key) = hklm.open_subkey(path_64) {
        if let Ok(val) = key.get_value::<String, _>("InstallDir") {
            return Some(PathBuf::from(val));
        }
    }

    // Fallback to 32-bit Windows path just in case
    let path_32 = r"SOFTWARE\Electronic Arts\EA Games\Dark Age of Camelot";
    if let Ok(key) = hklm.open_subkey(path_32) {
        if let Ok(val) = key.get_value::<String, _>("InstallDir") {
            return Some(PathBuf::from(val));
        }
    }

    None
}

fn copy_dir_all(src: impl AsRef<Path>, dst: impl AsRef<Path>) -> Result<()> {
    fs::create_dir_all(&dst)?;
    for entry in walkdir::WalkDir::new(src.as_ref()) {
        let entry = entry?;
        let ty = entry.file_type();
        let dest_path = dst.as_ref().join(entry.path().strip_prefix(src.as_ref())?);

        if ty.is_dir() {
            fs::create_dir_all(&dest_path)?;
        } else {
            fs::copy(entry.path(), &dest_path)?;
        }
    }
    Ok(())
}

pub async fn setup_daoc_base_client(state: State<'_, ConfigState>) -> Result<()> {
    let conf = get_config(state.clone());

    let target_path = PathBuf::from(conf.game_path.clone());
    let patcher_check = target_path.join("camelot.exe");

    // 1. Check if already installed in our sync target
    if patcher_check.exists() {
        log::info!(
            "DAoC base client is already present in '{}'. Skipping base setup.",
            conf.game_path.clone()
        );
        return Ok(());
    }

    // 2. Check if installed on the system via Windows Registry
    let mut system_install_dir = get_daoc_install_path();

    // 3. Download and Run Installer if not present on system
    if system_install_dir
        .as_ref()
        .map_or(true, |p| !p.join("camelot.exe").exists())
    {
        log::info!("DAoC base client not found on system. Beginning automated setup...");

        // Download the installer
        let installer_url = "https://downloads.eamythic.com/daoc/installers/DAoCSetup.exe";
        let temp_dir = std::env::temp_dir();
        let installer_path = temp_dir.join("DAoCSetup.exe");

        log::info!(
            "Downloading DAoC installer to {}...",
            installer_path.display()
        );

        let mut response = reqwest::get(installer_url).await.expect("request failed");

        let body = response.bytes().await.expect("body invalid");
        log::info!("2");
        let mut file = File::create(&installer_path).expect("failed to create file");
        log::info!("3");
        let mut body_bytes = body.to_vec();
        io::copy(&mut &body_bytes[..], &mut file).expect("failed to copy content");

        log::info!("4");
        // log::info!(
        //     "Installer download complete ({} bytes).",
        //     response.content_length().unwrap()
        // );

        log::info!(
            "Launching DAoC installer. PLEASE NOTE: Proceed with the installation in the UI."
        );
        let mut installer_process = Command::new(&installer_path)
            .spawn()
            .map_err(|e| anyhow!("Failed to launch DAoC installer: {}", e))?;

        installer_process.wait()?;
        log::info!("Installer process finished.");

        // Cleanup the downloaded installer
        let _ = fs::remove_file(installer_path);

        // Re-read the registry in case the user chose a custom install path during setup
        system_install_dir = get_daoc_install_path();
    } else {
        log::info!(
            "Found existing DAoC installation at '{}'.",
            system_install_dir.as_ref().unwrap().display()
        );
    }

    let final_install_dir = system_install_dir.unwrap_or_else(|| {
        log::warn!("Could not find DAoC in registry, falling back to default path.");
        PathBuf::from(r"C:\Program Files (x86)\Electronic Arts\Dark Age of Camelot")
    });

    // 4. Run the Patcher
    let patcher_exe = final_install_dir.join("camelot.exe");
    if !patcher_exe.exists() {
        return Err(anyhow!(
            "Patcher not found at expected location: {}. Did you cancel the installation?",
            patcher_exe.display()
        ));
    }

    log::info!("Launching DAoC patcher. Let it fully patch the game, then CLOSE the patcher window to continue.");
    let mut patcher_process = Command::new(&patcher_exe)
        .current_dir(&final_install_dir)
        .spawn()
        .map_err(|e| anyhow!("Failed to launch DAoC patcher: {}", e))?;

    patcher_process.wait()?;
    log::info!("Patcher process finished.");

    // 5. Copy the installation to the specified game folder
    log::info!(
        "Copying base installation from '{}' to '{}'...",
        final_install_dir.display(),
        target_path.display()
    );
    copy_dir_all(&final_install_dir, &target_path)?;
    log::info!("Base installation copy complete.");

    Ok(())
}
