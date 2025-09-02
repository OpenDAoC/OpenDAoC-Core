use std::sync::Mutex;

use tauri::{
    menu::{Menu, MenuBuilder, MenuEvent},
    tray::TrayIconBuilder,
    AppHandle, Emitter, Manager, Wry,
};

use anyhow::Result;
use tauri_plugin_window_state::{AppHandleExt, StateFlags};

//use crate::commands;
use crate::{commands::set_current_window, constants::*, CurrentWindow};

use crate::TrayMenu;

pub struct Tray;

pub fn hide_show(open_window: &str, app: &AppHandle) {
    match open_window {
        HIDE_ALL_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Hiding all windows");
            for (l, w) in open_windows {
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        CRAFTING_WINDOW_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing crafting/enhance/salvage");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == CRAFTING_WINDOW_NAME {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    //w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"Craft\"}}",
                );
            }

            set_current_window(app.state::<CurrentWindow>(), 1);
        }

        MAP_WINDOW_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing Map/Journal");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == MAP_WINDOW_NAME {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    //w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"Map\"}}",
                );
            }
            set_current_window(app.state::<CurrentWindow>(), 3);
        }
        BUG_WINDOW_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing bug report");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == "bug".to_string() {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    //w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"Bug\"}}",
                );
            }
            set_current_window(app.state::<CurrentWindow>(), 4);
        }
        MARKET_WINDOW_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing auctionhouse");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == MARKET_WINDOW_NAME.to_string() {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    //w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"MarketExplorer\"}}",
                );
            }
            set_current_window(app.state::<CurrentWindow>(), 5);
        }
        LAUNCHER_WINDOW_NAME => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing launcher");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == LAUNCHER_WINDOW_NAME.to_string() {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.minimize().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"Launcher\"}}",
                );
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        _ => {
            let open_windows = app.webview_windows();
            log::debug!("[Tray] Showing launcher");
            let mut opened_already = false;
            for (l, w) in open_windows {
                if l == LAUNCHER_WINDOW_NAME.to_string() {
                    w.show().unwrap();
                    w.set_always_on_top(true).unwrap();
                    w.set_ignore_cursor_events(false).unwrap();
                    w.set_focus().unwrap();
                    opened_already = true;
                    continue;
                }
                w.hide().unwrap();
                w.set_ignore_cursor_events(true).unwrap();
                w.set_always_on_top(false).unwrap();
            }
            if !opened_already {
                let _ = app.emit(
                    "open-window",
                    "{\"Type\":4,\"Data\":{\"WindowName\":\"Launcher\"}}",
                );
            }
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
    }
}

impl Tray {
    pub fn create_tray_menu(app_handle: &AppHandle) -> Result<Menu<Wry>, tauri::Error> {
        let version = app_handle.package_info().version.to_string();
        let mut builder = MenuBuilder::new(app_handle).text(TRAY_SHOW_LAUNCHER, "Show BT Launcher");
        #[cfg(debug_assertions)]
        {
            builder = builder
                //.text(TRAY_JOURNAL, "Show BT UI Journal")
                .text(TRAY_MAP, "Show BT UI MAP")
                //.text(TRAY_ENHANCE, "Show BT UI Enhance")
                .text(TRAY_CRAFTING, "Show BT UI Crafting")
                .text(TRAY_MARKET, "Show BT UI Market")
                .text(TRAY_RELOAD, "Reload BT Launcher")
                .text(TRAY_HIDE_ALL, "Hide all windows")
                //.text(TRAY_OPEN_DEVTOOLS_JOURNAL, "Open Devtools (Journal window)")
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
            // TRAY_JOURNAL => {
            //     // find the settings window and show it
            //     hide_show(JOURNAL_WINDOW_NAME, app);
            // }
            TRAY_MAP => {
                // find the settings window and show it
                hide_show(MAP_WINDOW_NAME, app);
            }
            TRAY_BUG_REPORT => {
                // find the settings window and show it
                hide_show(BUG_WINDOW_NAME, app);
            }
            // TRAY_ENHANCE => {
            //     // find the settings window and show it
            //     hide_show(TRAY_ENHANCE, app);
            // }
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
            // TRAY_OPEN_DEVTOOLS_JOURNAL => {
            //     let window = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            //     #[cfg(debug_assertions)]
            //     {
            //         window.open_devtools();
            //     }
            //     window.show().unwrap();
            // }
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
            // TRAY_OPEN_DEVTOOLS_ENHANCE => {
            //     let window = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            //     #[cfg(debug_assertions)]
            //     {
            //         window.open_devtools();
            //     }
            //     window.show().unwrap();
            // }
            TRAY_QUIT => {
                // NOTE: we only save position and size so that StateFlags::FULLSCREEN is not saved, as
                // nspanels do not support it
                let _ = app.save_window_state(StateFlags::POSITION | StateFlags::SIZE);
                std::process::exit(0)
            }
            _ => {}
        }
    }
}
