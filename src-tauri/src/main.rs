// Prevents additional console window on Windows in release, DO NOT REMOVE!!
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
use active_win_pos_rs::get_active_window;
use std::sync::Mutex;
use tauri::State;
use std::sync::{Arc};
use tauri::{command, Window};
use tokio::runtime::Runtime;
use tokio_tungstenite::{connect_async, tungstenite::protocol::Message};
use futures_util::{SinkExt, StreamExt};
use url::Url;
use tokio::sync::mpsc;
type WebSocketStream = tokio_tungstenite::WebSocketStream<tokio_tungstenite::MaybeTlsStream<tokio::net::TcpStream>>;



struct AppState {
    count: Mutex<i32>,
    token: Mutex<String>,
}

/*
#[tauri::command]
fn modify_window_style(window: tauri::Window) {
    #[cfg(target_os = "windows")]
    {
        use winapi::um::winuser::{SWP_FRAMECHANGED, SWP_NOMOVE, SWP_NOSIZE, SetWindowPos};
        let hwnd = window.hwnd().unwrap() as HWND;
        let current_style = unsafe { GetWindowLongPtrA(hwnd, GWL_STYLE) };
        let new_style = current_style;
        
        unsafe {
            SetWindowLongPtrA(hwnd, GWL_STYLE, new_style as isize);
            SetWindowPos(hwnd, std::ptr::null_mut(), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED);
        }
    }
}
*/
// Learn more about Tauri commands at https://tauri.app/v1/guides/features/command
#[tauri::command]
fn greet(name: &str) -> String {

   
    format!("Hello, {}! You've been greeted from Rust!", name)
}


#[tauri::command]
fn isDAoCActive() -> bool {
   
    match get_active_window() {
        Ok(active_window) => {
            //println!("active window: {:#?}", active_window);

            active_window.app_name == "Dark Age of Camelot" || active_window.title == "BTUI"
        },
        Err(_) => {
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
fn main() {
    tauri::Builder::default()
        .manage(AppState {
            count: Mutex::new(0),
            token: Mutex::new("".to_string()),
        })
        .plugin(tauri_plugin_websocket::init())
        .invoke_handler(tauri::generate_handler![greet, isDAoCActive, get_token, set_token])
        .run(tauri::generate_context!())
        .expect("error while running tauri application");
}
