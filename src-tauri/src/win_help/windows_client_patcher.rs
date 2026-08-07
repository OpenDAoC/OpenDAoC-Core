use anyhow::{anyhow, Result};
use include_dir::{include_dir, Dir};
use std::fs::{self};
use std::path::{Path, PathBuf};
use std::thread;
use std::time::{Duration, Instant};
use tauri::{Emitter, State};

use crate::commands::{get_config, shell_launch_file};
use crate::hash::hash_file;
use crate::ConfigState;

#[cfg(windows)]
use regex::Regex;
#[cfg(windows)]
use sysinfo::System;
#[cfg(windows)]
use windows::core::BOOL;
#[cfg(windows)]
use windows::Win32::Foundation::CloseHandle;
use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
#[cfg(windows)]
use windows::Win32::System::Threading::{OpenProcess, TerminateProcess, PROCESS_TERMINATE};
#[cfg(windows)]
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GetWindowTextW, GetWindowThreadProcessId, IsWindowVisible, PostMessageW, WM_CLOSE,
};

static EMBEDDED_CLIENT_INSTALLER: Dir<'_> =
    include_dir!("$CARGO_MANIFEST_DIR/resources/client-installer");
static EMBEDDED_REALMWAR_XML: Dir<'_> = include_dir!("$CARGO_MANIFEST_DIR/../public/realmwar_xml");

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

struct RegionsDatPatch {
    comments: &'static [&'static str],
    lines: &'static [&'static str],
    blank_before: bool,
}

const BYSON_REGIONS_DAT_PATCHES: &[RegionsDatPatch] = &[
    RegionsDatPatch {
        comments: &["; [BT] Custom", "; Dodens Gruva"],
        lines: &[
            "[region246]",
            "zone_count=1",
            "zone_width=256",
            "zone_height=256",
            "zone0_number=246",
            "zone0_left=0",
            "zone0_top=0",
            "zone0_offsetx=18452",
            "zone0_offsety=16125",
            "zone0_width=21707",
            "zone0_height=21707",
            "zone0_desc=",
        ],
        blank_before: false,
    },
    RegionsDatPatch {
        comments: &["; Summoner's Hall"],
        lines: &[
            "[region248]",
            "zone_count=1",
            "zone_width=256",
            "zone_height=256",
            "zone0_number=248",
            "zone0_left=0",
            "zone0_top=0",
            "zone0_offsetx=12000",
            "zone0_offsety=17000",
            "zone0_width=25000",
            "zone0_height=25000",
            "zone0_desc=",
        ],
        blank_before: true,
    },
    RegionsDatPatch {
        comments: &["; Marfach Caverns"],
        lines: &[
            "[region276]",
            "zone_count=1",
            "zone_width=256",
            "zone_height=256",
            "zone0_number=276",
            "zone0_left=0",
            "zone0_top=0",
            "zone0_offsetx=13000",
            "zone0_offsety=18000",
            "zone0_width=20000",
            "zone0_height=20000",
            "zone0_desc=",
        ],
        blank_before: true,
    },
    RegionsDatPatch {
        comments: &["; Hall of the Corrupt"],
        lines: &[
            "[region277]",
            "zone_count=1",
            "zone_width=256",
            "zone_height=256",
            "zone0_number=277",
            "zone0_left=0",
            "zone0_top=0",
            "zone0_offsetx=15000",
            "zone0_offsety=21500",
            "zone0_width=13000",
            "zone0_height=13000",
            "zone0_desc=",
        ],
        blank_before: true,
    },
];

fn trim_ascii_whitespace(line: &[u8]) -> &[u8] {
    let start = line
        .iter()
        .position(|byte| !byte.is_ascii_whitespace())
        .unwrap_or(line.len());
    let end = line
        .iter()
        .rposition(|byte| !byte.is_ascii_whitespace())
        .map(|index| index + 1)
        .unwrap_or(start);
    &line[start..end]
}

