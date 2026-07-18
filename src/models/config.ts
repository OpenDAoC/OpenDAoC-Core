import type { KeyBindings } from "../hotkeys/hotkeyActions";

export type { KeyBindings };

export const FIXED_NAMEPLATE_PLAYER_RANGE = 1200;

export enum LogFilter {
  /// A level lower than all log levels.
  Off = "OFF",
  /// Corresponds to the `Error` log level.
  Error = "ERROR",
  /// Corresponds to the `Warn` log level.
  Warn = "WARN",
  /// Corresponds to the `Info` log level.
  Info = "INFO",
  /// Corresponds to the `Debug` log level.
  Debug = "DEBUG",
  /// Corresponds to the `Trace` log level.
  Trace = "TRACE",
}

export interface DevOptions {
  logLevel: LogFilter;
  localServer: boolean;
  skipClientPatcher?: boolean;
}

export interface LoginOptions {
  token?: string;
  autoLogin: boolean;
  character?: string;
  realm?: number;
}

export interface UiOptions {
  keepBtuiVisibleOnBlur: boolean;
  btuiWindowMode: "companion" | "x11Overlay";
  linuxGameLaunchMode: "manual" | "auto";
  linuxGameCustomCommand: string;
  floatingUiEnabled?: boolean;
  floatingUiPosition?: FloatingUiPosition;
  // Whether to open the Blackthorn UI menu automatically when logging in.
  showBtuiMenuOnLogin?: boolean;
  nameplateDistancePatch: NameplateDistancePatchOptions;
  floatingUiAppearance: Record<
    string,
    {
      enabled: boolean;
      fontColor: string;
      fontSize: number;
      fontFamily?: string;
      direction?: "up" | "down";
    }
  >;
}

export interface FloatingUiPosition {
  x: number;
  y: number;
}

export interface NameplateDistancePatchOptions {
  enabled: boolean;
  playerRange: number;
  monsterRange: number;
}

export interface Config {
  gamePath: string;
  lastPatchVersion?: string;
  devOptions: DevOptions;
  loginOptions: LoginOptions;
  uiOptions: UiOptions;
  keyBindings: KeyBindings;
  autoLogin?: boolean;
}
