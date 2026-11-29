export const FIXED_NAMEPLATE_PLAYER_RANGE = 1550;

/** Declared here rather than beside the layout table so config.json's shape
 *  stays free of imports — node-src reads this file too. */
export type InventoryLayoutMode =
  | "compact"
  | "twoColumn"
  | "singleColumn"
  | "tall";

/** Where the item actions are offered: the button bar at the window's bottom,
 *  the right-click context menu, or both. */
export type InventoryShowActions = "buttonBar" | "contextMenu" | "both";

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

export type BtuiPresentationMode = "inGame" | "companion";

/**
 * Resolve the presentation mode. Only `btuiDisplayMode` counts: the older
 * `btuiPresentation` and `btuiWindowMode` keys are deprecated and ignored,
 * because a first run used to write `btuiWindowMode: "companion"` and so put
 * accounts into companion mode nobody asked for. Anything else is in-game.
 */
export function resolveBtuiPresentationMode(options?: {
  btuiDisplayMode?: { mode?: unknown } | null;
}): BtuiPresentationMode {
  const explicitMode = options?.btuiDisplayMode?.mode;
  return explicitMode === "companion" ? "companion" : "inGame";
}

/** A monitor identity that can survive ordinary Windows display reordering.
 * `id` is preferred while it remains valid; the descriptive fields provide a
 * fallback after docking, driver updates, or a display topology rebuild. */
export interface BtuiDisplayPreference {
  id: number;
  label?: string;
  bounds: { x: number; y: number; width: number; height: number };
}

export interface BtuiPresentationOptions {
  mode: BtuiPresentationMode;
  display?: BtuiDisplayPreference;
}

/** Where a window is held when its size or layout changes: against a screen
 *  corner, or on the screen's horizontal centre. "none" is the default and
 *  leaves the window wherever it was dragged. */
export type WindowAnchor =
  | "none"
  | "topLeft"
  | "topRight"
  | "bottomLeft"
  | "bottomRight"
  | "centerX";

export type StatusEffectsOrientation = "horizontal" | "vertical";

export type StatusEffectsPolarity = "positive" | "negative";

/** Which end of a row icons are added at, and so which side of the window the
 *  ones it is showing sit against. */
export type StatusEffectsFillX = "leftToRight" | "rightToLeft";

/** The same for a column: which end of it fills first. */
export type StatusEffectsFillY = "topToBottom" | "bottomToTop";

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
  /** Which side of the window the icons grow from horizontally. */
  fillX?: StatusEffectsFillX;
  /** Which end of the window the icons grow from vertically. */
  fillY?: StatusEffectsFillY;
  /** Draw the window's extent while the player is positioning it. */
  showBounds?: boolean;
}

/** How the in-game compass ribbon is drawn and what it points at. */
export interface CompassWindowOptions {
  /** Ribbon width in px, before the window scale. */
  width?: number;
  /** Degrees of arc the ribbon spans, centred on where the player is looking. */
  fieldOfView?: number;
  /** Markers further away than this are dropped, in game units. */
  range?: number;
  /** Size multiplier for the whole compass, 1 being its natural size. */
  scale?: number;
  /** Keep markers that fall outside the arc pinned to the nearest edge. */
  pinOffScreen?: boolean;
  showCardinals?: boolean;
  showDistances?: boolean;
  showNames?: boolean;
  /** Draw the ribbon's backing plate. Off leaves only the icons and ticks. */
  showBackground?: boolean;
  /** Per-marker-type visibility, keyed by `MapMarkerType`. */
  markerVisibility?: Record<string, boolean>;
}

/** The map window's toggles. Its own view state — which zone it is showing,
 *  where it is scrolled, what is selected — is per-session and stays out. */
export interface MapWindowSettings {
  /** Use the selected game client's ui/maps/zNNN.dds images in BTMap. */
  useClientMapImages?: boolean;
  showAreaRegions?: boolean;
  showAreaLabels?: boolean;
  /** Per-marker-type visibility, keyed by `MapMarkerType`. */
  markerVisibility?: Record<string, boolean>;
  onlyShowMyQuests?: boolean;
  showMonsterThreat?: boolean;
  showTownNames?: boolean;
  showKeepNames?: boolean;
  showDungeonNames?: boolean;
  /** Drop named-NPC markers the player has outlevelled. */
  hideGreyNamed?: boolean;
  /** Draw a coordinate grid over the zone map, under the markers. */
  showGrid?: boolean;
  /** Grid spacing in game units. */
  gridSpacing?: number;
  /** Whether the quest panel is open, which also sets the window's width. */
  showQuestsPanel?: boolean;
}

