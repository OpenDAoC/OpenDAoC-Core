use wmi::*;

use anyhow::{Error, Result};
use std::collections::HashMap;
use wmi::Variant;

pub fn get_cpu_id() -> Result<String> {
    let wmi_con = WMIConnection::new(COMLibrary::new()?)?;
    let results: Vec<HashMap<String, Variant>> =
        wmi_con.raw_query("Select * From Win32_processor").unwrap();

    for cpu in results {
        log::debug!("HWID: {:#?}", cpu);
    }

    Ok("Done".into())
}
