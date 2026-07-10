use serde::{Deserialize, Serialize};
use std::collections::HashMap;
use std::fs;
use std::path::Path;

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ZoneBounds {
    pub zone_id: u32,
    pub offset_x: u32,
    pub offset_y: u32,
    pub width: u32,
    pub height: u32,
}

pub struct ZoneBoundsCache {
    bounds: HashMap<u32, ZoneBounds>,
}

impl ZoneBoundsCache {
    pub fn new() -> Self {
        ZoneBoundsCache {
            bounds: HashMap::new(),
        }
    }

    pub fn load_from_file(&mut self, path: &Path) -> Result<(), String> {
        let bytes = fs::read(path).map_err(|e| format!("Failed to read regions.dat: {}", e))?;
        self.load_from_bytes(&bytes)
    }

    pub fn load_from_bytes(&mut self, bytes: &[u8]) -> Result<(), String> {
        // File may be Windows-1252 encoded; convert lossily to UTF-8.
        let content = String::from_utf8_lossy(&bytes).into_owned();
        self.parse_dat(&content)?;
        Ok(())
    }

    fn parse_dat(&mut self, content: &str) -> Result<(), String> {
        let lines: Vec<&str> = content.lines().collect();
        let mut i = 0;

        while i < lines.len() {
            let line = lines[i].trim();
            i += 1;

            // Look for [regionXXX] headers; skip anything else
            if !line.starts_with("[region") || !line.ends_with(']') {
                continue;
            }
            let region_str = &line[7..line.len() - 1];
            if region_str.parse::<u32>().is_err() {
                // Not a numeric region (e.g. [region_something]) — skip it
                continue;
            }

            while i < lines.len() {
                let line = lines[i].trim();
                i += 1;

                // Stop at next section header
                if line.starts_with('[') {
                    i -= 1;
                    break;
                }

                if line.is_empty() || line.starts_with(';') {
                    continue;
                }

                // Each "zoneN_number=" line starts a zone entry
                if line.starts_with("zone") && line.contains("_number=") {
                    if let Ok(bounds) = self.parse_zone_entry(&lines, &mut i) {
                        self.bounds.insert(bounds.zone_id, bounds);
                    }
                }
            }
        }

        log::info!(
            "[ZoneBounds] Loaded {} unique zones from region.dat",
            self.bounds.len()
        );
        Ok(())
    }

    fn parse_zone_entry(&self, lines: &[&str], idx: &mut usize) -> Result<ZoneBounds, String> {
        let mut zone_id = None;
        let mut offset_x = None;
        let mut offset_y = None;
        let mut width = None;
        let mut height = None;

        // The triggering line is e.g. "zone0_number=125" — extract zone_id and prefix
        let start_line = lines.get(*idx - 1).unwrap_or(&"");
        if start_line.contains("_number=") {
            if let Some(num) = start_line.split('=').nth(1) {
                zone_id = num.trim().parse().ok();
            }
        }

        // Derive prefix ("zone0_", "zone1_", ...) from the line name
        let prefix_end = start_line.find('_').unwrap_or(5);
        let zone_prefix = format!("{}_ ", &start_line[..prefix_end]).replace("_ ", "_");

        // Pre-compute key strings once to avoid per-line allocations
        let key_offsetx = format!("{}offsetx=", zone_prefix);
        let key_offsety = format!("{}offsety=", zone_prefix);
        let key_width = format!("{}width=", zone_prefix);
        let key_height = format!("{}height=", zone_prefix);

        while *idx < lines.len() {
            let line = lines[*idx].trim();
            *idx += 1;

            if line.is_empty() || line.starts_with(';') {
                continue;
            }

            // Stop at next section or next zone entry
            if line.starts_with('[')
                || (line.starts_with("zone") && !line.starts_with(&*zone_prefix))
            {
                *idx -= 1;
                break;
            }

            if line.starts_with(&*key_offsetx) {
                offset_x = line.split('=').nth(1).and_then(|s| s.trim().parse().ok());
            } else if line.starts_with(&*key_offsety) {
                offset_y = line.split('=').nth(1).and_then(|s| s.trim().parse().ok());
            } else if line.starts_with(&*key_width) {
                width = line.split('=').nth(1).and_then(|s| s.trim().parse().ok());
            } else if line.starts_with(&*key_height) {
                height = line.split('=').nth(1).and_then(|s| s.trim().parse().ok());
            }
        }

        Ok(ZoneBounds {
            zone_id: zone_id.ok_or("Missing zone_id")?,
            offset_x: offset_x.ok_or("Missing offset_x")?,
            offset_y: offset_y.ok_or("Missing offset_y")?,
            width: width.ok_or("Missing width")?,
            height: height.ok_or("Missing height")?,
        })
    }

    pub fn get_bounds(&self, zone_id: u32) -> Option<ZoneBounds> {
        self.bounds.get(&zone_id).cloned()
    }

    pub fn get_all_bounds(&self) -> Vec<ZoneBounds> {
        self.bounds.values().cloned().collect()
    }
}
