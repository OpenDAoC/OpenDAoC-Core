use std::sync::Mutex;

use tauri::{
    menu::{Menu, MenuBuilder, MenuEvent},
    tray::TrayIconBuilder,
    AppHandle, Manager, Wry,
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
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();

            let _ = map.hide();
            _ = bug.hide();
            _ = launcher.hide();
            _ = market.hide();
            _ = craft.hide();
            set_current_window(launcher, app.state::<CurrentWindow>(), 0);
        }
        CRAFTING_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            craft.show().unwrap();
            //player.set_focus().unwrap();

            let _ = map.hide();
            _ = bug.hide();
            _ = launcher.hide();
            _ = market.hide();
            _ = craft.set_always_on_top(true);
            set_current_window(craft, app.state::<CurrentWindow>(), 1);
        }
        JOURNAL_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            map.show().unwrap();
            //guild.set_focus().unwrap();

            let _ = craft.hide();
            _ = launcher.hide();
            _ = bug.hide();
            _ = market.hide();
            _ = map.set_always_on_top(true);
            set_current_window(map, app.state::<CurrentWindow>(), 2);
        }
        BUG_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            bug.show().unwrap();
            //leaderboard.set_focus().unwrap();

            let _ = craft.hide();
            _ = map.hide();
            _ = launcher.hide();
            _ = market.hide();
            _ = bug.set_always_on_top(true);
            set_current_window(bug, app.state::<CurrentWindow>(), 3);
        }
        MARKET_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            market.show().unwrap();
            //leaderboard.set_focus().unwrap();

            let _ = bug.hide();
            _ = map.hide();
            _ = launcher.hide();
            _ = craft.hide();
            _ = market.set_always_on_top(true);
            set_current_window(market, app.state::<CurrentWindow>(), 4);
        }
        _ => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            launcher.show().unwrap();
            //main.set_focus().unwrap();
            let _ = craft.hide();
            _ = map.hide();
            _ = bug.hide();
            _ = market.hide();
            _ = launcher.set_always_on_top(true);
            set_current_window(launcher, app.state::<CurrentWindow>(), 0);
        }
    }
}

impl Tray {
    pub fn create_tray_menu(app_handle: &AppHandle) -> Result<Menu<Wry>, tauri::Error> {
        let version = app_handle.package_info().version.to_string();
        MenuBuilder::new(app_handle)
            .text(TRAY_SHOW_LAUNCHER, "Show BT Herald")
            .text(TRAY_JOURNAL, "Show BT UI Journal/Map")
            .text(TRAY_CRAFTING, "Show BT UI Crafting")
            .text(TRAY_MARKET, "Show BT UI Market")
            .text(TRAY_RELOAD, "Reload BT Launcher")
            .text(TRAY_HIDE_ALL, "Hide all windows")
            .text(
                TRAY_OPEN_DEVTOOLS_LAUNCHER,
                "Open Devtools (Launcher window)",
            )
            .text(TRAY_OPEN_DEVTOOLS_JOURNAL, "Open Devtools (Journal window)")
            .text(TRAY_OPEN_DEVTOOLS_CRAFTING, "Open Devtools (Craft window)")
            .text(TRAY_OPEN_DEVTOOLS_MARKET, "Open Devtools (Market window)")
            .text(TRAY_OPEN_DEVTOOLS_BUG_REPORT, "Open Devtools (Bugs window)")
            .separator()
            .text(BT_UI, format!("BT Launcher v{version}"))
            .text(TRAY_QUIT, "Quit")
            .build()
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
            TRAY_JOURNAL => {
                // find the settings window and show it
                hide_show(JOURNAL_WINDOW_NAME, app);
            }
            TRAY_BUG_REPORT => {
                // find the settings window and show it
                hide_show(BUG_WINDOW_NAME, app);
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
                let window = app.get_webview_window(TRAY_OPEN_DEVTOOLS_LAUNCHER).unwrap();
                window.open_devtools();
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_JOURNAL => {
                let window = app.get_webview_window(TRAY_OPEN_DEVTOOLS_JOURNAL).unwrap();
                window.open_devtools();
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_CRAFTING => {
                let window = app.get_webview_window(TRAY_OPEN_DEVTOOLS_CRAFTING).unwrap();
                window.open_devtools();
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_MARKET => {
                let window = app.get_webview_window(TRAY_OPEN_DEVTOOLS_MARKET).unwrap();
                window.open_devtools();
                window.show().unwrap();
            }
            TRAY_OPEN_DEVTOOLS_BUG_REPORT => {
                let window = app
                    .get_webview_window(TRAY_OPEN_DEVTOOLS_BUG_REPORT)
                    .unwrap();
                window.open_devtools();
                window.show().unwrap();
            }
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
