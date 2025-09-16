//! src/nix_help/window_listener.rs
use x11rb::connection::Connection;
use x11rb::protocol::xproto::{self, ConnectionExt, EventMask, Window};
use x11rb::rust_connection::RustConnection;

use crate::nix_help::game_dll::app_handle;

/// Starts an event loop that listens for active window changes and prints the title.
pub fn start_listening() -> Result<(), Box<dyn std::error::Error>> {
    let (conn, screen_num) = x11rb::connect(None)?;
    let screen = &conn.setup().roots[screen_num];
    let root_window = screen.root;

    // Get the atoms (identifiers) for the properties we need to monitor.
    let net_active_window_atom = conn
        .intern_atom(false, b"_NET_ACTIVE_WINDOW")?
        .reply()?
        .atom;
    let net_wm_name_atom = conn.intern_atom(false, b"_NET_WM_NAME")?.reply()?.atom;
    let utf8_string_atom = conn.intern_atom(false, b"UTF8_STRING")?.reply()?.atom;

    // Register to receive PropertyChange events on the root window.
    conn.change_window_attributes(
        root_window,
        &xproto::ChangeWindowAttributesAux::new().event_mask(EventMask::PROPERTY_CHANGE),
    )?;
    conn.flush()?;

    println!("[Listener] Listening for foreground window changes...");

    loop {
        let event = conn.wait_for_event()?;

        // Check if the event is a property change on the root window.
        if let x11rb::protocol::Event::PropertyNotify(ev) = &event {
            if ev.window == root_window && ev.atom == net_active_window_atom {
                // The active window has changed. Get the new active window's ID.
                if let Ok(Some(active_window)) =
                    get_active_window(&conn, root_window, net_active_window_atom)
                {
                    // Get the title of the new active window.
                    if let Ok(Some(title)) =
                        get_window_title(&conn, active_window, net_wm_name_atom, utf8_string_atom)
                    {
                        println!("[Listener] Focus changed to window: \"{}\"", title);

                        // --- Implement your logic here ---
                        if title.contains("Dark Age of Camelot") {
                            println!("  -> Game has focus!");
                            // hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
                        } else {
                            println!("  -> Another application has focus.");
                            // hide_show(HIDE_ALL_NAME, app_handle());
                        }
                    }
                }
            }
        }
    }
}

/// Queries the X server for the ID of the currently active window.
fn get_active_window(
    conn: &RustConnection,
    root: Window,
    atom: xproto::Atom,
) -> Result<Option<Window>, Box<dyn std::error::Error>> {
    let reply = conn
        .get_property(false, root, atom, xproto::AtomEnum::WINDOW, 0, 1)?
        .reply()?;
    if reply.format == 32 && reply.value.len() >= 4 {
        let window_id = u32::from_le_bytes(reply.value[..4].try_into()?);
        Ok(Some(window_id))
    } else {
        Ok(None)
    }
}

/// Queries the X server for the title (_NET_WM_NAME) of a given window.
fn get_window_title(
    conn: &RustConnection,
    window: Window,
    name_atom: xproto::Atom,
    utf8_atom: xproto::Atom,
) -> Result<Option<String>, Box<dyn std::error::Error>> {
    let reply = conn
        .get_property(false, window, name_atom, utf8_atom, 0, u32::MAX)?
        .reply()?;
    if !reply.value.is_empty() {
        Ok(Some(|| {
            let title = String::from_utf8(reply.value)?;
            if window_title.contains("Dark Age of Camelot") {
                log::debug!("Got game focus");
                hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
                return;
            }
            if window_title.contains("BTUI") {
                log::debug!("Got BTUI focus");
                //hide_show(SHOW_ALL_ACTIVE_NAME, app_handle());
                return;
            } else {
                log::debug!("Got Other focus hide all windows");
                hide_show(HIDE_ALL_NAME, app_handle());
            }
            // Print the handle and the retrieved title of the new foreground window.
            println!(
                "Foreground window changed to: HWND({:?}) - Title: {}",
                hwnd.0, window_title
            );
        }))
    } else {
        Ok(None)
    }
}

//! src/window_handler_linux.rs
use nix::unistd::Pid;
use x11rb::connection::Connection;
use x11rb::protocol::xproto::{self, AtomEnum, ConnectionExt, EventMask, Window};
use x11rb::rust_connection::RustConnection;

/// Finds a window by its PID and requests that the window manager make it the active (foreground) window.
pub fn set_foreground(pid: Pid) -> Result<(), Box<dyn std::error::Error>> {
    let (conn, screen_num) = x11rb::connect(None)?;
    let screen = &conn.setup().roots[screen_num];
    let root = screen.root;

    // Find the target window by its PID
    let target_window = find_window_by_pid(&conn, root, pid)?
        .ok_or_else(|| format!("Window for PID {} not found", pid))?;
    
    // Get the atom for the _NET_ACTIVE_WINDOW message
    let active_window_atom = conn.intern_atom(false, b"_NET_ACTIVE_WINDOW")?.reply()?.atom;

    // Construct and send the client message event to request focus
    let event = xproto::ClientMessageEvent::new(
        32, root, active_window_atom,
        [ 1, x11rb::CURRENT_TIME, target_window, 0, 0, ],
    );

    println!("[Handler] Requesting focus for window ID: {}", target_window);
    conn.send_event(false, root, EventMask::SUBSTRUCTURE_REDIRECT | EventMask::SUBSTRUCTURE_NOTIFY, event)?;
    conn.flush()?;
    
    println!("[Handler] Focus request sent.");
    Ok(())
}

/// Helper function to find the first window associated with a given PID.
fn find_window_by_pid(
    conn: &RustConnection,
    root: Window,
    target_pid: Pid,
) -> Result<Option<Window>, Box<dyn std::error::Error>> {
    let net_wm_pid_atom = conn.intern_atom(false, b"_NET_WM_PID")?.reply()?.atom;

    // Get the list of all client windows managed by the window manager
    let tree_reply = conn.query_tree(root)?.reply()?;
    for &child_window in &tree_reply.children {
        // For each window, get its _NET_WM_PID property
        let prop_reply = conn.get_property(false, child_window, net_wm_pid_atom, AtomEnum::CARDINAL, 0, 1)?.reply()?;
        
        if prop_reply.format == 32 && prop_reply.value.len() >= 4 {
            let window_pid = u32::from_le_bytes(prop_reply.value[..4].try_into()?);
            if window_pid as i32 == target_pid.as_raw() {
                return Ok(Some(child_window)); // Found it!
            }
        }
    }
    Ok(None) // No window found for the given PID
}