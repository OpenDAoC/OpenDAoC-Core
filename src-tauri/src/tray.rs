use std::{ptr::null_mut, sync::Mutex, time::Duration};

use tauri::{
    menu::{Menu, MenuBuilder, MenuEvent},
    tray::TrayIconBuilder,
    AppHandle, Emitter, Manager, Wry,
};

use anyhow::Result;

//use crate::commands;
use crate::{
    commands::{get_daoc_pid, set_current_window},
    constants::*,
    CurrentWindow, DAOCProcessId,
};

#[cfg(windows)]
use crate::win_help::window_listener::set_foreground;

#[cfg(unix)]
use crate::nix_help::window_listener::set_foreground;

use crate::TrayMenu;

pub struct Tray;

pub fn hide_show(open_window: &str, app: &AppHandle) {
    match open_window {
        HIDE_ALL_NAME => {
            let open_windows = app.webview_windows();
            log::info!("[Tray] Hiding all windows");

            for (l, w) in open_windows {
                if w.label() == "launcher" || l == "launcher" {
                    let _ = w.minimize();
                    continue;
                }
                log::info!("[Tray] w.hide() {}", l);
                let _ = w.hide();
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        HIDE_OVERLAYS_NAME => {
            // Minimize BTUI overlay windows (map, craft, etc.) but do NOT
            // touch the launcher. Using minimize() (not hide()) so that
            // SHOW_ALL_ACTIVE_NAME can distinguish system-tab-out (minimized)
            // from user-explicitly-closed (hidden via hide_btui_window).
            let open_windows = app.webview_windows();
            log::info!("[Tray] Minimizing overlay windows (leaving launcher)");

            for (l, w) in open_windows {
                if w.label() == "launcher" || l == "launcher" {
                    continue;
                }
                // Only minimize if currently visible — don't touch windows
                // the user already closed (they are hidden, not minimized).
                let is_visible = w.is_visible().unwrap_or(false);
                if is_visible {
                    log::info!("[Tray] w.minimize() {}", l);
                    let _ = w.minimize();
                }
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        SHOW_ALL_ACTIVE_NAME => {
            let open_windows = app.webview_windows();
            log::info!("[Tray] Showing active windows");

            for (l, w) in open_windows {
                if w.label() == "launcher" || l == "launcher" {
                    continue;
                }
                // Only restore windows that were minimized by the OS (e.g. when
                // the game entered exclusive fullscreen). Windows the user
                // explicitly closed are hidden via hide() and will have
                // is_minimized() == false — those must stay hidden.
                let minimized = w.is_minimized().unwrap_or(false);
                if minimized {
                    let _ = w.unminimize();
                    let _ = w.show();
                    log::info!("[Tray] w.unminimize()+show() {}", l);
                }
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        CRAFTING_WINDOW_NAME => {
            process_window_hide_show(app.clone(), CRAFTING_WINDOW_NAME);
        }
        TEMPLATE_WINDOW_NAME => {
            process_window_hide_show(app.clone(), TEMPLATE_WINDOW_NAME);
        }
        MAP_WINDOW_NAME => {
            process_window_hide_show(app.clone(), MAP_WINDOW_NAME);
        }
        REALM_WAR_WINDOW_NAME => {
            process_window_hide_show(app.clone(), REALM_WAR_WINDOW_NAME);
        }
        ENHANCE_WINDOW_NAME => {
            process_window_hide_show(app.clone(), ENHANCE_WINDOW_NAME);
        }
        BUG_WINDOW_NAME => {
            process_window_hide_show(app.clone(), BUG_WINDOW_NAME);
        }
        MARKET_WINDOW_NAME => {
            process_window_hide_show(app.clone(), MARKET_WINDOW_NAME);
        }
        INVENTORY_WINDOW_NAME => {
            process_window_hide_show(app.clone(), INVENTORY_WINDOW_NAME);
        }
        LAUNCHER_WINDOW_NAME => {
            process_window_hide_show(app.clone(), LAUNCHER_WINDOW_NAME);
        }
        _ => {
            process_window_hide_show(app.clone(), LAUNCHER_WINDOW_NAME);
        }
    }
}

impl Tray {
    pub fn create_tray_menu(app_handle: &AppHandle) -> Result<Menu<Wry>, tauri::Error> {
        let version = app_handle.package_info().version.to_string();
        let mut builder = MenuBuilder::new(app_handle)
            .text(TRAY_SHOW_LAUNCHER, "Show BT Launcher")
            .text(TRAY_MAP, "Show BT UI Map")
            .text(TRAY_REALM_WAR_MAP, "Show BT UI Realm War Map")
            .text(TRAY_ENHANCE, "Show BT UI Enhance")
            .text(TRAY_CRAFTING, "Show BT UI Crafting")
            .text(TRAY_HIDE_ALL, "Hide all windows");
        #[cfg(debug_assertions)]
        {
            builder = builder
                //.text(TRAY_JOURNAL, "Show BT UI Journal")
                //.text(TRAY_OPEN_DEVTOOLS_JOURNAL, "Open Devtools (Journal window)")
                .text(TRAY_MARKET, "Show BT UI Market")
                .text(TRAY_RELOAD, "Reload BT Launcher")
                .text(TRAY_OPEN_DEVTOOLS_CRAFTING, "Open Devtools (Craft window)")
                .text(TRAY_OPEN_DEVTOOLS_MAP, "Open Devtools (Map window)")
                .text(TRAY_OPEN_DEVTOOLS_MARKET, "Open Devtools (Market window)")
                //.text(TRAY_OPEN_DEVTOOLS_ENHANCE, "Open Devtools (Enhance window)")
                .text(TRAY_OPEN_DEVTOOLS_BUG_REPORT, "Open Devtools (Bugs window)")
                .text(
                    TRAY_OPEN_DEVTOOLS_LAUNCHER,
                    "Open Devtools (Launcher window)",
                );
        }
        builder = builder
            .separator()
            .text(BT_UI, format!("BT Launcher v{version}"))
            .text(TRAY_QUIT, "Quit");
        builder.build()
    }

    pub fn update_tray(app_handle: &AppHandle) -> Result<()> {
        let menu = Tray::create_tray_menu(app_handle)?;
        let _ = TrayIconBuilder::with_id(BT_UI)
            .menu(&menu)
            .on_menu_event(Self::handle_menu_events)
            .icon(app_handle.default_window_icon().unwrap().clone())
            .build(app_handle)?;
        app_handle.manage(TrayMenu(Mutex::new(menu)));
        //commands::update_tray_icon(app_handle);
        Ok(())
    }

    pub fn handle_menu_events(app: &AppHandle, event: MenuEvent) {
        match event.id().as_ref() {
            TRAY_SHOW_LAUNCHER => {
                hide_show(LAUNCHER_WINDOW_NAME, app);
            }
            TRAY_CRAFTING => {
                // find the settings window and show it
                hide_show(CRAFTING_WINDOW_NAME, app);
            }
            TRAY_MARKET => {
                // find the settings window and show it
                hide_show(MARKET_WINDOW_NAME, app);
            }
            TRAY_MAP => {
                // find the settings window and show it
                hide_show(MAP_WINDOW_NAME, app);
            }
            TRAY_BUG_REPORT => {
                // find the settings window and show it
                hide_show(BUG_WINDOW_NAME, app);
            }
            TRAY_ENHANCE => {
                // find the settings window and show it
                hide_show(CRAFTING_WINDOW_NAME, app);
            }
            TRAY_HIDE_ALL => {
                // find the settings window and show it
                hide_show(HIDE_ALL_NAME, app);
            }
            TRAY_RELOAD => {
                let window = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
                window.eval("window.location.reload();").unwrap();
            }
            TRAY_OPEN_DEVTOOLS_LAUNCHER => {
                let window = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_MAP => {
                let window = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_CRAFTING => {
                let window = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_MARKET => {
                let window = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_BUG_REPORT => {
                let window = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_QUIT => {
                std::process::exit(0)
            }
            _ => {}
        }
    }
}

fn process_window_hide_show(app: AppHandle, window_needed: &str) {
    match window_needed {
        LAUNCHER_WINDOW_NAME => {
            if let Some(win) = app.get_webview_window(LAUNCHER_WINDOW_NAME) {
                let _ = win.unminimize();
                let _ = win.show();
                let _ = win.set_focus();
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        CRAFTING_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Craft\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 1);
        }
        TEMPLATE_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Template\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 1);
        }
        ENHANCE_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Enhance\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 1);
        }
        MAP_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Map\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 2);
        }
        REALM_WAR_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"RealmWarMap\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 2);
        }
        BUG_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Bug\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 3);
        }
        MARKET_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"MarketExplorer\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 4);
        }
        INVENTORY_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Inventory\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 4);
        }
        _ => {
            // Default set to launcher as current window
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
    }
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    unsafe { set_foreground(pid) };
}
