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

export type BtuiMenuOrientation = "horizontal" | "vertical";

export type StatusEffectsOrientation = "horizontal" | "vertical";

export type StatusEffectsPolarity = "positive" | "negative";

/** How one of the two effect windows lays its icons out. Buffs and debuffs are
 *  separate windows in separate places on screen, so they are configured apart
 *  from each other. */
export interface StatusEffectsWindowOptions {
  /** Fill rows first (default) or columns first. */
  orientation?: StatusEffectsOrientation;
  /** Icons across before the next row or column is started. */
  maxColumns?: number;
  /** Icons down before the next column is started, or rows drawn at all. */
  maxRows?: number;
  /** Size multiplier for the whole window, 1 being its natural size. */
  scale?: number;
  /** Draw the window's extent while the player is positioning it. */
  showBounds?: boolean;
}

export interface UiOptions {
  /** Spell and item icon set persisted in the launcher config. */
  iconVersion?: "old" | "new";
  keepBtuiVisibleOnBlur: boolean;
  /** Lay the BTUI menu icons out in a row (default) or a column. */
  btuiMenuOrientation?: BtuiMenuOrientation;
  /** Pixels of space between BTUI menu items. */
  btuiMenuItemGap?: number;
  /** Size multiplier for the whole BTUI menu, 1 being its natural size. */
  btuiMenuScale?: number;
  /** Per-item BTUI menu toggles, keyed by menu item id. */
  btuiMenuItems?: Record<string, boolean>;
  /** BTUI windows opened automatically on login, keyed by window id. */
  btuiAutoOpenWindows?: Record<string, boolean>;
  /** Layout of the buff and debuff windows, keyed by polarity. */
  statusEffectWindows?: Partial<
    Record<StatusEffectsPolarity, StatusEffectsWindowOptions>
  >;
  /** Suppress the game client's own effect icons, which the BTUI windows
   *  replace. Covers both windows at once. Not wired up yet. */
  hideGameClientEffectIcons?: boolean;
  btuiWindowMode: "companion" | "x11Overlay";
  linuxGameLaunchMode: "manual" | "auto";
  linuxGameLaunchModeConfigured?: boolean;
  linuxGameCustomCommand: string;
  linuxWineExecutable?: string;
  linuxWinePrefix?: string;
  linuxWinePrefixPrompted?: boolean;
  floatingUiEnabled?: boolean;
  floatingUiStaggerMs?: number;
  floatingUiPosition?: FloatingUiPosition;
  nameplateDistancePatch: NameplateDistancePatchOptions;
  floatingUiAppearance: Record<
    string,
    {
      enabled: boolean;
      fontColor: string;
      critColor?: string;
      fontSize: number;
      critFontSize?: number;
      fontFamily?: string;
      direction?: "up" | "down";
      bold?: boolean;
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
  /** Deprecated launcher-owned hotkeys. Retained only so older config files
   * can be read during migration; physical bindings now live in DAoC. */
  keyBindings?: Record<string, string>;
  autoLogin?: boolean;
}
