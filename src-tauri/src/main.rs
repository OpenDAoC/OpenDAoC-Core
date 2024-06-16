// Prevents additional console window on Windows in release, DO NOT REMOVE!!
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use active_win_pos_rs::get_active_window;
use futures_util::{SinkExt, StreamExt};
use std::sync::Arc;
use std::sync::Mutex;
use tauri::State;
use tauri::{command, Window};
use tokio::runtime::Runtime;
use tokio::sync::mpsc;
use tokio_tungstenite::{connect_async, tungstenite::protocol::Message};
use url::Url;
//use std::{fs::File, io::Write};
use error_chain::error_chain;
use serde_json::json;
use std::fs;
use std::fs::File;
use std::io::copy;
use std::io::{self, Write};
use std::{ptr, ffi::c_void, mem::size_of};
use tauri::Event;
use tauri::Manager;
use tempfile::Builder;
use windows::Win32::UI::Controls::SetWindowThemeAttribute;
use windows::Win32::UI::Controls::WTNCA_NODRAWCAPTION;
use windows::Win32::UI::Controls::{WTA_NONCLIENT, WTNCA_NODRAWICON, WTNCA_NOSYSMENU, WTNCA_NOMIRRORHELP};
use windows::{
    Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM},
    Win32::UI::WindowsAndMessaging::{
        GetWindowLongW, WS_EX_LAYERED, WS_EX_TRANSPARENT, SetWindowLongPtrW, SetWindowLongPtrA, GetWindowLongPtrW, GWL_EXSTYLE, WS_EX_NOACTIVATE,
        SWP_ASYNCWINDOWPOS, SWP_NOACTIVATE, SWP_NOCOPYBITS, SWP_NOOWNERZORDER, SWP_NOSENDCHANGING,
        SWP_NOZORDER,
    },
};
use raw_window_handle::{HasRawWindowHandle, RawWindowHandle};
use winapi::um::winuser::{SetForegroundWindow, FindWindowA};
use std::ptr::null_mut;
use std::ffi::CString;

extern crate winapi;
extern crate user32;/*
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
}
// the payload type must implement `Serialize` and `Clone`.
#[derive(Clone, serde::Serialize)]
struct DownloadProgress {
    current_file: String,
}
struct WinThemeAttribute {
    flag: u32,
    mask: u32
  }
static mut TAURI_HWND: Option<HWND> = None;
#[tauri::command]
fn modify_window_style() {//window: tauri::Window) {
    #[cfg(target_os = "windows")]
    {

        
       // let hwnd = window.hwnd();
        unsafe {
            use windows::Win32::UI::WindowsAndMessaging::*;
        /* let hwnd = window.hwnd().unwrap();
            //let hwnd = HWND(window.hwnd().unwrap() as isize);
            let ex_style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE);*/

            /*
            
            let hwnd = window.hwnd().unwrap();
            let nindex = GWL_EXSTYLE;
            let style = GetWindowLongPtrA(hwnd, nindex) as u32 | WS_EX_TOOLWINDOW.0 as u32;
            SetWindowLongPtrA(hwnd, nindex, style as isize);*/

           //let cur_style = GetWindowLongW(hwnd, GWL_EXSTYLE) as u32;
           /* let raw_window_handle = window;//.raw_window_handle();
                if let RawWindowHandle::Win32(handle) = raw_window_handle {
                    TAURI_HWND = Some(HWND(handle.hwnd as isize));
                }*/

                // Replace "window_class_name" and "window_name" with the appropriate values.
                //let window_name = CString::new("VLC Media Player").unwrap();  
                let window_name = CString::new("daoc").unwrap();  
                //Dark Age of Camelot
                unsafe{   
                    let window_handle = user32::FindWindowA(std::ptr::null_mut(), window_name.as_ptr());        
                    user32::SetForegroundWindow(window_handle);
                    user32::ShowWindow(window_handle, 9);       
                }

            /*
            SetWindowLongW(
                hwnd,
                GWL_EXSTYLE,
                (cur_style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE) as i32,
            );
            */
