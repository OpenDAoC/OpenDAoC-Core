// Prevents additional console window on Windows in release, DO NOT REMOVE!!
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
mod commands;
mod constants;
mod tray;

use std::{
    env,
    path::PathBuf,
    sync::{
        atomic::{AtomicBool, AtomicI32},
        Mutex,
    },
    thread,
    time::Duration,
};
use tauri::{menu::Menu, Emitter, Manager, Wry};
use tauri_plugin_window_state::{AppHandleExt, StateFlags};
use tray::Tray;

use error_chain::error_chain;
use tokio_tungstenite::{connect_async, tungstenite::protocol::Message};
use url::Url;

use active_win_pos_rs::get_active_window;

//use pathdiff::diff_paths;
//use raw_window_handle::{HasRawWindowHandle, RawWindowHandle};
//use serde_json::json;
//use std::ffi::CString;
//use std::fs;
//use std::fs::File;
//use std::io::copy;
//use std::io::{self, Write};
//use std::path::PathBuf;
//use std::ptr::null_mut;
//use std::{ffi::c_void, mem::size_of, ptr};
//use tauri::{self, AppHandle, Emitter};
//use tempfile::Builder;

#[cfg(windows)]
use windows::Win32::UI::Controls::{
    WTA_NONCLIENT, WTNCA_NODRAWICON, WTNCA_NOMIRRORHELP, WTNCA_NOSYSMENU,
};
#[cfg(windows)]
use windows::{
    Win32::Foundation::{LPARAM, LRESULT, WPARAM},
    Win32::UI::WindowsAndMessaging::{
        GetWindowLongPtrW, GetWindowLongW, SetWindowLongPtrA, SetWindowLongPtrW, GWL_EXSTYLE,
        SWP_ASYNCWINDOWPOS, SWP_NOACTIVATE, SWP_NOCOPYBITS, SWP_NOOWNERZORDER, SWP_NOSENDCHANGING,
        SWP_NOZORDER, WS_EX_LAYERED, WS_EX_NOACTIVATE, WS_EX_TRANSPARENT,
    },
};

// use zip::ZipArchive;
// use zip_extensions::*;
// extern crate user32;

use inputbot::{BlockInput::*, KeybdKey::*};

//use crate::windows_api::WindowsApi;

pub struct TrayMenu(Mutex<Menu<Wry>>);
pub struct CurrentWindow(AtomicI32);
pub struct KeyPressed(AtomicBool);
pub struct ChatBoxUsed(AtomicBool);

pub struct MouseEnabled(AtomicBool);
use crate::constants::{
    BUG_WINDOW_NAME, CRAFTING_WINDOW_NAME, ENHANCE_WINDOW_NAME, JOURNAL_WINDOW_NAME,
    LAUNCHER_WINDOW_NAME, MAP_WINDOW_NAME, MARKET_WINDOW_NAME,
};
use crate::tray::hide_show;
use crate::{commands::*, constants::HIDE_ALL_NAME};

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

#[derive(serde::Serialize)]
struct Output {
    stdout: String,
    stderr: String,
    status: i32,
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

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let flags = StateFlags::POSITION | StateFlags::SIZE;
    let window_state_plugin = tauri_plugin_window_state::Builder::default().with_state_flags(flags);