fn line_ranges(content: &[u8]) -> Vec<(usize, usize)> {
    let mut ranges = Vec::new();
    let mut start = 0;

    for (index, byte) in content.iter().enumerate() {
        if *byte == b'\n' {
            ranges.push((start, index + 1));
            start = index + 1;
        }
    }

    if start < content.len() {
        ranges.push((start, content.len()));
    }

    ranges
}

fn is_section_header(line: &[u8]) -> bool {
    let line = trim_ascii_whitespace(line);
    line.first() == Some(&b'[') && line.last() == Some(&b']')
}

fn line_ending(content: &[u8]) -> &'static [u8] {
    if content.windows(2).any(|window| window == b"\r\n") {
        b"\r\n"
    } else if content.contains(&b'\n') {
        b"\n"
    } else {
        b"\r\n"
    }
}

fn rendered_lines(lines: &[&str], ending: &[u8]) -> Vec<u8> {
    let mut rendered = Vec::new();
    for line in lines {
        rendered.extend_from_slice(line.as_bytes());
        rendered.extend_from_slice(ending);
    }
    rendered
}

fn rendered_regions_dat_patch(patch: &RegionsDatPatch, ending: &[u8]) -> Vec<u8> {
    rendered_lines(patch.lines, ending)
}

fn ensure_region_comments(content: &mut Vec<u8>, patch: &RegionsDatPatch, ending: &[u8]) -> bool {
    let ranges = line_ranges(content);
    let header = patch.lines[0].as_bytes();
    let Some(header_index) = ranges
        .iter()
        .position(|(start, end)| trim_ascii_whitespace(&content[*start..*end]) == header)
    else {
        return false;
    };

    let mut comment_start = header_index;
    while comment_start > 0 {
        let (start, end) = ranges[comment_start - 1];
        if trim_ascii_whitespace(&content[start..end]).starts_with(b";") {
            comment_start -= 1;
        } else {
            break;
        }
    }

    let expected = rendered_lines(patch.comments, ending);
    let comments_start = ranges[comment_start].0;
    let comments_end = ranges[header_index].0;
    if content[comments_start..comments_end] != expected {
        let mut replacement = Vec::new();
        if patch.blank_before && comment_start > 0 {
            let (start, end) = ranges[comment_start - 1];
            if !trim_ascii_whitespace(&content[start..end]).is_empty() {
                replacement.extend_from_slice(ending);
            }
        }
        replacement.extend_from_slice(&expected);
        content.splice(comments_start..comments_end, replacement);
        return true;
    }

    if patch.blank_before && comment_start > 0 {
        let (start, end) = ranges[comment_start - 1];
        if !trim_ascii_whitespace(&content[start..end]).is_empty() {
            content.splice(comments_start..comments_start, ending.iter().copied());
            return true;
        }
    }

    false
}

fn ensure_blank_line_before_append(content: &mut Vec<u8>, ending: &[u8]) {
    if content.is_empty() {
        return;
    }

    if !content.ends_with(b"\n") {
        content.extend_from_slice(ending);
    }

    let blank_line = [ending, ending].concat();
    if !content.ends_with(&blank_line) {
        content.extend_from_slice(ending);
    }
}

const REALMWAR_FILES: &[&str] = &["realmwar_alb.xml", "realmwar_hib.xml", "realmwar_mid.xml"];

fn sync_custom_ui_realmwar_files(target_path: &Path) -> Result<()> {
    let custom_ui_path = target_path.join("ui").join("custom");
    let atlantis_ui_path = target_path.join("ui").join("atlantis");

    for file_name in REALMWAR_FILES {
        let source_path = atlantis_ui_path.join(file_name);
        let destination_path = custom_ui_path.join(file_name);

        if !source_path.is_file() {
            return Err(anyhow!(
                "Atlantis UI file '{}' is missing",
                source_path.display()
            ));
        }

        let source_hash = hash_file(&source_path).map_err(|error| {
            anyhow!(
                "Failed to hash Atlantis UI file '{}': {}",
                source_path.display(),
                error
            )
        })?;
        let destination_matches = hash_file(&destination_path)
            .map(|destination_hash| destination_hash == source_hash)
            .unwrap_or(false);

        if destination_matches {
            continue;
        }

        fs::copy(&source_path, &destination_path).map_err(|error| {
            anyhow!(
                "Failed to copy '{}' to '{}': {}",
                source_path.display(),
                destination_path.display(),
                error
            )
        })?;
        log::info!(
            "[ClientPatcher] synchronized custom UI file '{}'",
            destination_path.display()
        );
    }

    Ok(())
}

