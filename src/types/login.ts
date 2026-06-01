export type LoginState =
  | ""
  | "missing game"
  | "logged in"
  | "ready to login"
  | "patching"
  | "settings"
  | "patchingold"
  | "keybindings";

export interface PatchData {
  currentFile: string;
  total: number;
  current: number;
}