/** The /questsview objectives overlay. */
export interface QuestLogWindowSettings {
  /** Most quests the overlay lists at once. */
  maxQuests?: number;
  /** Tallest the overlay grows, in CSS pixels; the list scrolls past it. */
  maxHeight?: number;
  /** Every open objective per quest rather than just the next one. */
  showAllObjectives?: boolean;
  showProgressBars?: boolean;
  /** List quests that are ready to hand in. */
  showCompleted?: boolean;
  /** Only list quests in the zone the player is standing in. */
  currentZoneOnly?: boolean;
  /** CSS colours for quest names, objective lines and zone headings. */
  questColor?: string;
  objectiveColor?: string;
  zoneColor?: string;
  /** 0-100: how dark the backing behind each quest is. */
  backgroundOpacity?: number;
  fontSize?: "small" | "normal" | "large";
  /** Quest name size, on top of the text size. */
  titleSize?: "small" | "normal" | "large";
  boldTitles?: boolean;
  /** A locked overlay cannot be dragged by its header. */
  locked?: boolean;
}

export interface InventoryWindowSettings {
  showWeaponsTab?: boolean;
  /** Compare a hovered item against the equipped one in its slot. */
  compareTooltips?: boolean;
  layout?: InventoryLayoutMode;
  showActions?: InventoryShowActions;
}

export interface CharacterWindowSettings {
  /** The tab the Character window last showed. */
  tab?: string;
  /** The Vault tab's container (the vault or an account vault page). */
  bagsView?: string;
  /** The Bags window: slots as a grid of icons, or as rows with item names. */
  bagsLayout?: "grid" | "rows";
  /** Row order in the Bags window (the old Inventory window's Sort By choices). */
  bagsSort?: "bagSlot" | "orderReceived" | "objectType" | "name" | "price";
  bagsSortDirection?: "asc" | "desc";
  /** The Bags window's V: the vault beside the backpack. */
  bagsVaultOpen?: boolean;
  /** The Bags window's search field is shown. */
  bagsSearchOpen?: boolean;
}

/**
 * Dimming windows while the player is running, so the game behind them stays
 * readable. Opting in is per window; the opacity they dim to is one value for
 * all of them, because it is a look rather than a per-window preference.
 */
export interface MovingOpacitySettings {
  /** The opacity an opted-in window drops to while the player is moving. */
  opacity?: number;
  /** Which windows dim, keyed by `WindowType` name. */
  windows?: Record<string, boolean>;
}

/**
 * The UI options only the renderer ever reads. The launcher process stores them
 * in config.json and hands them back untouched, so this interface is the one
 * place they are declared — node-src imports it rather than restating it, and a
 * setting added here survives a launcher save without any change over there.
 */
