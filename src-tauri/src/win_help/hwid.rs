use wmi::*;

use anyhow::{Error, Result};
use std::collections::HashMap;
use wmi::Variant;

use crate::hash::{hash_text, keyed_hash_text};

pub fn get_hwid_id(key: String) -> Result<String> {
    log::debug!("[HWID] getting cpu id");
    let com_lib = unsafe { COMLibrary::assume_initialized() };

    log::debug!("[HWID] getting new com_lib");
    let wmi_con = WMIConnection::new(com_lib).unwrap();
    log::debug!("[HWID] wmi open");

    // CPU ID
    let mut hashed_cpuid = String::new();
    let mut hashed_ram = String::new();
    let mut hashed_mobo = String::new();
    let mut hashed_storage = String::new();
    let mut hashed_net = String::new();
    let mut hashed = String::new();

    let cpu_res: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("Select * From Win32_processor").unwrap();
    for cpu in cpu_res {
        match cpu.get("ProcessorId").unwrap() {
            Variant::String(id) => match hash_text(id) {
                Ok(hashed) => {
                    for c in hashed.chars() {
                        // Insert a char at the end of string
                        hashed_cpuid.push(c);
                        // Insert a string at the end of string
                    }
                }
                Err(e) => {
                    log::debug!("Got hash error {:#?}", e);
                }
            },
            _ => {}
        }
    }

    //RAM Part number
    let ram_res: Vec<HashMap<String, Variant>> = wmi_con
        .raw_query("Select * From Win32_PhysicalMemory")
        .unwrap();
    for ram in ram_res {
        match ram.get("PartNumber").unwrap() {
            Variant::String(id) => match hash_text(id) {
                Ok(hashed) => {
                    for c in hashed.chars() {
                        // Insert a char at the end of string
                        hashed_ram.push(c);
                        // Insert a string at the end of string
                    }
                }
                Err(e) => {
                    log::debug!("Got hash error {:#?}", e);
                }
            },
            _ => {}
        }
    }

    // Storage media
    let hdd_res: Vec<HashMap<String, Variant>> = wmi_con
        .raw_query("Select * From Win32_PhysicalMedia")
        .unwrap();
    for hdd in hdd_res {
        match hdd.get("SerialNumber").unwrap() {
            Variant::String(id) => match hash_text(id) {
                Ok(hashed) => {
                    for c in hashed.chars() {
                        // Insert a char at the end of string
                        hashed_storage.push(c);
                        // Insert a string at the end of string
                    }
                }
                Err(e) => {
                    log::debug!("Got hash error {:#?}", e);
                }
            },
            _ => {}
        }
    }

    // Motherboard
    let mobo_res: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("SELECT * FROM Win32_BaseBoard").unwrap();
    for mobo in mobo_res {
        match mobo.get("SerialNumber").unwrap() {
            Variant::String(id) => match hash_text(id) {
                Ok(hashed) => {
                    for c in hashed.chars() {
                        // Insert a char at the end of string
                        hashed_mobo.push(c);
                        // Insert a string at the end of string
                    }
                }
                Err(e) => {
                    log::debug!("Got hash error {:#?}", e);
                }
            },
            _ => {}
        }
    }

    let net_res: Vec<HashMap<String, Variant>> = wmi_con
        .raw_query("SELECT * FROM Win32_NetworkAdapter")
        .unwrap();
    for net in net_res {
        match net.get("MACAddress").unwrap() {
            Variant::String(id) => match hash_text(id) {
                Ok(hashed) => {
                    for c in hashed.chars() {
                        // Insert a char at the end of string
                        hashed_net.push(c);
                        // Insert a string at the end of string
                    }
                }
                Err(e) => {
                    log::debug!("Got hash error {:#?}", e);
                }
            },
            _ => {}
        }
    }

    for c in hashed_mobo.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    hashed.push('-');
    for c in hashed_cpuid.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    hashed.push('-');
    for c in hashed_ram.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    hashed.push('-');
    for c in hashed_net.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    hashed.push('-');
    for c in hashed_storage.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    let mut key_trimmed: [u8; 32] = Default::default();
    for i in 0..32 {
        let bytes = key.as_bytes();
        key_trimmed[i] = bytes[i];
    }
    let hashed_hwid = keyed_hash_text(&key_trimmed, &hashed);
    match hashed_hwid {
        Ok(hwid) => Ok(hwid.into()),
        Err(e) => Ok("HWID Error".into()),
    }
}
