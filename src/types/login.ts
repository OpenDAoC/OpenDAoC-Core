export type LoginState =
  | ""
  | "missing game"
  | "logged in"
  | "ready to login"
  | "patching"
  | "settings"
  | "patchingold";

export interface PatchData {
  currentFile: string;
  total: number;
  current: number;
}