fn sync_bobs_ui_realmwar_files(target_path: &Path) -> Result<()> {
    let custom_ui_path = target_path.join("ui").join("custom");
    fs::create_dir_all(&custom_ui_path).map_err(|error| {
        anyhow!(
            "Failed to create Bobs UI directory '{}': {}",
            custom_ui_path.display(),
            error
        )
    })?;

    for file_name in REALMWAR_FILES {
        let source_file = EMBEDDED_REALMWAR_XML
            .get_file(file_name)
            .ok_or_else(|| anyhow!("Embedded Bobs UI file '{}' is missing", file_name))?;
        let destination_path = custom_ui_path.join(file_name);
        let destination_exists = destination_path.is_file();

        fs::write(&destination_path, source_file.contents()).map_err(|error| {
            anyhow!(
                "Failed to copy Bobs UI file '{}' to '{}': {}",
                file_name,
                destination_path.display(),
                error
            )
        })?;

        if destination_exists {
            log::info!(
                "[ClientPatcher] replaced existing Bobs UI file '{}' with bundled realmwar XML",
                destination_path.display()
            );
        } else {
            log::warn!(
                "[ClientPatcher] Bobs UI file '{}' was not found; copied bundled realmwar XML anyway",
                destination_path.display()
            );
        }
    }

    Ok(())
}

fn apply_regions_dat_patch(content: &mut Vec<u8>, patch: &RegionsDatPatch, ending: &[u8]) -> bool {
    let ranges = line_ranges(content);
    let header = patch.lines[0].as_bytes();
    let Some(header_index) = ranges
        .iter()
        .position(|(start, end)| trim_ascii_whitespace(&content[*start..*end]) == header)
    else {
        ensure_blank_line_before_append(content, ending);
        content.extend_from_slice(&rendered_lines(patch.comments, ending));
        content.extend_from_slice(&rendered_regions_dat_patch(patch, ending));
        return true;
    };

    let section_end = ranges
        .iter()
        .enumerate()
        .skip(header_index + 1)
        .find(|(_, (start, end))| is_section_header(&content[*start..*end]))
        .map(|(index, _)| index)
        .unwrap_or(ranges.len());

    // Keep comments and spacing that belong to the following section. The
    // actual region entry ends at its last non-comment, non-empty line.
    let data_end_index = ranges[header_index..section_end]
        .iter()
        .enumerate()
        .rev()
        .find(|(_, (start, end))| {
            let line = trim_ascii_whitespace(&content[*start..*end]);
            !line.is_empty() && !line.starts_with(b";")
        })
        .map(|(offset, _)| header_index + offset)
        .unwrap_or(header_index);

    let replace_start = ranges[header_index].0;
    let replace_end = ranges[data_end_index].1;
    let rendered = rendered_regions_dat_patch(patch, ending);

    if content[replace_start..replace_end] == rendered {
        return false;
    }

    content.splice(replace_start..replace_end, rendered);
    true
}

