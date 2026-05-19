use crate::hash::{hash_text, keyed_hash_text};
use anyhow::{Error, Result};
use regex::Regex;
use std::fs::read_to_string;
use std::{collections::HashMap, process::Command};

pub fn get_hwid_id(key: String) -> Result<String> {
    // CPU ID
    let mut hashed_cpuid = String::new();
    let mut hashed_ram = String::new();
    //let mut hashed_mobo = String::new();
    let mut hashed_storage = String::new();
    let mut hashed_net = String::new();
    let mut hashed = String::new();

    log::debug!("[HWID] getting cpu id");
    let cpu_output = Command::new("cat")
        .arg("/proc/cpuinfo")
        .output()
        .expect("failed to execute process");

    let regex = Regex::new(r"model name\s*:\s*(.*)").unwrap();
    let cpu_string = String::from_utf8(cpu_output.stdout).expect("Our bytes should be valid utf8");

    let result = regex.captures_iter(&cpu_string);
    //log::debug!("got cpu result: {:#?}", result);
    for mat in result {
        log::debug!("{:?}", mat.get(1).map_or("No CPU Model", |m| m.as_str()));
        match hash_text(mat.get(1).map_or("No CPU Model", |m| m.as_str())) {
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
        }
    }

    //RAM Part number -- using inxi -am

    // let inxi_output = Command::new("inxi")
    //     .arg("-am")
    //     .output()
    //     .expect("failed to execute process");

    // let regex = Regex::new(r"part-no\s(.*)\s").unwrap();
    // //let string = "part-no: F5-4800S3434A16G serial:";
    // let inxi_string =
    //     String::from_utf8(inxi_output.stdout).expect("Our bytes should be valid utf8");
    // log::debug!("{}",inxi_string);
    // let result = regex.captures_iter(inxi_string.as_str());
    // log::debug!("{:?}", result);
    // for mat in result {
    //     log::debug!("{:?}", mat.get(1).map_or("No Ram Part", |m| m.as_str()));
    //     match hash_text(mat.get(1).map_or("No Ram Part", |m| m.as_str())) {
    //         Ok(hashed) => {
    //             for c in hashed.chars() {
    //                 // Insert a char at the end of string
    //                 hashed_ram.push(c);
    //                 // Insert a string at the end of string
    //             }
    //         }
    //         Err(e) => {
    //             log::debug!("Got hash error {:#?}", e);
    //         }
    //     }
    // }

    // Storage media using -- lsblk -dno serial

    let stor_ser_output = Command::new("lsblk")
        .arg("-dno")
        .arg("serial")
        .output()
        .expect("failed to execute process");

    let storage_serials =
        String::from_utf8(stor_ser_output.stdout).expect("Our bytes should be valid utf8");

    for line in storage_serials.lines() {
        log::debug!("{}", line);
        match hash_text(line) {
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
        }
    }
    // Motherboard
    // match hash_text() {
    //     Ok(hashed) => {
    //         for c in hashed.chars() {
    //             // Insert a char at the end of string
    //             hashed_mobo.push(c);
    //             // Insert a string at the end of string
    //         }
    //     }
    //     Err(e) => {
    //         log::debug!("Got hash error {:#?}", e);
    //     }
    // }

    // Network using -- cat /sys/class/net/*/address

    let net_add_output = Command::new("ip")
        .arg("-br")
        .arg("link")
        .output()
        .expect("failed to execute process");

    log::debug!("{:?}", net_add_output.status.code());

    let network_ids =
        String::from_utf8(net_add_output.stdout).expect("Our bytes should be valid utf8");

    let regex = Regex::new(r"([0-9a-fA-F]{2}:[0-9a-fA-F]{2}:[0-9a-fA-F]{2}:[0-9a-fA-F]{2}:[0-9a-fA-F]{2}:[0-9a-fA-F]{2})").unwrap();

    let result = regex.captures_iter(&network_ids);
    //log::debug!("got cpu result: {:#?}", result);
    for mat in result {
        log::debug!("match: {}", mat.get_match().as_str());
        match hash_text(mat.get_match().as_str()) {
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
        }
    }

    hashed.push('-');
    for c in hashed_cpuid.chars() {
        // Insert a char at the end of string
        hashed.push(c);
        // Insert a string at the end of string
    }
    // hashed.push('-');
    // for c in hashed_ram.chars() {
    //     // Insert a char at the end of string
    //     hashed.push(c);
    //     // Insert a string at the end of string
    // }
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