/*
            let win_handle = window.hwnd().unwrap();
            let win_clone = win_handle.clone();
            update_bg_color(&HWND(win_clone.0));*/


        }

       // SetWindowLongPtrW(hwnd, GWL_EXSTYLE, ex_style | WS_EX_NOACTIVATE.0 as isize);
        /*
        let nindex = GWL_EXSTYLE;
        let style = GetWindowLongPtrA(hwnd, nindex) as u32 | WS_EX_TOOLWINDOW.0 as u32;
        SetWindowLongPtrA(hwnd, nindex, style as isize);*/
        /*
        use winapi::um::winuser::{SWP_FRAMECHANGED, SWP_NOMOVE, SWP_NOSIZE, SetWindowPos};
        let hwnd = window.hwnd().unwrap() as HWND;  
        let current_style = unsafe { GetWindowLongPtrA(hwnd, GWL_STYLE) };
        let new_style = current_style;

        unsafe {
            SetWindowLongPtrA(hwnd, GWL_STYLE, new_style as isize);
            SetWindowPos(hwnd, std::ptr::null_mut(), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED);
        }*/
    }
}

#[cfg(target_os = "windows")]
fn update_bg_color(hwnd: &HWND) {
    let flags = WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON;
    let mask  = WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON | WTNCA_NOSYSMENU | WTNCA_NOMIRRORHELP;
    let options = WinThemeAttribute { flag: flags, mask };
  
    unsafe {
      SetWindowThemeAttribute(
        HWND(hwnd.0),
        WTA_NONCLIENT,
        ptr::addr_of!(options) as *const c_void,
        size_of::<WinThemeAttribute>().try_into().unwrap()
      ).unwrap();
    }
}

// Learn more about Tauri commands at https://tauri.app/v1/guides/features/command
#[tauri::command]
fn greet(name: &str) -> String {
    format!("Hello, {}! You've been greeted from Rust!", name)
}

#[tauri::command]
fn is_daoc_active() -> bool {
    match get_active_window() {
        Ok(active_window) => {
            println!("active window: {:#?}", active_window);

            if active_window.title == "BTUI" {
                modify_window_style();
            }
            active_window.app_name == "Dark Age of Camelot" || active_window.title == "BTUI"
        }
        Err(()) => {
            println!("error occurred while getting the active window");
            false
        }
    }
}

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
async fn write_text_file(window: tauri::Window, file_path: String, content: String) {
    println!("WebviewWindow: {}", window.label());
    let mut file = File::create(&file_path);
    //let file = File::open(&file_path);
    //file.expect("REASON").write_all(&content)
    file.expect("REASON").write_all(b"babb, world!!!");
    download_files_from_patchlist(window).await;
}
async fn download_files_from_patchlist(
    window: tauri::Window,
) -> std::result::Result<(), Box<dyn std::error::Error>> {
    let patchlist_url = "https://blackthorn.b-cdn.net/patchlist_stamped.txt";
    let patchlist_text = reqwest::get(patchlist_url).await?.text().await?;
    println!("{}", patchlist_text);

    // Splitting text into lines and downloading each file
    for line in patchlist_text.lines() {
        if let "https://blackthorn.b-cdn.net/" = line {
            println!("Skipping {}", line);
            continue;
        }

        let parts: Vec<&str> = line.split('|').collect();
        let my_data = DownloadProgress {
            current_file: parts[0].to_string(),
        };
        // Serialize the struct to a JSON string
        let serialized_data = serde_json::to_string(&my_data).expect("failed to serialize data");
        window.emit("downloadprogress", Some(json!(serialized_data)));

        let filename = "D:\\games\\opendaoc4\\".to_owned() + parts[0];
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
    window.emit("downloadprogress", Some(json!(serialized_data)));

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

    println!("filename is {}", &path);

    // Creating a new file to write the downloaded content
    let mut file = File::create(&path)?;
    println!("file created");

    // Making a GET request to the URL
    let response = reqwest::get(url).await?;

    // Checking if the request was successful
    if response.status().is_success() {
        println!("successful");
        // Copying the response body to the file
        let content = response.bytes().await?;
        file.write_all(&content)?;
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
        .plugin(tauri_plugin_shell::init())
        .plugin(tauri_plugin_http::init())
        .plugin(tauri_plugin_fs::init())
        .plugin(tauri_plugin_dialog::init())
        .manage(AppState {
            count: Mutex::new(0),
            token: Mutex::new("".to_string()),
        })
        .plugin(tauri_plugin_websocket::init())
        .invoke_handler(tauri::generate_handler![
            greet,
            is_daoc_active,
            get_token,
            set_token,
            write_text_file,
            modify_window_style
        ])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}