fn patch_regions_dat_file(regions_path: &Path, ui_name: &str) -> Result<()> {
    if !regions_path.is_file() {
        log::warn!(
            "[ClientPatcher] {} detected, but '{}' is missing; skipping custom UI regions patch",
            ui_name,
            regions_path.display()
        );
        return Ok(());
    }

    let original = fs::read(regions_path).map_err(|error| {
        anyhow!(
            "Failed to read custom UI regions file '{}': {}",
            regions_path.display(),
            error
        )
    })?;
    let ending = line_ending(&original);
    let mut patched = original.clone();
    let mut changed = false;

    for region_patch in BYSON_REGIONS_DAT_PATCHES {
        changed |= ensure_region_comments(&mut patched, region_patch, ending);
        changed |= apply_regions_dat_patch(&mut patched, region_patch, ending);
    }

    if !changed {
        log::info!(
            "[ClientPatcher] custom UI regions are already up to date in '{}'",
            regions_path.display()
        );
        return Ok(());
    }

    fs::write(regions_path, patched).map_err(|error| {
        anyhow!(
            "Failed to write custom UI regions file '{}': {}",
            regions_path.display(),
            error
        )
    })?;
    log::info!(
        "[ClientPatcher] patched custom UI regions in '{}'",
        regions_path.display()
    );
    Ok(())
}

fn collect_fallback_custom_ui_files(
    directory: &Path,
    regions_paths: &mut Vec<PathBuf>,
    realmwar_paths: &mut Vec<PathBuf>,
) -> Result<()> {
    if !directory.is_dir() {
        return Ok(());
    }

    for entry in fs::read_dir(directory).map_err(|error| {
        anyhow!(
            "Failed to scan fallback custom UI directory '{}': {}",
            directory.display(),
            error
        )
    })? {
        let entry = entry.map_err(|error| {
            anyhow!(
                "Failed to read fallback custom UI entry in '{}': {}",
                directory.display(),
                error
            )
        })?;
        let path = entry.path();
        let file_type = entry.file_type()?;

        if file_type.is_dir() {
            collect_fallback_custom_ui_files(&path, regions_paths, realmwar_paths)?;
            continue;
        }

        if !file_type.is_file() {
            continue;
        }

        let Some(file_name) = path.file_name().and_then(|name| name.to_str()) else {
            continue;
        };

        if file_name.eq_ignore_ascii_case("regions.dat") {
            regions_paths.push(path);
        } else if file_name.to_ascii_lowercase().starts_with("realmwar") {
            realmwar_paths.push(path);
        }
    }

    Ok(())
}

fn replace_fallback_realmwar_file(target_path: &Path, path: &Path) -> Result<()> {
    let Some(file_name) = path.file_name().and_then(|name| name.to_str()) else {
        return Ok(());
    };

    let source_path = target_path.join("ui").join("atlantis").join(file_name);
    if !source_path.is_file() {
        log::warn!(
            "[ClientPatcher] fallback realmwar source '{}' was not found; leaving '{}' unchanged",
            source_path.display(),
            path.display()
        );
        return Ok(());
    }

    let source_hash = hash_file(&source_path).map_err(|error| {
        anyhow!(
            "Failed to hash fallback Atlantis realmwar file '{}': {}",
            source_path.display(),
            error
        )
    })?;
    let destination_matches = hash_file(path)
        .map(|destination_hash| destination_hash == source_hash)
        .unwrap_or(false);

    if destination_matches {
        return Ok(());
    }

    fs::copy(&source_path, path).map_err(|error| {
        anyhow!(
            "Failed to replace fallback realmwar file '{}' from '{}': {}",
            path.display(),
            source_path.display(),
            error
        )
    })?;
    log::info!(
        "[ClientPatcher] replaced fallback realmwar file '{}' from '{}'",
        path.display(),
        source_path.display()
    );
    Ok(())
}

fn patch_fallback_custom_ui(target_path: &Path) -> Result<()> {
    let custom_ui_path = target_path.join("ui").join("custom");
    let mut regions_paths = Vec::new();
    let mut realmwar_paths = Vec::new();
    collect_fallback_custom_ui_files(&custom_ui_path, &mut regions_paths, &mut realmwar_paths)?;

    for regions_path in regions_paths {
        patch_regions_dat_file(&regions_path, "fallback custom UI")?;
    }
    for realmwar_path in realmwar_paths {
        replace_fallback_realmwar_file(target_path, &realmwar_path)?;
    }

    Ok(())
}

