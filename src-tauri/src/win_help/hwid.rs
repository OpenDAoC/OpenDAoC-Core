use wmi::*;

use anyhow::{Error, Result};
use std::collections::HashMap;
use wmi::Variant;

pub fn get_hwid_id() -> Result<String> {
    log::debug!("[HWID] getting cpu id");
    let com_lib = unsafe { COMLibrary::assume_initialized() };

    log::debug!("[HWID] getting new com_lib");
    let wmi_con = WMIConnection::new(com_lib).unwrap();
    log::debug!("[HWID] wmi open");

    // CPU ID
    let cpu_res: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("Select * From Win32_processor").unwrap();
    for cpu in cpu_res {
        log::debug!("cpuid: {:#?}", cpu.get("ProcessorId").unwrap());
    }

    //RAM Part number
    let ram_res: Vec<HashMap<String, Variant>> = wmi_con
        .raw_query("Select * From Win32_PhysicalMemory")
        .unwrap();
    for ram in ram_res {
        log::debug!("RAM: {:#?}", ram.get("PartNumber"));
    }

    // Storage media
    let hdd_res: Vec<HashMap<String, Variant>> = wmi_con
        .raw_query("Select * From Win32_PhysicalMedia")
        .unwrap();
    for hdd in hdd_res {
        log::debug!("HDD: {:#?}", hdd.get("SerialNumber"));
    }

    // Motherboard
    let mobo_res: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("SELECT * FROM Win32_BaseBoard").unwrap();
    for mobo in mobo_res {
        log::debug!("Mobo: {:#?}", mobo.get("SerialNumber"));
    }

    Ok("Done".into())
}
