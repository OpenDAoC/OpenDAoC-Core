use std::{ptr::null_mut, sync::Mutex, time::Duration};

// Labels of BTUI overlay windows that were hidden by HIDE_OVERLAYS so that
// SHOW_ALL_ACTIVE can restore exactly those windows.  This is preferred over
// relying on is_minimized(), which returns false for skip_taskbar windows that
// were minimized via minimize() (they become hidden, not iconified).
static OVERLAY_RESTORE_LIST: Mutex<Vec<String>> = Mutex::new(Vec::new());

fn hide_overlay_window_for_restore(
    restore_list: &mut Vec<String>,
    label: &str,
    window: &tauri::WebviewWindow,
) {
    let is_visible = window.is_visible().unwrap_or(false);
    if is_visible && !restore_list.contains(&label.to_string()) {
        log::info!("[Tray] w.hide() overlay {}", label);
        let _ = window.hide();
        restore_list.push(label.to_string());
    }
}

fn restore_overlay_window(window: &tauri::WebviewWindow, label: &str) {
    let _ = window.set_always_on_top(true);
    if label.eq_ignore_ascii_case("floatingui") {
        let _ = window.set_ignore_cursor_events(true);
    }
    let _ = window.show();
    log::info!("[Tray] w.show() overlay {}", label);
    #[cfg(windows)]
    if let Ok(hwnd) = window.hwnd() {
        unsafe {
            crate::win_help::overlay_focus::apply_noactivate(hwnd.0 as isize);
        }
    }
}

pub fn hide_floating_ui_overlay(app: &AppHandle) {
    let mut restore_list = OVERLAY_RESTORE_LIST.lock().unwrap();
    if let Some(window) = app.get_webview_window("floatingui") {
        hide_overlay_window_for_restore(&mut restore_list, "floatingui", &window);
    }
}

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

#[cfg(target_os = "linux")]
use crate::nix_help::window_listener::set_foreground;

use crate::TrayMenu;

#[cfg(windows)]
fn focus_game_window(pid: u32) {
    set_foreground(pid);
}

