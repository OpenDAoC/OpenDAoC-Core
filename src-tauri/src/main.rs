#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use active_win_pos_rs::get_active_window;
use futures_util::{SinkExt, StreamExt};
use std::process::Command;
use std::sync::Mutex;
use tauri::State;
use tauri::{command, Window};
use tokio_tungstenite::{connect_async, tungstenite::protocol::Message};
use url::Url;
//use std::{fs::File, io::Write};
use error_chain::error_chain;
use pathdiff::diff_paths;
use raw_window_handle::{HasRawWindowHandle, RawWindowHandle};
use serde_json::json;
use std::env;
use std::ffi::CString;
use std::fs;
use std::fs::File;
use std::io::copy;
use std::io::{self, Write};
use std::path::PathBuf;
use std::ptr::null_mut;
use std::{ffi::c_void, mem::size_of, ptr};
use tauri::{self, AppHandle, Emitter};
use tempfile::Builder;

use windows::Win32::UI::Controls::{
    WTA_NONCLIENT, WTNCA_NODRAWICON, WTNCA_NOMIRRORHELP, WTNCA_NOSYSMENU,
};
use windows::{
    Win32::Foundation::{LPARAM, LRESULT, WPARAM},
    Win32::UI::WindowsAndMessaging::{
        GetWindowLongPtrW, GetWindowLongW, SetWindowLongPtrA, SetWindowLongPtrW, GWL_EXSTYLE,
        SWP_ASYNCWINDOWPOS, SWP_NOACTIVATE, SWP_NOCOPYBITS, SWP_NOOWNERZORDER, SWP_NOSENDCHANGING,
        SWP_NOZORDER, WS_EX_LAYERED, WS_EX_NOACTIVATE, WS_EX_TRANSPARENT,
    },
};
use zip::ZipArchive;
use zip_extensions::*;
extern crate user32;
/*
use crate::{
    windows_api::WindowsApi,
};*/

error_chain! {
     foreign_links {
         Io(std::io::Error);
         HttpRequest(reqwest::Error);
     }
}

type WebSocketStream =
    tokio_tungstenite::WebSocketStream<tokio_tungstenite::MaybeTlsStream<tokio::net::TcpStream>>;

struct AppState {
    count: Mutex<i32>,
    token: Mutex<String>,
    window_has_focus: Mutex<bool>,
}
// the payload type must implement `Serialize` and `Clone`.
#[derive(Clone, serde::Serialize)]
struct DownloadProgress {
    current_file: String,
}
struct WinThemeAttribute {
    flag: u32,
    mask: u32,
}



// Learn more about Tauri commands at https://tauri.app/v1/guides/features/command
#[tauri::command]
fn greet(name: &str) -> String {
    format!("Hello, {}! You've been greeted from Rust!", name)
}
#[derive(serde::Serialize)]
struct Output {
    stdout: String,
    stderr: String,
    status: i32,
}
#[command]
async fn run_command(command: String, mut args: Vec<String>) -> String {
    let cwd = env::current_dir().unwrap();
    println!("Current working directory: {}", cwd.display());

    let current_dir = env::current_dir().unwrap();
    let exe_path = env::current_exe().unwrap();
    let exe_dir = exe_path.parent().unwrap();
    let relative = diff_paths(&exe_dir, &current_dir).unwrap();

    println!("command: {}", command);

    println!(
        "Relative path from current_dir to executable: {}",
        relative.display()
    );

    /*  let full_command_path: PathBuf = relative.join(&command);
        println!("Full command path: {}", full_command_path.display());
    */
    if args.is_empty() {
        println!(
            "args is emptyyyyy: {}",
            relative.to_string_lossy().to_string()
        );
        // args.push(relative.to_string_lossy().to_string());
    } else {
        println!("not empty");
    }

    let output = Command::new(&command)
        .args(&args)
        .output()
        .map_err(|e| e.to_string());
    println!("run_command: {:#?}", output);

    "Done".to_string()
}

#[command]
async fn run_command_async(command: String, mut args: Vec<String>) -> String {
    let cwd = env::current_dir().unwrap();
    println!("Current working directory: {}", cwd.display());

    let current_dir = env::current_dir().unwrap();
    let exe_path = env::current_exe().unwrap();
    let exe_dir = exe_path.parent().unwrap();
    let relative = diff_paths(&exe_dir, &current_dir).unwrap();

    println!("command: {}", command);

    println!(
        "Relative path from current_dir to executable: {}",
        relative.display()
    );

    /*  let full_command_path: PathBuf = relative.join(&command);
        println!("Full command path: {}", full_command_path.display());
    */
    if args.is_empty() {
        println!(
            "args is emptyyyyy: {}",
            relative.to_string_lossy().to_string()
        );
        // args.push(relative.to_string_lossy().to_string());
    } else {
        println!("not empty");
    }

    let _child = Command::new(&command)
        .args(&args)
        .spawn()
        .map_err(|e| e.to_string());

    "Done".to_string()
}
/*
active window: ActiveWindow {
    title: "Dark Age of Camelot © 2001-2021 Electronic Arts Inc. All Rights Reserved.",
    process_path: "D:\\games\\opendaoc2\\game1127.dll",
    app_name: "Dark Age of Camelot",
    window_id: "HWND(200050)",
    process_id: 4428,
    position: WindowPosition {
        x: 0.0,
        y: 0.0,
        width: 3440.0,
        height: 1440.0,
    },
}
    */


