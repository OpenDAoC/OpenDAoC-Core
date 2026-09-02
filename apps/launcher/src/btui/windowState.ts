import { invoke } from "../runtime";
import { saveWindowState, StateFlags } from "../runtime/windowState";
import { isTauri } from "../http/http";

export { StateFlags };

/** Persist this window's geometry after any native drag has completed. */
export async function saveWindowGeometry(flags: StateFlags): Promise<void> {
  if (!isTauri) {
    return;
  }

  try {
    await invoke("wait_for_window_drag_end");
  } catch (error) {
    console.warn("[WindowState] Failed to wait for drag end", error);
  }

  try {
    await saveWindowState(flags);
  } catch (error) {
    console.warn("[WindowState] Failed to save window state", error);
  }
}

/**
 * Write every window's position and size to disk.
 *
 * Deliberately not called when a window is dragged. On Windows `startDragging()`
 * hands the window to the OS modal move loop, which occupies the app's main
 * thread and takes the window-state plugin's cache lock on every WM_MOVE; the
 * plugin's own save runs on a worker, takes that same lock and then blocks
 * waiting for the main thread, so a save overlapping a drag deadlocks both
 * threads for good and the app has to be killed. Checking for a drag first
 * cannot fix that — the check and the save are separate IPC calls, so a drag can
 * always start in the gap between them.
 *
 * Nothing is lost by flushing rarely: the plugin records each window's position
 * into its in-memory cache on every WM_MOVE, so a flush at logout or shutdown
 * writes exactly the geometry the user dragged to. The Rust side of this is a
 * sync command, which Tauri runs on the main thread where the deadlock cannot
 * happen at all.
 */
export async function flushWindowGeometry(): Promise<void> {
  if (!isTauri) {
    return;
  }

  try {
    await invoke("flush_window_state");
  } catch (error) {
    console.warn("[WindowState] Failed to flush window state", error);
  }
}
