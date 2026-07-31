import { invoke } from "../runtime";
import { saveWindowState, StateFlags } from "../runtime/windowState";
import { isTauri } from "../http/http";

export { StateFlags };

/**
 * Persist window geometry, but never while a native drag is running.
 *
 * On Windows `startDragging()` hands the window to Windows' modal move loop,
 * which occupies the app's main thread and takes the window-state plugin's
 * cache lock on every WM_MOVE. `save_window_state` takes that same lock and
 * then blocks waiting for the main thread to answer window getters, so the two
 * running together deadlock both threads for good and the app has to be killed.
 *
 * Waiting for the drag to finish keeps them apart, and has the side benefit
 * that the geometry we write is the position the user actually dragged to
 * rather than the one they started from.
 */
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