#[tauri::command]
fn get_token(state: State<AppState>) -> String {
    let token = state.token.lock().unwrap();
    token.clone()
}

#[tauri::command]
fn set_token(val: &str, state: State<AppState>) {
    let mut token = state.token.lock().unwrap();
    *token = val.to_string()
}

#[tauri::command]
fn set_btwindow_has_focus(val: bool, state: State<AppState>) {
    let mut window_has_focus = state.window_has_focus.lock().unwrap();
    *window_has_focus = val;
    println!("updated window_has_focus to: {}", window_has_focus);
}

#[tauri::command]
fn get_exe_path() -> String {
    let exe_path = std::env::current_exe();
    match exe_path {
        Ok(exe_path) => {
            let exe_path_str = exe_path.to_str().unwrap();
            exe_path_str.to_string()
        }
        Err(_) => "error".to_string(),
    }
}
#[tauri::command]
async fn write_text_file(app: AppHandle, game_path: String, content: String) {
    println!("game_path: {}", game_path);
    //let mut file = File::create(&file_path);
    //let file = File::open(&file_path);
    //file.expect("REASON").write_all(&content)

    /* works
    let zip_path = PathBuf::from("D:/games/opendaoc4/frontiers/NIFS/archive.zip");
    let dest_dir = PathBuf::from("D:/games/opendaoc4/frontiers/NIFS");
    zip_extract(&zip_path, &dest_dir);*/
    // Open the zip file
    /*
        let file = File::open(&zip_path)?;
        let reader = BufReader::new(file);

        // Create a ZipArchive
        let mut archive = ZipArchive::new(reader)?;

        // Extract the archive to the destination directory
        archive.extract(&dest_dir);
    */

    //file.expect("REASON").write_all(b"babb, world!!!");
    download_files_from_patchlist(app, game_path).await;
}

#[tauri::command]
fn dotnet_request(request: &str) -> String {
    tauri_dotnet_bridge_host::process_request(request)
}

#[tauri::command]
fn check_directory_exists(path: String) -> bool {
    let dir_path = std::path::Path::new(&path);
    dir_path.exists() && dir_path.is_dir()
}

async fn download_files_from_patchlist(
    app: AppHandle,
    game_path: String,
) -> std::result::Result<(), Box<dyn std::error::Error>> {
    let patchlist_url = "https://blackthorn.b-cdn.net/patchlist_stamped.txt";
    let patchlist_text = reqwest::get(patchlist_url).await?.text().await?;

    let version_url = "https://blackthorn.b-cdn.net/version.txt";
    let version_text = reqwest::get(version_url).await?.text().await?;

    // Check if version.txt exists and matches the remote version
    let version_path = format!("{}\\version.txt", game_path);
    println!("version_path: {}", version_path);
    if let Ok(local_version) = std::fs::read_to_string(&version_path) {
        println!("Local version file contents: {}", local_version);
        if local_version.trim() == version_text.trim() {
            println!("Version matches, no update needed");
            return Ok(());
        }
    }

    println!("{}", patchlist_text);

    // Splitting text into lines and downloading each file
    for line in patchlist_text.lines() {
        if let "https://blackthorn.b-cdn.net/" = line {
            println!("Skipping {}", line);
            continue;
        }
        if line.contains("zip") == false {
            //println!("Skipping {}", line);
            // continue;
        }
        if line.trim().is_empty() {
            println!("skipping empty line");
            continue;
        }

        let parts: Vec<&str> = line.split('|').collect();
        let my_data = DownloadProgress {
            current_file: parts[0].to_string(),
        };
        // Serialize the struct to a JSON string
        let serialized_data = serde_json::to_string(&my_data).expect("failed to serialize data");
        app.emit("downloadprogress", Some(json!(serialized_data)))
            .unwrap();

        //let filename = "D:\\games\\opendaoc_june\\".to_owned() + parts[0];
        let filename = game_path.to_owned() + "\\" + parts[0];
        let url = "https://blackthorn.b-cdn.net/".to_string() + parts[0];
        println!("Downloading: {}", url);
        download_file(url, filename.to_string()).await?;
    }

    println!("All files downloaded successfully!");

    let my_data = DownloadProgress {
        current_file: "Complete".to_string(),
    };
    // Serialize the struct to a JSON string
    let serialized_data = serde_json::to_string(&my_data).expect("failed to serialize data");
    app.emit("downloadprogress", Some(json!(serialized_data)))
        .unwrap();

    Ok(())
}

