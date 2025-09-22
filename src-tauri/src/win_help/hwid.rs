use wmi::*;

use anyhow::{Error, Result};
use std::collections::HashMap;
use wmi::Variant;

pub fn get_cpu_id() -> Result<String> {
    log::debug!("[HWID] getting cpu id");
    let com_lib = COMLibrary::new();
    match com_lib {
        Ok(lib) => {
            log::debug!("[HWID] getting new com_lib");
            let wmi_con = WMIConnection::new(lib).unwrap();
            log::debug!("[HWID] wmi open");
            let results: Vec<HashMap<String, Variant>> =
                wmi_con.raw_query("Select * From Win32_processor").unwrap();
            log::debug!("HWID: query results: {:#?}", results);
            for cpu in results {
                log::debug!("HWID: {:#?}", cpu);
            }
        }
        Err(e) => {
            log::debug!("[HWID] Com lib error {}", e);
        }
    }

    Ok("Done".into())
}

pub fn get_hdd_id() -> Result<String> {
    let wmi_con = WMIConnection::new(COMLibrary::new()?)?;
    let results: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("Select * From Win32_processor").unwrap();

    for cpu in results {
        log::debug!("HWID: {:#?}", cpu);
    }

    Ok("Done".into())
}

pub fn get_ram_id() -> Result<String> {
    let wmi_con = WMIConnection::new(COMLibrary::new()?)?;
    let results: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("SELECT * FROM Win32_BaseBoard").unwrap();

    for cpu in results {
        log::debug!("HWID: {:#?}", cpu);
    }

    Ok("Done".into())
}