pub(crate) fn patch_custom_ui_regions(target_path: &Path) -> Result<()> {
    let custom_ui_path = target_path.join("ui").join("custom");
    let bysan_ui_detected = custom_ui_path.join("bysanUI.exe").is_file();
    let bobs_ui_detected = custom_ui_path.join("Options").join("- Bobs UI -").is_dir();

    let (regions_path, ui_name) = if bysan_ui_detected {
        sync_custom_ui_realmwar_files(target_path)?;
        (custom_ui_path.join("Maps").join("regions.dat"), "BYSAN UI")
    } else if bobs_ui_detected {
        sync_bobs_ui_realmwar_files(target_path)?;
        (custom_ui_path.join("Maps").join("regions.dat"), "Bobs UI")
    } else {
        return patch_fallback_custom_ui(target_path);
    };

    patch_regions_dat_file(&regions_path, ui_name)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn leaves_an_exact_region_entry_unchanged() {
        let ending = b"\r\n";
        let patch = &BYSON_REGIONS_DAT_PATCHES[0];
        let mut content = rendered_regions_dat_patch(patch, ending);
        content.extend_from_slice(b"\r\n; next region\r\n[region248]\r\n");
        let original = content.clone();

        assert!(!apply_regions_dat_patch(&mut content, patch, ending));
        assert_eq!(content, original);
    }

    #[test]
    fn replaces_only_the_region_entry_and_preserves_following_content() {
        let ending = b"\r\n";
        let patch = &BYSON_REGIONS_DAT_PATCHES[0];
        let mut content =
            b"; before\r\n[region246]\r\nzone_count=99\r\n\r\n; next region\r\n[region248]\r\n"
                .to_vec();

        assert!(apply_regions_dat_patch(&mut content, patch, ending));
        assert_eq!(
            content,
            [
                b"; before\r\n".as_slice(),
                rendered_regions_dat_patch(patch, ending).as_slice(),
                b"\r\n; next region\r\n[region248]\r\n".as_slice(),
            ]
            .concat()
        );
    }

    #[test]
    fn appends_a_missing_region_entry() {
        let ending = b"\n";
        let patch = &BYSON_REGIONS_DAT_PATCHES[0];
        let mut content = b"; existing content".to_vec();

        assert!(apply_regions_dat_patch(&mut content, patch, ending));
        assert!(content.ends_with(&rendered_regions_dat_patch(patch, ending)));
    }

    #[test]
    fn restores_region_comments_and_spacing_idempotently() {
        let ending = b"\r\n";
        let mut content = BYSON_REGIONS_DAT_PATCHES
            .iter()
            .flat_map(|patch| rendered_regions_dat_patch(patch, ending))
            .collect::<Vec<_>>();
        let mut changed = false;

        for patch in BYSON_REGIONS_DAT_PATCHES {
            changed |= ensure_region_comments(&mut content, patch, ending);
            changed |= apply_regions_dat_patch(&mut content, patch, ending);
        }

        let mut expected = Vec::new();
        for (index, patch) in BYSON_REGIONS_DAT_PATCHES.iter().enumerate() {
            if index > 0 {
                expected.extend_from_slice(ending);
            }
            expected.extend_from_slice(&rendered_lines(patch.comments, ending));
            expected.extend_from_slice(&rendered_regions_dat_patch(patch, ending));
        }

        assert!(changed);
        assert_eq!(content, expected);

        let mut changed_again = false;
        for patch in BYSON_REGIONS_DAT_PATCHES {
            changed_again |= ensure_region_comments(&mut content, patch, ending);
            changed_again |= apply_regions_dat_patch(&mut content, patch, ending);
        }
        assert!(!changed_again);
    }

    #[test]
    fn synchronizes_custom_realmwar_files_from_atlantis() {
        let temp_dir = tempfile::tempdir().unwrap();
        let target_path = temp_dir.path();
        let custom_ui_path = target_path.join("ui").join("custom");
        let atlantis_ui_path = target_path.join("ui").join("atlantis");
        fs::create_dir_all(&custom_ui_path).unwrap();
        fs::create_dir_all(&atlantis_ui_path).unwrap();

        for file_name in REALMWAR_FILES {
            fs::write(atlantis_ui_path.join(file_name), b"correct").unwrap();
            fs::write(custom_ui_path.join(file_name), b"outdated").unwrap();
        }

        sync_custom_ui_realmwar_files(target_path).unwrap();

        for file_name in REALMWAR_FILES {
            assert_eq!(
                fs::read(custom_ui_path.join(file_name)).unwrap(),
                b"correct"
            );
        }
    }

    #[test]
    fn patches_bobs_ui_regions_and_syncs_realmwar_files() {
        let temp_dir = tempfile::tempdir().unwrap();
        let target_path = temp_dir.path();
        let custom_ui_path = target_path.join("ui").join("custom");
        let bobs_marker = custom_ui_path.join("Options").join("- Bobs UI -");
        let regions_path = custom_ui_path.join("Maps").join("regions.dat");

        fs::create_dir_all(&bobs_marker).unwrap();
        fs::create_dir_all(regions_path.parent().unwrap()).unwrap();
        fs::write(&regions_path, b"[region246]\r\n").unwrap();
        fs::write(
            custom_ui_path.join(REALMWAR_FILES[0]),
            b"outdated realmwar data",
        )
        .unwrap();

        patch_custom_ui_regions(target_path).unwrap();

        let patched = fs::read_to_string(&regions_path).unwrap();
        assert!(patched.contains("; Dodens Gruva\r\n[region246]"));
        assert!(patched.contains("[region277]"));
        for file_name in REALMWAR_FILES {
            let path = target_path.join("ui").join("custom").join(file_name);
            assert!(path.is_file());
            assert_eq!(
                fs::read(path).unwrap(),
                EMBEDDED_REALMWAR_XML
                    .get_file(file_name)
                    .unwrap()
                    .contents()
            );
        }
    }

    #[test]
    fn falls_back_to_matching_custom_ui_files_without_ui_marker() {
        let temp_dir = tempfile::tempdir().unwrap();
        let target_path = temp_dir.path();
        let custom_ui_path = target_path.join("ui").join("custom");
        let atlantis_ui_path = target_path.join("ui").join("atlantis");
        let regions_path = custom_ui_path.join("Maps").join("regions.dat");
        let nested_realmwar_path = custom_ui_path.join("Other").join("realmwar_mid.xml");

        fs::create_dir_all(regions_path.parent().unwrap()).unwrap();
        fs::create_dir_all(nested_realmwar_path.parent().unwrap()).unwrap();
        fs::create_dir_all(&atlantis_ui_path).unwrap();
        fs::write(&regions_path, b"[region246]\r\n").unwrap();
        fs::write(
            custom_ui_path.join("realmwar_alb.xml"),
            b"outdated realmwar data",
        )
        .unwrap();
        fs::write(&nested_realmwar_path, b"outdated nested realmwar data").unwrap();
        fs::write(
            atlantis_ui_path.join("realmwar_alb.xml"),
            b"Atlantis alb data",
        )
        .unwrap();
        fs::write(
            atlantis_ui_path.join("realmwar_mid.xml"),
            b"Atlantis mid data",
        )
        .unwrap();

        patch_custom_ui_regions(target_path).unwrap();

        let patched = fs::read_to_string(&regions_path).unwrap();
        assert!(patched.contains("; Dodens Gruva\r\n[region246]"));
        for path in [
            custom_ui_path.join("realmwar_alb.xml"),
            nested_realmwar_path,
        ] {
            let file_name = path.file_name().unwrap().to_str().unwrap().to_owned();
            assert_eq!(
                fs::read(&path).unwrap(),
                fs::read(atlantis_ui_path.join(file_name)).unwrap()
            );
        }
        assert!(!custom_ui_path.join("realmwar_hib.xml").exists());
    }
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

    search.window_handle.zip(search.window_title)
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