async fn download_file(
    url: String,
    path: String,
) -> std::result::Result<(), Box<dyn std::error::Error>> {
    // Extracting filename from URL
    let filename = url.split('/').last().unwrap_or("file");

    if let Some(parent_dir) = std::path::Path::new(&path).parent() {
        if !parent_dir.exists() {
            if let Err(err) = fs::create_dir_all(parent_dir) {
                eprintln!("Error creating directories: {}", err);
                //return;
            }
            println!("Created directories: {:?}", parent_dir);
        } else {
            println!("Directories already exist: {:?}", parent_dir);
        }
    } else {
        eprintln!("Invalid path specified: {}", path);
    }

    println!("filename issss {}", &path);

    // Creating a new file to write the downloaded content
    let mut file = File::create(&path)?;
    println!("file created");

    // Making a GET request to the URL
    let response = reqwest::get(url).await?;

    // Checking if the request was successful
    if response.status().is_success() {
        println!("successful download");
        // Copying the response body to the file
        let content = response.bytes().await?;
        file.write_all(&content)?;

        //\frontiers/NIFS/archive.zip
        let pathc = path.clone();

        if pathc.contains("zip") {
            println!("unzipping");

            let dest_path = &pathc.replace("/archive.zip", "").to_string();
            let zip_path = PathBuf::from(pathc.clone());
            let dest_dir = PathBuf::from(dest_path.clone());
            println!("unzipping to {}", dest_path);
            zip_extract(&zip_path, &dest_dir);

            // let target_path = path.replace("/archive.zip", "/josh");
            println!("unzipped to {}", dest_path);
            // let mut archive = zip::ZipArchive::new(file)?;
            // archive.extract(&target_path)?;
        }
        println!("Downloaded: {}", path);
    } else {
        println!("fail");
        // If the request was not successful, print an error message
        eprintln!("Failed to download {}: {}", path, response.status());
    }

    Ok(())
}
/*
async fn download_files_from_patchlist() -> Result<()> {
    let patchlist_url = "https://blackthorn.b-cdn.net/patchlist_stamped.txt";
    let tmp_dir = Builder::new().prefix("example").tempdir()?;
    //let target = "https://www.rust-lang.org/logos/rust-logo-512x512.png";
    let response = reqwest::get(patchlist_url).await?;

    let mut dest = {
        let fname = response
            .url()
            .path_segments()
            .and_then(|segments| segments.last())
            .and_then(|name| if name.is_empty() { None } else { Some(name) })
            .unwrap_or("tmp.bin");

        println!("file to download: '{}'", fname);
        let fname = "D:\\trash\\patchlist_stamped.txt";//tmp_dir.path().join(fname);
        println!("will be located under: '{:?}'", fname);
        File::create(fname)?
    };
    let content =  response.text().await?;
    copy(&mut content.as_bytes(), &mut dest)?;
    Ok(())
}*/

fn main() {

    tauri::Builder::default()
        .plugin(tauri_plugin_log::Builder::new().build())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(tauri_plugin_shell::init())
        .plugin(tauri_plugin_http::init())
        .plugin(tauri_plugin_fs::init())
        .plugin(tauri_plugin_dialog::init())
        .plugin(
            tauri_plugin_log::Builder::new()
                .target(tauri_plugin_log::Target::new(
                    tauri_plugin_log::TargetKind::LogDir {
                        file_name: Some("logs".to_string()),
                    },
                ))
                .build(),
        )
        .manage(AppState {
            count: Mutex::new(0),
            token: Mutex::new("".to_string()),
            window_has_focus: Mutex::new(false),
        })
        .plugin(tauri_plugin_websocket::init())
        .invoke_handler(tauri::generate_handler![
            greet,
            get_token,
            set_token,
            set_btwindow_has_focus,
            write_text_file,
            get_exe_path,
            run_command,
            run_command_async,
            dotnet_request,
            check_directory_exists
        ])
        .setup(|app| {
            log::info!("app setup!"); 
            

            let app_handle = app.handle().clone();
             
            tauri_dotnet_bridge_host::register_emit(move |event_name, payload| {
                app_handle
                    .emit(event_name, payload)
                    .expect(&format!("Failed to emit event {}", event_name));
            });

            
            log::info!("app setup complete!");
            Ok(())
        })
        .run(tauri::generate_context!())
        .unwrap_or_else(|err| {
            log::error!("Tauri application error: {}", err);
            // Don't panic or show error dialog, just log the error
            // The application will continue running or exit gracefully
        });
}