    let mut builder = tauri::Builder::default()
        .plugin(tauri_plugin_log::Builder::new().build())
        .plugin(tauri_plugin_window_state::Builder::new().build())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(tauri_plugin_shell::init())
        .plugin(tauri_plugin_http::init())
        .plugin(tauri_plugin_fs::init())
        .plugin(tauri_plugin_dialog::init())
        .plugin(
            tauri_plugin_log::Builder::new()
                .level_for("tokio", log::LevelFilter::Off)
                .level_for("tokio_tungstenite", log::LevelFilter::Off)
                .level_for("tungstenite", log::LevelFilter::Off)
                .level_for("reqwest", log::LevelFilter::Off)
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
        .plugin(tauri_plugin_opener::init())
        .plugin(window_state_plugin.build())
        .manage(CurrentWindow(AtomicI32::new(0)))
        .manage(MouseEnabled(AtomicBool::new(true)))
        .manage(KeyPressed(AtomicBool::new(false)))
        .manage(ChatBoxUsed(AtomicBool::new(false)))
        .plugin(tauri_plugin_websocket::init());
    #[cfg(desktop)]
    {
        //to allow more control over our app
        builder = builder.plugin(tauri_plugin_single_instance::init(|app, args, cwd| {
            let _ = app
                .get_webview_window(LAUNCHER_WINDOW_NAME)
                .expect("no launcher window")
                .set_focus();

            log::debug!("{}, {args:?}, {cwd}", app.package_info().name);
        }));
    }
    builder = builder
        .setup(|app| {
            log::info!("app setup!");

            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();

            _ = craft.destroy();
            _ = map.destroy();
            _ = journal.destroy();
            _ = market.destroy();
            _ = bug.destroy();
            _ = enhance.destroy();
            // setting this seems to fix windows somehow
            // NOTE: this might be a bug?
            //_ = launcher.set_decorations(false);
            //_ = launcher.set_shadow(false);
            let app_clone = app.handle().clone();
            //hide_show(LAUNCHER_WINDOW_NAME, &app_clone);

            _ = Tray::update_tray(app.app_handle());

            let app_clone1 = app.handle().clone();
            let app_clone2 = app.handle().clone();
            let app_clone3 = app.handle().clone();
            let app_clone4 = app.handle().clone();
            let app_clone5 = app.handle().clone();
            let app_clone6 = app.handle().clone();

            // JKey.bind(move || {
            //     if JKey.is_pressed() {
            //         return;
            //     }
            //     match get_active_window() {
            //         Ok(active_window) => {
            //             if active_window.title.as_str().contains("Dark Age of Camelot") {
            //                 // log::debug!("J Key Relased while in DAOC game");
            //                 // let state = app_clone1.state::<KeyPressed>();
            //                 // if !get_key_pressed(state.clone()) {
            //                 //     set_key_pressed(state.clone(), true, &app_clone1);
            //                 let _ = app_clone1.emit(
            //                     "open-window",
            //                     "{\"Type\":4,\"Data\":{\"WindowName\":\"Map\"}}",
            //                 );
            //             }
            //             thread::sleep(Duration::from_millis(100));
            //         }
            //         Err(()) => {
            //             log::error!("error occurred while getting the active window");
            //             thread::sleep(Duration::from_millis(100));
            //         }
            //     }
            // });
            // CKey.bind(move || {
            //     if CKey.is_pressed() {
            //         return;
            //     }
            //     match get_active_window() {
            //         Ok(active_window) => {
            //             if active_window.title.as_str().contains("Dark Age of Camelot") {
            //                 let state = app_clone2.state::<KeyPressed>();
            //                 // if !get_key_pressed(state.clone()) {
            //                 //     log::debug!("C Key Relased while in DAOC game and key not pressed");
            //                 //     set_key_pressed(state.clone(), true, &app_clone2);
            //                 let _ = app_clone2.emit(
            //                     "open-window",
            //                     "{\"Type\":4,\"Data\":{\"WindowName\":\"Craft\"}}",
            //                 );
            //                 //}
            //             }
            //             thread::sleep(Duration::from_millis(100));
            //         }
            //         Err(()) => {
            //             log::error!("error occurred while getting the active window");
            //             thread::sleep(Duration::from_millis(100));
            //         }
            //     }
            //     thread::sleep(Duration::from_millis(100));
            // });

            TabKey.bind(move || {
                let state = app_clone3.state::<KeyPressed>();
                let pressed = get_key_pressed(state.clone());
                if pressed {
                    return;
                }
                if LAltKey.is_pressed() {
                    if !pressed {
                        set_key_pressed(state.clone(), true, &app_clone3);
                        log::debug!("Tab was pressed while alt held and key not pressed");
                        hide_show(HIDE_ALL_NAME, &app_clone3)
                        // let _ = app_clone3.emit(
                        //     "open-window",
                        //     "{\"Type\":4,\"Data\":{\"WindowName\":\"None\"}}",
                        // );
                    }
                    thread::sleep(Duration::from_secs(5));
                    set_key_pressed(state, false, &app_clone3);
                    log::debug!("Done with alt tab");
                    return;
                }
            });

            // EnterKey.bind(move || {
            //     //log::debug!("Typing or finish typing in chatbox");
            //     match get_active_window() {
            //         Ok(active_window) => {
            //             if active_window.title.as_str().contains("Dark Age of Camelot") {
            //                 let state = app_clone4.state::<ChatBoxUsed>();
            //                 if !get_chatbox_used(state.clone()) {
            //                     log::debug!("Chat box use detected");
            //                     set_chatbox_used(state.clone(), true, &app_clone4);
            //                     let _ = app_clone4.emit("typing-chatbox", {});
            //                 }
            //             }
            //         }
            //         Err(()) => {
            //             log::error!("error occurred while getting the active window");
            //         }
            //     }
            // });

            // SlashKey.bind(move || {
            //     //log::debug!("Typing in chatbox");
            //     match get_active_window() {
            //         Ok(active_window) => {
            //             if active_window.title.as_str().contains("Dark Age of Camelot") {
            //                 let state = app_clone5.state::<ChatBoxUsed>();
            //                 if !get_chatbox_used(state.clone()) {
            //                     log::debug!("Chat box use detected");
            //                     set_chatbox_used(state.clone(), true, &app_clone5);
            //                     let _ = app_clone5.emit("typing-chatbox", {});
            //                 }
            //             }
            //         }

            //         Err(()) => {
            //             log::error!("error occurred while getting the active window");
            //         }
            //     }
            // });

            // RBracketKey.bind(move || {
            //     //log::debug!("Typing in chatbox");
            //     match get_active_window() {
            //         Ok(active_window) => {
            //             if active_window.title.as_str().contains("Dark Age of Camelot") {
            //                 let state = app_clone6.state::<ChatBoxUsed>();
            //                 if !get_chatbox_used(state.clone()) {
            //                     log::debug!("Chat box use detected");
            //                     set_chatbox_used(state.clone(), true, &app_clone6);
            //                     let _ = app_clone6.emit("typing-chatbox", {});
            //                 }
            //             }
            //         }
            //         Err(()) => {
            //             log::error!("error occurred while getting the active window");
            //         }
            //     }
            // });

            // app.listen("keybind-pressed",move |event| {
            //     hide_show(payload
            // })

            log::info!("app setup complete!");
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            greet,
            get_token,
            set_token,
            set_btwindow_has_focus,
            write_text_file,
            get_exe_path,
            run_command,
            run_command_async,
            //dotnet_request,
            get_current_window_name,
            get_mouse_enabled,
            set_mouse_enabled,
            open_window,
            open_bt_ui,
            reload_windows
        ]);
    builder
        .build(tauri::generate_context!())
        .expect("error while running tauri application")
        .run(|app, event| {
            if let tauri::RunEvent::WindowEvent {
                event: tauri::WindowEvent::CloseRequested { api, .. },
                label,
                ..
            } = event
            {
                log::debug!("Got close of {}", label);
                if label == JOURNAL_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.hide().unwrap();
                }
                if label == CRAFTING_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.hide().unwrap();
                }
                if label == MARKET_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.hide().unwrap();
                }
                if label == BUG_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.hide().unwrap();
                }
                if label == MAP_WINDOW_NAME {
                    let win = app.get_webview_window(label.as_str()).unwrap();
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    win.hide().unwrap();
                }

                if label == LAUNCHER_WINDOW_NAME {
                    let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                    std::process::exit(0);
                } else {
                    api.prevent_close();
                }
            }

            thread::spawn(move || {
                inputbot::handle_input_events(false);
            });
            let app_clone = app.clone();
            thread::spawn(move || {
                match get_active_window() {
                    Ok(active_window) => {
                        if active_window.title.as_str().contains("Dark Age of Camelot") {
                            let _ = app_clone.emit("isGameActive", "true");
                        }
                    }
                    Err(()) => {
                        log::error!("error occurred while getting the active window");
                    }
                }
                thread::sleep(Duration::from_secs(10));
            });
        });
    // .unwrap_or_else(|err| {
    //     log::error!("Tauri application error: {}", err);
    //     // Don't panic or show error dialog, just log the error
    //     // The application will continue running or exit gracefully
    // });
}
