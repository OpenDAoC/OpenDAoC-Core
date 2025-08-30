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
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            //let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            log::debug!("[Tray] Hiding all windows");
            let _ = map.hide();
            _ = bug.hide();
            _ = launcher.hide();
            _ = market.hide();
            _ = craft.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(true);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(true);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"None\"}}",
            // );
            set_current_window(launcher, app.state::<CurrentWindow>(), 0);
        }
        CRAFTING_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            log::debug!("[Tray] Showing crafting");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Craft\"}}",
            // );
            //craft.reload();
            let already_open = craft.is_visible().unwrap();
            if already_open {
                craft.set_focus().unwrap();
                return;
            }
            craft.show().unwrap();
            craft.set_focus().unwrap();

            let _ = map.hide();
            _ = bug.hide();
            _ = launcher.hide();
            _ = market.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = craft.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(true);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(false);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            set_current_window(craft, app.state::<CurrentWindow>(), 1);
        }
        // JOURNAL_WINDOW_NAME => {
        //     let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
        //     let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
        //     let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
        //     let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
        //     let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
        //     let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
        //     let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
        //     let already_open = journal.is_visible().unwrap();
        //     //journal.reload();
        //     if already_open {
        //         journal.set_focus().unwrap();
        //         return;
        //     }
        //     journal.show().unwrap();
        //     log::debug!("[Tray] Showing journal");
        //     // let _ = app.emit(
        //     //     "open-window",
        //     //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Journal\"}}",
        //     // );
        //     journal.set_focus().unwrap();

        //     let _ = craft.hide();
        //     _ = launcher.hide();
        //     _ = bug.hide();
        //     _ = market.hide();
        //     _ = map.hide();
        //     _ = enhance.hide();
        //     _ = journal.set_always_on_top(true);
        //     _ = map.set_ignore_cursor_events(true);
        //     _ = bug.set_ignore_cursor_events(true);
        //     _ = launcher.set_ignore_cursor_events(true);
        //     _ = market.set_ignore_cursor_events(true);
        //     _ = craft.set_ignore_cursor_events(true);
        //     _ = journal.set_ignore_cursor_events(false);
        //     _ = enhance.set_ignore_cursor_events(true);
        //     set_current_window(map, app.state::<CurrentWindow>(), 2);
        // }
        MAP_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            let already_open = map.is_visible().unwrap();
            //map.reload();
            if already_open {
                map.set_focus().unwrap();
                return;
            }

            map.show().unwrap();
            log::debug!("[Tray] Showing map");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Map\"}}",
            // );
            map.set_focus().unwrap();

            let _ = craft.hide();
            _ = launcher.hide();
            _ = bug.hide();
            _ = market.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = map.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(false);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(true);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(true);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            set_current_window(map, app.state::<CurrentWindow>(), 3);
        }
        BUG_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            let already_open = bug.is_visible().unwrap();
            //bug.reload();
            if already_open {
                bug.set_focus().unwrap();
                return;
            }
            bug.show().unwrap();
            log::debug!("[Tray] Showing bug report");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Bug\"}}",
            // );
            bug.set_focus().unwrap();

            let _ = craft.hide();
            _ = map.hide();
            _ = launcher.hide();
            _ = market.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = bug.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(false);
            _ = launcher.set_ignore_cursor_events(true);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(true);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            set_current_window(bug, app.state::<CurrentWindow>(), 4);
        }
        MARKET_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            let already_open = market.is_visible().unwrap();
            //market.reload();
            if already_open {
                market.set_focus().unwrap();
                return;
            }
            market.show().unwrap();
            log::debug!("[Tray] Showing market");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"MarketExplorer\"}}",
            // );
            market.set_focus().unwrap();

            let _ = bug.hide();
            _ = map.hide();
            _ = launcher.hide();
            _ = craft.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = market.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(true);
            _ = market.set_ignore_cursor_events(false);
            _ = craft.set_ignore_cursor_events(true);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            set_current_window(market, app.state::<CurrentWindow>(), 5);
        }
        LAUNCHER_WINDOW_NAME => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            // let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            // let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            let already_open = launcher.is_visible().unwrap();
            if already_open {
                launcher.set_focus().unwrap();
                return;
            }
            launcher.show().unwrap();
            launcher.set_focus().unwrap();
            log::debug!("[Tray] Showing launcher");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Launcher\"}}",
            // );
            let _ = craft.hide();
            _ = map.hide();
            _ = bug.hide();
            _ = market.hide();
            // _ = journal.hide();
            // _ = enhance.hide();
            _ = launcher.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(false);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(true);
            // _ = journal.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            // _ = enhance.set_ignore_cursor_events(true);
            set_current_window(launcher, app.state::<CurrentWindow>(), 0);
        }
        // ENHANCE_WINDOW_NAME => {
        //     let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
        //     let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
        //     let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
        //     let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
        //     let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
        //     let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
        //     let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();

        //     log::debug!("[Tray] Showing enhance windows");
        //     let already_open = enhance.is_visible().unwrap();
        //     if already_open {
        //         enhance.set_focus().unwrap();
        //         return;
        //     }
        //     let _ = map.hide();
        //     _ = bug.hide();
        //     _ = launcher.hide();
        //     _ = market.hide();
        //     _ = craft.hide();
        //     _ = journal.hide();
        //     _ = enhance.show();
        //     _ = enhance.set_always_on_top(true);
        //     _ = enhance.set_focus();
        //     _ = map.set_ignore_cursor_events(true);
        //     _ = bug.set_ignore_cursor_events(true);
        //     _ = launcher.set_ignore_cursor_events(true);
        //     _ = market.set_ignore_cursor_events(true);
        //     _ = craft.set_ignore_cursor_events(true);
        //     _ = journal.set_ignore_cursor_events(true);
        //     _ = enhance.set_ignore_cursor_events(false);
        //     set_current_window(launcher, app.state::<CurrentWindow>(), 6);
        // }
        _ => {
            let craft = app.get_webview_window(CRAFTING_WINDOW_NAME).unwrap();
            let map = app.get_webview_window(MAP_WINDOW_NAME).unwrap();
            let bug = app.get_webview_window(BUG_WINDOW_NAME).unwrap();
            let launcher = app.get_webview_window(LAUNCHER_WINDOW_NAME).unwrap();
            let market = app.get_webview_window(MARKET_WINDOW_NAME).unwrap();
            //let journal = app.get_webview_window(JOURNAL_WINDOW_NAME).unwrap();
            //let enhance = app.get_webview_window(ENHANCE_WINDOW_NAME).unwrap();
            let already_open = launcher.is_visible().unwrap();
            if already_open {
                launcher.set_focus().unwrap();
                return;
            }
            launcher.show().unwrap();
            launcher.set_focus().unwrap();
            log::debug!("[Tray] Showing default aka launcher");
            // let _ = app.emit(
            //     "open-window",
            //     "{\"Type\":4,\"Data\":{\"WindowName\":\"Launcher\"}}",
            // );
            let _ = craft.hide();
            _ = map.hide();
            _ = bug.hide();
            _ = market.hide();
            //_ = journal.hide();
            // _ = enhance.hide();
            _ = launcher.set_always_on_top(true);
            _ = map.set_ignore_cursor_events(true);
            _ = bug.set_ignore_cursor_events(true);
            _ = launcher.set_ignore_cursor_events(false);
            _ = market.set_ignore_cursor_events(true);
            _ = craft.set_ignore_cursor_events(true);
            //_ = journal.set_ignore_cursor_events(true);
            //_ = enhance.set_ignore_cursor_events(true);
            set_current_window(launcher, app.state::<CurrentWindow>(), 0);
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