#[cfg(target_os = "linux")]
fn focus_game_window(pid: u32) {
    if let Err(err) = set_foreground(pid) {
        log::warn!("[Tray] Failed to focus DAoC window: {}", err);
    }
}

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
            // Hide BTUI overlay windows but leave the launcher untouched.
            // We use hide() (not minimize()) because BTUI windows have
            // skip_taskbar=true, which means minimize() does not make
            // is_minimized() return true — the window just becomes invisible.
            // We track which labels we hide so SHOW_ALL_ACTIVE can restore them.
            let mut restore_list = OVERLAY_RESTORE_LIST.lock().unwrap();
            let open_windows = app.webview_windows();
            log::info!("[Tray] Hiding overlay windows (leaving launcher)");

            for (l, w) in open_windows {
                if w.label() == "launcher"
                    || l == "launcher"
                    || l == "floatinguipositioneditor"
                {
                    continue;
                }
                hide_overlay_window_for_restore(&mut restore_list, &l, &w);
            }
            drop(restore_list);
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
        SHOW_ALL_ACTIVE_NAME => {
            // Drain the list of windows we hid in HIDE_OVERLAYS.
            let to_restore: Vec<String> = {
                let mut list = OVERLAY_RESTORE_LIST.lock().unwrap();
                list.drain(..).collect()
            };
            log::info!(
                "[Tray] Showing active windows, restore list: {:?}",
                to_restore
            );

            // Arm the debounce BEFORE the show loop. Each w.show() call is
            // synchronous (blocks on a cross-thread SendMessage). While blocked,
            // Windows delivers WinEvent callbacks re-entrantly to the hook
            // thread. Those callbacks can hit the "Other" branch and call
            // HIDE_OVERLAYS, immediately re-hiding the window that was just
            // shown. Arming the debounce here suppresses those re-entrant hides.
            #[cfg(windows)]
            if !to_restore.is_empty() {
                crate::win_help::window_listener::note_overlays_shown();
            }

            let mut any_restored = false;

            // Restore windows tracked by our own hide-list.
            for label in &to_restore {
                if let Some(w) = app.get_webview_window(label) {
                    restore_overlay_window(&w, label);
                    any_restored = true;
                }
            }

            // Floating UI should always be available while the game has focus,
            // even if it was created before the first hide/show restore cycle
            // and therefore never landed in the tracked restore list.
            if let Some(w) = app.get_webview_window("floatingui") {
                let is_visible = w.is_visible().unwrap_or(false);
                if !is_visible {
                    let _ = w.set_ignore_cursor_events(true);
                    restore_overlay_window(&w, "floatingui");
                    any_restored = true;
                }
            }

            // Also handle windows genuinely minimised by the OS (e.g. the game
            // entered exclusive fullscreen) which were not tracked by our list.
            let open_windows = app.webview_windows();
            for (l, w) in open_windows {
                if w.label() == "launcher" || l == "launcher" {
                    continue;
                }
                if to_restore.contains(&l) {
                    continue; // already handled above
                }
                let minimized = w.is_minimized().unwrap_or(false);
                if minimized {
                    let _ = w.unminimize();
                    restore_overlay_window(&w, &l);
                    any_restored = true;
                }
            }

            set_current_window(app.state::<CurrentWindow>(), 0);
            // show()/unminimize() transiently steal the foreground. Hand it
            // straight back so the overlays stay visible (always_on_top) but
            // keyboard input stays with the game.
            if any_restored {
                // Record the show time BEFORE calling set_foreground so the
                // debounce in event_callback covers events queued by set_foreground.
                #[cfg(windows)]
                crate::win_help::window_listener::note_overlays_shown();
                let pid = get_daoc_pid(app.state::<DAOCProcessId>());
                focus_game_window(pid);
            }
        }
        CRAFTING_WINDOW_NAME => {
            process_window_hide_show(app.clone(), CRAFTING_WINDOW_NAME);
        }
        CHARACTER_PAGE_WINDOW_NAME => {
            process_window_hide_show(app.clone(), CHARACTER_PAGE_WINDOW_NAME);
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
        SEQUENCES_WINDOW_NAME => {
            process_window_hide_show(app.clone(), SEQUENCES_WINDOW_NAME);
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
            //.text(TRAY_SEQUENCES, "Show BT UI Sequences")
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
                    TRAY_OPEN_DEVTOOLS_SEQUENCES,
                    "Open Devtools (Sequence window)",
                )
                .text(
                    TRAY_OPEN_DEVTOOLS_LAUNCHER,
                    "Open Devtools (Launcher window)",
                )
                .text(
                    TRAY_OPEN_DEVTOOLS_POSITIVE_EFFECTS,
                    "Open Devtools (Positive Effects window)",
                )
                .text(
                    TRAY_OPEN_DEVTOOLS_NEGATIVE_EFFECTS,
                    "Open Devtools (Negative Effects window)",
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
            TRAY_SEQUENCES => {
                hide_show(SEQUENCES_WINDOW_NAME, app);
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
            TRAY_OPEN_DEVTOOLS_POSITIVE_EFFECTS => {
                open_devtools_for(app, POSITIVE_EFFECTS_WINDOW_NAME);
            }
            TRAY_OPEN_DEVTOOLS_NEGATIVE_EFFECTS => {
                open_devtools_for(app, NEGATIVE_EFFECTS_WINDOW_NAME);
            }
            TRAY_OPEN_DEVTOOLS_SEQUENCES => {
                let window = app.get_webview_window(SEQUENCES_WINDOW_NAME).unwrap();
                #[cfg(debug_assertions)]
                {
                    window.open_devtools();
                }
                window.show().unwrap();
            }
            TRAY_QUIT => {
                // Disabled
                /*
                // Kill DAoC if it is still running, then exit the launcher.
                let daoc_pid = get_daoc_pid(app.state::<DAOCProcessId>());
                if daoc_pid != 0 {
                    #[cfg(target_os = "windows")]
                    unsafe {
                        use windows::Win32::Foundation::CloseHandle;
                        use windows::Win32::System::Threading::{
                            OpenProcess, TerminateProcess, PROCESS_TERMINATE,
                        };
                        if let Ok(h) = OpenProcess(PROCESS_TERMINATE, false, daoc_pid) {
                            let _ = TerminateProcess(h, 0);
                            let _ = CloseHandle(h);
                        }
                    }
                }*/
                app.exit(0);
            }
            _ => {}
        }
    }
}

/// Opens devtools for a window that may not be open yet. The older entries above
/// unwrap, which is fine for windows that always exist; these overlays are
/// opened on demand, so a missing one is reported rather than fatal.
fn open_devtools_for(app: &AppHandle, label: &str) {
    let Some(window) = app.get_webview_window(label) else {
        log::warn!(
            "[Tray] Cannot open devtools for '{}': the window is not open yet",
            label
        );
        return;
    };

    #[cfg(debug_assertions)]
    {
        window.open_devtools();
    }
    let _ = window.show();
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
            // Return early — do NOT fall through to set_foreground(pid) at the
            // bottom of this function. Handing focus back to the game right
            // after showing the launcher would push it behind the game window.
            return;
        }
        CRAFTING_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Craft\"}}",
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
        SEQUENCES_WINDOW_NAME => {
            let _ = app.emit(
                "open-window",
                "{\"Type\":4,\"Data\":{\"WindowName\":\"Sequences\"}}",
            );

            set_current_window(app.state::<CurrentWindow>(), 4);
        }
        _ => {
            // Default set to launcher as current window
            set_current_window(app.state::<CurrentWindow>(), 0);
        }
    }
    let pid = get_daoc_pid(app.state::<DAOCProcessId>());
    focus_game_window(pid);
}