export interface BtuiRendererOptions {
  mapSettings?: MapWindowSettings;
  inventorySettings?: InventoryWindowSettings;
  characterSettings?: CharacterWindowSettings;
  questLogSettings?: QuestLogWindowSettings;
  /** Per-window opacity, keyed by `WindowType` name. Position and scale are the
   *  native bridge's to keep, in %LOCALAPPDATA%\Blackthorn\btui-cef-layout;
   *  opacity is drawn by the renderer alone, so it is kept here. */
  windowOpacity?: Record<string, number>;
  /** Per-window anchor, keyed by `WindowType` name. The corner itself is kept
   *  here rather than beside the position because it is a preference the player
   *  sets, while the position it produces stays the native bridge's to own. */
  windowAnchors?: Record<string, WindowAnchor>;
  /** Which windows fade while the player is moving, and how far. */
  movingOpacity?: MovingOpacitySettings;
  /** Lay the BTUI menu icons out in a row (default) or a column. */
  btuiMenuOrientation?: BtuiMenuOrientation;
  /** Pixels of space between BTUI menu items. */
  btuiMenuItemGap?: number;
  /** Size multiplier for the whole BTUI menu, 1 being its natural size. */
  btuiMenuScale?: number;
  /** Hide the name chips under the BTUI menu icons. */
  btuiMenuHideLabels?: boolean;
  /** Per-item BTUI menu toggles, keyed by menu item id. */
  btuiMenuItems?: Record<string, boolean>;
  /** BTUI windows opened automatically on login, keyed by window id. */
  btuiAutoOpenWindows?: Record<string, boolean>;
  /** Last known state of "hide game client effect icons". The setting itself is
   *  the game server's, kept per character; this is the copy the launcher's
   *  settings window shows before any PlayerInfo has arrived. */
  hideClientEffectIcons?: boolean;
  /** How the in-game compass is drawn and what it points at. */
  compassSettings?: CompassWindowOptions;
  /** Layout of the buff and debuff windows, keyed by polarity. */
  statusEffectWindows?: Partial<
    Record<StatusEffectsPolarity, StatusEffectsWindowOptions>
  >;
  floatingUiEnabled?: boolean;
  floatingUiStaggerMs?: number;
  /** Spread combat text over three lanes instead of one. */
  floatingUiMultiLane?: boolean;
  /** Nudge each message a random distance sideways within its lane. */
  floatingUiRandomOffset?: boolean;
  floatingUiAppearance?: Record<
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

export interface UiOptions extends BtuiRendererOptions {
  /** Spell and item icon set persisted in the launcher config. */
  iconVersion?: "old" | "new";
  /** Keep installer, repair, and patch operations from changing ui/maps. */
  disableMapPatching?: boolean;
  /** Whether BTUI is composited into DAoC or shown as desktop companion
   * windows, plus the monitor those companion windows belong to. */
  btuiDisplayMode?: BtuiPresentationOptions;
  /** @deprecated Replaced by `btuiDisplayMode`; read by nothing, dropped on save. */
  btuiPresentation?: BtuiPresentationOptions;
  /** @deprecated Replaced by `btuiDisplayMode`; read by nothing, dropped on save. */
  btuiWindowMode?: "companion" | "x11Overlay";
  linuxGameCustomCommand: string;
  linuxWineExecutable?: string;
  linuxWinePrefix?: string;
  linuxWinePrefixPrompted?: boolean;
  /** Version of the anti-scripting policy this install last accepted; 0 when
   * the player has never accepted it. Login stays blocked until it matches. */
  scriptingPolicyAcceptedVersion?: number;
  floatingUiPosition?: FloatingUiPosition;
  nameplateDistancePatch: NameplateDistancePatchOptions;
  /** Allow the native bridge to paste clipboard text into DAoC chat. */
  clipboardPasteEnabled: boolean;
  /** Install the resizable Stats/inventory panel at the next game start. */
  statsPanelScaleEnabled: boolean;
  /** Draw spell and style icons the Shrouded Isles way (borders painted into
   * each picture) from the next game start. */
  legacyIconsEnabled?: boolean;
  /** Storm effects at low cost when custom weather is enabled: simpler snow
   * and wet ground and fog, no sun shafts (btmod `quality low`). */
  weatherEffectsLowCost?: boolean;
  /** Snow in game when custom weather is enabled (btmod `snow-enabled`). Off
   * removes falling and settled snow at once, also in a running game. */
  snowEnabled?: boolean;
  /** Launcher runtime patches into the game at start (default on). Off
   * starts the stock client: no BTUI-side code patches, weather, corpses or
   * resizable panels. For Windows on ARM (Parallels on Mac) troubleshooting. */
  runtimePatchesEnabled?: boolean;
  /** btmod weather effects when the source switch is enabled; applies at the
   * next game start. */
  weatherEnabled?: boolean;
  /** Character select patch: fitted layout and rested bars (default on). */
  characterSelectEnabled?: boolean;
  /** Monster corpses stay on the ground (default on). */
  monsterCorpsesEnabled?: boolean;
  /** Blackthorn item tooltips: the item hover window with Blackthorn's rows
   * (description, magical stats, merchant sell value). Off = the game's own tooltip.
   * Applies at the next game start (default on). */
  itemTooltipsEnabled?: boolean;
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
