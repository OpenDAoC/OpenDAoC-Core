import { invoke } from "./index";

export enum StateFlags {
  SIZE = 1,
  POSITION = 2,
  MAXIMIZED = 4,
  VISIBLE = 8,
  DECORATIONS = 16,
  FULLSCREEN = 32,
  ALL = 63,
}

export async function saveWindowState(flags: StateFlags): Promise<void> {
  await invoke("runtime_save_window_state", { flags });
}
