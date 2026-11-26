import { app, BrowserWindow, Notification, screen } from "electron";
import { lookup } from "node:dns/promises";
import { rm } from "node:fs/promises";
import path from "node:path";
import { registerCommand } from "./command-registry.js";
import { getGameActivity } from "./game-activity.js";
import {
  createLauncherWindow,
  getAllWindows,
  getWindow,
  getWindowLabel,
  sendRuntimeEvent,
  setCompanionWindowBoundsProgrammatically,
  setWindowBoundsProgrammatically,
  setWindowSizeProgrammatically,
} from "./window-manager.js";
import {
  createKoffiWin32Api,
  WindowsWindowControl,
} from "../node-src/native/index.ts";
import {
  companionInitialBounds,
  flushCompanionWindowStates,
  getRegisteredCompanionWindows,
  listBtuiDisplays,
  preferredCompanionWorkArea,
  registerCompanionWindow,
} from "./btui-presentation.js";
import { companionWindowRoute } from "./companion-route.js";
import { companionChatLinkDestination } from "./chat-link-destination.js";
import { getWindowsTextScaleFactor } from "./windows-text-scale.js";

type Args = Record<string, unknown>;

const TOOLTIP_OVERLAY_LABEL = "tooltip-overlay";

interface WindowDescriptor {
  route: string;
  label: string;
  width: number;
  height: number;
  title?: string;
  screenSized?: boolean;
  clickThrough?: boolean;
  /** Paint this companion surface transparent while keeping it interactive. */
  transparentSurface?: boolean;
  backgroundThrottling?: boolean;
}

/**
 * The window names (as the server names them, e.g. "Map") whose companion
 * window is on screen, so a page such as the help guide can offer "Hide" for a
 * window that is already up. The in-game CEF host sends the same event with
 * its manifest keys.
 */
function visibleCompanionWindowNames(): string[] {
  return Object.entries(descriptors)
    .filter(([, descriptor]) => getWindow(descriptor.label)?.isVisible())
    .map(([name]) => name)
    .sort();
}

function publishVisibleCompanionWindows(): void {
  sendRuntimeEvent("btui-visible-windows", visibleCompanionWindowNames());
}

const descriptors: Record<string, WindowDescriptor> = {
  Items: {
    route: "/btui/itemdatabase",
    label: "items",
    width: 966,
    height: 612,
  },
  MarketExplorer: {
    route: "/btui/auctionhouse",
    label: "marketexplorer",
    width: 959,
    height: 612,
  },
  Inventory: {
    route: "/btui/inventory",
    label: "inventory",
    width: 583,
    height: 690,
  },
  Pattern: {
    route: "/btui/patterns",
    label: "patterns",
    width: 440,
    height: 614,
  },
  Patterns: {
    route: "/btui/patterns",
    label: "patterns",
    width: 440,
    height: 614,
  },
  Merchant: {
    route: "/btui/merchant",
    label: "merchant",
    width: 548,
    height: 704,
  },
  LootChest: {
    route: "/btui/lootchest",
    label: "lootchest",
    width: 366,
    height: 600,
  },
  Bestiary: {
    route: "/btui/bestiary",
    label: "bestiary",
    width: 900,
    height: 600,
  },
  Buyback: {
    route: "/btui/buyback",
    label: "buyback",
    width: 366,
    height: 560,
  },
  LootRoll: {
    route: "/btui/lootroll",
    label: "lootroll",
    width: 432,
    height: 123,
  },
  Craft: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  CharacterBags: {
    route: "/btui/characterbags",
    label: "characterbags",
    width: 980,
    height: 612,
  },
  CharacterEquipment: {
    route: "/btui/character/equipment",
    label: "characterequipment",
    width: 360,
    height: 580,
  },
  CharacterBonuses: {
    route: "/btui/character/bonuses",
    label: "characterbonuses",
    width: 920,
    height: 560,
  },
  CharacterStorage: {
    route: "/btui/character/bags",
    label: "characterstorage",
    width: 380,
    height: 296,
  },
  CharacterVault: {
    route: "/btui/character/vault",
    label: "charactervault",
    width: 840,
    height: 556,
  },
  CharacterTitles: {
    route: "/btui/character/titles",
    label: "charactertitles",
    width: 600,
    height: 520,
  },
  Enhance: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  Template: { route: "/btui/craft", label: "craft", width: 1000, height: 640 },
  LFG: { route: "/btui/lfg", label: "lfg", width: 850, height: 580 },
  Group: { route: "/btui/group", label: "group", width: 825, height: 535 },
  GuildFinder: {
    route: "/btui/guildfinder",
    label: "guildfinder",
    width: 1040,
    height: 680,
  },
  Guild: { route: "/btui/guild", label: "guild", width: 1040, height: 680 },
  TimeTrials: {
    route: "/btui/timetrials",
    label: "timetrials",
    width: 1000,
    height: 660,
  },
  RealmWar: {
    route: "/btui/realmwar",
    label: "realmwar",
    width: 1180,
    height: 760,
  },
  GmNpc: { route: "/btui/gmnpc", label: "gmnpc", width: 980, height: 660 },
  TrainingDummy: {
    route: "/btui/trainingdummy",
    label: "trainingdummy",
    width: 840,
    height: 572,
  },
  GMNpc: { route: "/btui/gmnpc", label: "gmnpc", width: 980, height: 660 },
  GameNPC: { route: "/btui/gmnpc", label: "gmnpc", width: 980, height: 660 },
  Chat: { route: "/btui/chat", label: "chat", width: 640, height: 420 },
  CommandCenter: {
    route: "/btui/commandcenter",
    label: "commandcenter",
    width: 640,
    height: 456,
  },
  "Command Centre": {
    route: "/btui/commandcenter",
    label: "commandcenter",
    width: 640,
    height: 456,
  },
  Commands: {
    route: "/btui/commandcenter",
    label: "commandcenter",
    width: 640,
    height: 456,
  },
  KeepReforge: {
    route: "/btui/craft",
    label: "craft",
    width: 840,
    height: 572,
  },
  Reforge: {
    route: "/btui/craft",
    label: "craft",
    width: 840,
    height: 572,
  },
  Customise: {
    route: "/btui/charactercustomiser",
    label: "customise",
    width: 260,
    height: 440,
  },
  CharacterCustomiser: {
    route: "/btui/charactercustomiser",
    label: "charactercustomiser",
    width: 260,
    height: 440,
  },
  CharacterPage: {
    route: "/btui/character",
    label: "characterpage",
    width: 760,
    height: 500,
  },
  Bug: { route: "/btui/bugs", label: "bug", width: 720, height: 790 },
  Feedback: {
    route: "/btui/feedback",
    label: "feedback",
    width: 461,
    height: 790,
  },
  Journal: { route: "/btui/map", label: "map", width: 976, height: 641 },
  Map: { route: "/btui/map", label: "map", width: 976, height: 641 },
  QuestLog: {
    route: "/btui/questlog",
    label: "questlog",
    width: 300,
    height: 520,
    // The tracker draws its own backing at the opacity the player picks.
    transparentSurface: true,
  },
  Form: { route: "/btui/form", label: "form", width: 520, height: 430 },
  BTForm: { route: "/btui/form", label: "form", width: 520, height: 430 },
  RealmWarMap: { route: "/btui/map", label: "map", width: 976, height: 641 },
  Basic: { route: "/btui/basic", label: "basic", width: 470, height: 785 },
  Sequences: {
    route: "/btui/sequences",
    label: "sequences",
    width: 1092,
    height: 756,
  },
  Menu: { route: "/btui/menu", label: "menu", width: 511, height: 118 },
  BTMenu: {
    route: "/btui/menu?variant=bt",
    label: "btmenu",
    width: 332,
    height: 76,
    transparentSurface: true,
  },
  MiniMenuToggle: {
    route: "/btui/menu?variant=bt",
    label: "btmenu",
    width: 332,
    height: 76,
    transparentSurface: true,
  },
  MiniMenu: {
    route: "/btui/minimenu",
    label: "minimenu",
    width: 320,
    height: 300,
    transparentSurface: true,
  },
  RealmHonor: {
    route: "/btui/realmhonormenu",
    label: "realmhonor",
    width: 461,
    height: 790,
  },
  Loyalty: {
    route: "/btui/loyalty",
    label: "loyalty",
    width: 670,
    height: 470,
  },
  RealmLoyalty: {
    route: "/btui/loyalty",
    label: "loyalty",
    width: 670,
    height: 470,
  },
  Standing: {
    route: "/btui/standing",
    label: "standing",
    width: 840,
    height: 572,
  },
  RealmStanding: {
    route: "/btui/standing",
    label: "standing",
    width: 840,
    height: 572,
  },
  Tips: { route: "/btui/tips", label: "tips", width: 563, height: 203 },
  Wiki: { route: "/btui/wiki", label: "wiki", width: 820, height: 650 },
  Help: { route: "/btui/help", label: "help", width: 920, height: 640 },
  ScoutReport: {
    route: "/btui/scoutreport",
    label: "scoutreport",
    width: 320,
    height: 320,
  },
  FloatingUI: {
    route: "/btui/floating-ui",
    label: "floatingui",
    width: 520,
    height: 256,
    clickThrough: true,
    backgroundThrottling: false,
  },
  FloatingUi: {
    route: "/btui/floating-ui",
    label: "floatingui",
    width: 520,
    height: 256,
    clickThrough: true,
    backgroundThrottling: false,
  },
  FloatingUiPositionEditor: {
    route: "/btui/floating-ui-position-editor",
    label: "floatinguipositioneditor",
    width: 520,
    height: 256,
    title: "Floating UI Position Editor",
  },
  EzCompass: {
    route: "/btui/ezcompass",
    label: "ezcompass",
    width: 520,
    height: 59,
    transparentSurface: true,
  },
  Compass: {
    route: "/btui/ezcompass",
    label: "ezcompass",
    width: 520,
    height: 59,
    transparentSurface: true,
  },
  PatchNotes: {
    route: "/btui/patchnotes",
    label: "patchnotes",
    width: 600,
    height: 700,
  },
  Keybindings: {
    route: "/btui/keybindings",
    label: "keybindings",
    width: 720,
    height: 620,
  },
  // /keys (/keybindings) on the server opens "KeyBindings".
  KeyBindings: {
    route: "/btui/keybindings",
    label: "keybindings",
    width: 720,
    height: 620,
  },
  InGameSettings: {
    route: "/btui/ingamesettings",
    label: "ingamesettings",
    width: 900,
    height: 620,
  },
  Settings: {
    route: "/btui/ingamesettings",
    label: "ingamesettings",
    width: 900,
    height: 620,
  },
  PositiveEffects: {
    route: "/btui/positiveeffects",
    label: "positiveeffects",
    width: 542,
    height: 100,
    transparentSurface: true,
  },
  NegativeEffects: {
    route: "/btui/negativeeffects",
    label: "negativeeffects",
    width: 542,
    height: 100,
    transparentSurface: true,
  },
  TooltipOverlay: {
    route: "/btui/tooltip-overlay",
    label: TOOLTIP_OVERLAY_LABEL,
    width: 1920,
    height: 1080,
    screenSized: true,
    clickThrough: true,
  },
};

// Window keys the game bridge publishes for its /keyboard bindings.
const companionKeybindWindows: Readonly<Record<string, string>> = {
  craft: "Craft",
  map: "Map",
  characterbags: "CharacterBags",
  characterequipment: "CharacterEquipment",
  characterbonuses: "CharacterBonuses",
  characterstorage: "CharacterStorage",
  charactervault: "CharacterVault",
  charactertitles: "CharacterTitles",
};

export function companionKeybindWindowName(key: unknown): string | undefined {
  return typeof key === "string" && Object.hasOwn(companionKeybindWindows, key)
    ? companionKeybindWindows[key]
    : undefined;
}

const toggleNames = new Set([
  "Map",
  "Craft",
  "CharacterBags",
  "CharacterEquipment",
  "CharacterBonuses",
  "CharacterStorage",
  "CharacterTitles",
  "CharacterVault",
  "Group",
  "Inventory",
  "Items",
  "Template",
  "MiniMenu",
  "EzCompass",
  "Compass",
  "MarketExplorer",
  "Pattern",
  "PatchNotes",
  "Merchant",
  "LootChest",
  "Buyback",
  "Bestiary",
  "LootRoll",
  "LFG",
  "GuildFinder",
  "Guild",
  "TimeTrials",
  "RealmWar",
  "GmNpc",
  "Chat",
  "InGameSettings",
  "Keybindings",
  "KeyBindings",
  "KeepReforge",
  "Customise",
  "CharacterPage",
  "Bug",
  "Feedback",
  "QuestLog",
  "Form",
  "Basic",
  "Sequences",
  "Menu",
  "BTMenu",
  "RealmHonor",
  "Loyalty",
  "Standing",
  "Tips",
  "Wiki",
  "Help",
  "FloatingUI",
]);
const mouseEnabled = new Map<number, boolean>();
const permanentClickThroughWindows = new Set<number>();
const explicitInputFocusWindows = new Set<number>();
const previousForegroundWindows = new Map<number, bigint>();
const rememberedCompanionForegroundWindows = new Map<number, bigint>();
const recoveringCompanionFocusWindows = new Set<number>();
const floatingUiReadyWindows = new Set<number>();
const pendingFloatingUiEvents: unknown[] = [];
const MAX_PENDING_FLOATING_UI_EVENTS = 1000;
let companionWindowTransition: Promise<void> = Promise.resolve();
interface CompanionStartupState {
  nativeReady: boolean;
  rendererReady: boolean;
  fallbackTimer?: NodeJS.Timeout;
  /** Created ahead of time; stays hidden until a real open request. */
  prewarm?: boolean;
}

/**
 * Heavy companion windows the game opens by chat command (/craft, /btmap) or
 * keybind. Creating one means a new Chromium renderer plus the whole BTUI
 * bundle, which took 1-3 s, so these are created hidden when a game session
 * starts and are hidden (not destroyed) when the player closes them. Reopening
 * a live window takes a few ms; force_show refreshes its content.
 */
export const PREWARMED_COMPANION_WINDOWS = ["Craft", "Map"] as const;
const keepAliveCompanionLabels = new Set<string>();

const companionStartupStates = new Map<number, CompanionStartupState>();
const nativeWindowControl =
  process.platform === "win32"
    ? new WindowsWindowControl(createKoffiWin32Api())
    : undefined;

interface PendingCompanionResize {
  window: BrowserWindow;
  width: number;
  height: number;
  scheduled: boolean;
}

const pendingCompanionResizes = new WeakMap<
  BrowserWindow,
  PendingCompanionResize
>();

const isLinuxWaylandSession =
  process.platform === "linux" && Boolean(process.env.WAYLAND_DISPLAY);

function setCompanionAlwaysOnTop(
  window: BrowserWindow,
  enabled: boolean,
): void {
  if (process.platform === "win32") {
    window.setAlwaysOnTop(enabled, enabled ? "screen-saver" : "normal");
  } else if (process.platform === "linux") {
    window.setAlwaysOnTop(enabled);
  } else {
    window.setAlwaysOnTop(enabled, enabled ? "screen-saver" : "normal");
  }
}

function moveCompanionTop(window: BrowserWindow): void {
  // Native Wayland does not support programmatic z-order changes. The
  // always-on-top state remains valid, but moveTop must be skipped there.
  if (isLinuxWaylandSession) return;

  // Do not synchronously call SetWindowPos from the Electron main process on
  // Windows. It can block while Chromium is creating a companion renderer and
  // make the game input appear frozen. setAlwaysOnTop() already places these
  // surfaces in the topmost band; ordering is cosmetic and is not worth a
  // blocking native z-order operation.
  if (process.platform === "win32") return;
  window.moveTop();
}

function queueCompanionWindowTransition<T>(work: () => Promise<T>): Promise<T> {
  const transition = companionWindowTransition.then(work, work);
  companionWindowTransition = transition.then(
    () => undefined,
    () => undefined,
  );
  return transition;
}

function nativeWindowHandle(window: BrowserWindow): bigint | null {
  if (!nativeWindowControl || process.platform !== "win32") return null;

  const handle = window.getNativeWindowHandle();
  if (handle.length >= 8) return handle.readBigUInt64LE(0);
  if (handle.length >= 4) return BigInt(handle.readUInt32LE(0));
  return null;
}

function senderWindow(senderId: number): BrowserWindow {
  const window = getAllWindows().find(
    (candidate) => candidate.webContents.id === senderId,
  );
  if (!window) throw new Error("Sender window is unavailable");
  return window;
}

function waitForWindowClosed(window: BrowserWindow): Promise<void> {
  if (window.isDestroyed()) return Promise.resolve();

  return new Promise((resolve) => {
    const finish = () => resolve();
    window.once("closed", finish);
    if (window.isDestroyed()) finish();
  });
}

interface ActiveWindowDrag {
  timer: NodeJS.Timeout;
  window: BrowserWindow;
  onClosed: () => void;
}

const activeWindowDrags = new Map<number, ActiveWindowDrag>();

function finishTrackedWindowDrag(windowId: number, persist = true): void {
  const active = activeWindowDrags.get(windowId);
  if (!active) return;
  activeWindowDrags.delete(windowId);
  clearInterval(active.timer);
  active.window.removeListener("closed", active.onClosed);
  if (persist && !active.window.isDestroyed())
    void flushCompanionWindowStates().catch((error) =>
      console.warn("[BTUI] Failed to persist dragged window position", error),
    );
}

/**
 * Frameless no-activate windows do not reliably enter Windows' caption move
 * loop. Track the desktop cursor explicitly instead. Electron cursor and
 * BrowserWindow coordinates are both device-independent pixels, including on
 * mixed-DPI and negative-coordinate monitor layouts.
 */
function startTrackedWindowDrag(window: BrowserWindow): boolean {
  const control = nativeWindowControl;
  // The renderer calls this from a real left-button gesture, but the IPC hop
  // can complete before Windows has updated GetAsyncKeyState for the button.
  // Do not reject the drag at that boundary; the polling loop below owns the
  // release check and stops immediately if the press was not held.
  if (!control) return false;

  const windowId = window.id;
  finishTrackedWindowDrag(windowId, false);
  const cursor = screen.getCursorScreenPoint();
  const [windowX, windowY] = window.getPosition();
  const [windowWidth, windowHeight] = window.getSize();
  const offsetX = cursor.x - windowX;
  const offsetY = cursor.y - windowY;
  const onClosed = () => finishTrackedWindowDrag(windowId, false);
  const timer = setInterval(() => {
    try {
      if (window.isDestroyed() || !control.isLeftButtonPressed()) {
        finishTrackedWindowDrag(windowId);
        return;
      }
      const nextCursor = screen.getCursorScreenPoint();
      const nextX = nextCursor.x - offsetX;
      const nextY = nextCursor.y - offsetY;
      // Electron's screen and BrowserWindow APIs use logical/DIP coordinates.
      // Keep the drag in that same space; sending these values to raw Win32
      // SetWindowPos would interpret them as physical pixels on a scaled
      // monitor and make the window jump or resize incorrectly.
      setWindowBoundsProgrammatically(
        window,
        { x: nextX, y: nextY, width: windowWidth, height: windowHeight },
        false,
      );
    } catch (error) {
      finishTrackedWindowDrag(window.id, false);
      console.warn("[BTUI] Window drag ended unexpectedly", error);
    }
  }, 8);
  timer.unref();
  activeWindowDrags.set(windowId, { timer, window, onClosed });
  window.once("closed", onClosed);
  return true;
}

function stringArg(args: Args, key: string): string {
  const value = args[key];
  if (typeof value !== "string" || value.includes("\0"))
    throw new TypeError(`${key} must be a valid string`);
  return value;
}

function finiteArg(args: Args, key: string): number {
  const value = args[key];
  if (typeof value !== "number" || !Number.isFinite(value))
    throw new TypeError(`${key} must be finite`);
  return value;
}

function descriptorFor(name: string): WindowDescriptor {
  const descriptor = descriptors[name];
  if (!descriptor)
    throw new Error(
      `No Electron BTUI window descriptor is registered for '${name}'`,
    );
  return descriptor;
}

function descriptorNameForLabel(label: string): string | undefined {
  const normalized = label.toLowerCase();
  return Object.entries(descriptors).find(
    ([, descriptor]) => descriptor.label === normalized,
  )?.[0];
}

function isCompanionWindow(window: BrowserWindow): boolean {
  const url = window.webContents.getURL();
  if (url.includes("btuiHost=companion")) return true;

  // The packaged renderer keeps every surface behind the launcher route and
  // puts the actual BTUI URL in an encoded `redirect` query parameter. The
  // old substring check therefore classified these windows as ordinary
  // Electron windows, which skipped the native input-focus protocol entirely.
  try {
    const redirect = new URL(url).searchParams.get("redirect");
    return redirect?.includes("btuiHost=companion") === true;
  } catch (_error) {
    return false;
  }
}

function applyInteractiveTransparentShape(
  window: BrowserWindow,
  descriptor: WindowDescriptor,
): void {
  if (
    !descriptor.transparentSurface ||
    descriptor.clickThrough ||
    (process.platform !== "win32" && process.platform !== "linux") ||
    window.isDestroyed()
  )
    return;

  try {
    const [width, height] = window.getContentSize();
    if (width > 0 && height > 0)
      window.setShape([{ x: 0, y: 0, width, height }]);
  } catch (error) {
    console.warn(
      `[windows] failed to apply transparent hit shape for ${descriptor.label}`,
      error,
    );
  }
}

function sendWindowData(
  window: BrowserWindow,
  descriptor: WindowDescriptor,
  requestedName: string,
  extra?: Record<string, unknown>,
): void {
  const payload = extra?.payload;
  const tab =
    requestedName === "Enhance"
      ? "Enhance"
      : requestedName === "Craft"
        ? "Craft"
        : requestedName === "Template"
          ? "Template"
          : requestedName === "KeepReforge" || requestedName === "Reforge"
            ? "KeepReforge"
            : undefined;
  // localStorage is shared by every companion window on this origin, so a batch
  // of windows opening together (PatchNotes + Tips + BTMenu on login) clobbers
  // 'WindowExtraData' before the slower lazy routes mount and read it. Mirror
  // the payload into the per-window global as well — that copy cannot be
  // overwritten by another window, and readWindowExtraData prefers it.
  const script = `(() => {
    ${tab ? `localStorage.setItem("Tab", ${JSON.stringify(JSON.stringify({ tab }))}); window.dispatchEvent(new CustomEvent("btui-tab-updated", { detail: ${JSON.stringify({ tab })} }));` : ""}
    ${requestedName === "RealmWarMap" ? `localStorage.setItem("Map", ${JSON.stringify(JSON.stringify({ map: "Frontiers" }))});` : ""}
    ${payload === undefined ? `window.__btuiWindowExtraData = null; localStorage.removeItem("WindowExtraData"); window.dispatchEvent(new CustomEvent("btui-window-extra-data"));` : `window.__btuiWindowExtraData = ${JSON.stringify(payload)}; localStorage.setItem("WindowExtraData", ${JSON.stringify(JSON.stringify(payload))}); window.dispatchEvent(new CustomEvent("btui-window-extra-data", { detail: ${JSON.stringify(payload)} }));`}
  })()`;
  void window.webContents
    .executeJavaScript(script)
    .catch((error) =>
      console.warn(
        `[windows] failed to send data to ${descriptor.label}`,
        error,
      ),
    );
}

function enforcePermanentClickThrough(window: BrowserWindow): void {
  if (!permanentClickThroughWindows.has(window.id)) return;
  explicitInputFocusWindows.delete(window.id);
  previousForegroundWindows.delete(window.id);
  rememberedCompanionForegroundWindows.delete(window.id);
  window.setFocusable(false);
  // The tooltip overlay never reads the mouse. Forwarding pointer moves into a
  // screen-sized surface makes Chromium hit-test it on every move, which is what
  // made the cursor flicker over small companion panels underneath it.
  window.setIgnoreMouseEvents(true, {
    forward: getWindowLabel(window) !== TOOLTIP_OVERLAY_LABEL,
  });
  const hwnd = nativeWindowHandle(window);
  if (hwnd !== null) nativeWindowControl?.applyClickThrough(hwnd);
  mouseEnabled.set(window.webContents.id, false);
}

/**
 * A hidden companion window can retain Electron's native ignore-mouse state
 * from the loading/character-select transition. Showing it again does not
 * recreate the BrowserWindow, so reset that state explicitly before the
 * renderer gets its force_show event. Passive surfaces remain permanently
 * click-through; ordinary companion panels must receive real clicks.
 */
function restoreCompanionMouseInput(window: BrowserWindow): void {
  if (permanentClickThroughWindows.has(window.id)) {
    enforcePermanentClickThrough(window);
    return;
  }

  const previousForeground = previousForegroundWindows.get(window.id);
  const foregroundBeforeRestore =
    nativeWindowControl?.getForegroundWindow() ?? null;
  previousForegroundWindows.delete(window.id);
  explicitInputFocusWindows.delete(window.id);
  // Keep the BrowserWindow in Electron's native non-activating state for the
  // whole lifetime of a companion surface. Repeatedly toggling focusability
  // on a reused Chromium widget is what makes its child HWND stale after a
  // hide/show cycle; text-input mode is the only temporary exception.
  if (window.isFocusable()) window.setFocusable(false);
  window.setIgnoreMouseEvents(false);
  const hwnd = nativeWindowHandle(window);
  if (hwnd !== null) {
    // A prior set_mouse_enabled(false) may have left WS_EX_TRANSPARENT on the
    // native window after a hide/show cycle. Clear that bit before restoring
    // the no-activate bit so ordinary companion panels receive mouse input.
    nativeWindowControl?.makeMouseInteractive(hwnd);
    nativeWindowControl?.applyNoActivate(hwnd);
    nativeWindowControl?.installNoActivateMousePolicy(hwnd);

    // Hiding or explicitly blurring a focused companion does not always make
    // Windows select the game again; it may select the last unrelated desktop
    // window instead. Restore only the HWND captured immediately before text
    // input, and only while this companion still owns the foreground.
    if (
      previousForeground !== undefined &&
      nativeWindowControl &&
      (foregroundBeforeRestore === hwnd ||
        nativeWindowControl.getForegroundWindow() === hwnd)
    ) {
      nativeWindowControl.focusWindow(previousForeground);
    }
  }
  mouseEnabled.set(window.webContents.id, true);
}

function focusCompanionInput(window: BrowserWindow): void {
  const hwnd = nativeWindowHandle(window);
  const foregroundBeforeFocus =
    hwnd !== null && nativeWindowControl
      ? nativeWindowControl.getForegroundWindow()
      : null;
  // Mark this before the focusability transition. Electron can emit a
  // transient BrowserWindow focus event while setFocusable(true) runs, but
  // that event belongs to the explicit text-input request and must not be
  // mistaken for an accidental mouse activation.
  explicitInputFocusWindows.add(window.id);
  // Let Electron finish its focusable-state transition before sampling the
  // foreground HWND. Toggling focusability can emit a transient blur on a
  // reused window; sampling before that transition allowed the blur handler to
  // discard the game's HWND before it was stored.
  if (!window.isFocusable()) window.setFocusable(true);
  if (hwnd !== null) nativeWindowControl?.removeNoActivateMousePolicy(hwnd);
  window.setIgnoreMouseEvents(false);
  if (
    hwnd !== null &&
    !previousForegroundWindows.has(window.id) &&
    nativeWindowControl
  ) {
    const foregroundAfterFocusability =
      nativeWindowControl.getForegroundWindow();
    const previousForeground =
      foregroundBeforeFocus !== null && foregroundBeforeFocus !== hwnd
        ? foregroundBeforeFocus
        : foregroundAfterFocusability;
    if (previousForeground !== null && previousForeground !== hwnd)
      previousForegroundWindows.set(window.id, previousForeground);
  }
  if (hwnd !== null && nativeWindowControl) {
    nativeWindowControl.makeInteractive(hwnd);
    // Use the same native foreground path as the restore side. Electron's
    // BrowserWindow.focus() can race with the no-activate style transition
    // and leave the desktop/taskbar foreground after the next blur.
    if (!nativeWindowControl.focusWindow(hwnd)) window.focus();
  } else {
    window.focus();
  }
}

/**
 * Native dialogs need an activating owner so Windows places them above the
 * game. Companion windows normally stay non-activating, so temporarily use the
 * same focus bookkeeping as BTUI text input and restore the game afterwards.
 */
export async function withCompanionDialogFocus<T>(
  window: BrowserWindow,
  showDialog: () => Promise<T>,
): Promise<T> {
  if (!isCompanionWindow(window)) return showDialog();

  focusCompanionInput(window);
  try {
    return await showDialog();
  } finally {
    restoreCompanionMouseInput(window);
  }
}

function prepareCompanionWindowForHide(window: BrowserWindow): void {
  if (window.isDestroyed() || !isCompanionWindow(window)) return;

  // A focused text field temporarily removes WS_EX_NOACTIVATE. Restore the
  // normal companion policy before hiding so a later show cannot inherit a
  // foreground-capable HWND. restoreCompanionMouseInput also returns focus to
  // the exact game HWND captured when text input began; an additional
  // BrowserWindow.blur() here would let Windows replace that game with an
  // unrelated desktop window.
  restoreCompanionMouseInput(window);
}

export function hideCompanionWindow(window: BrowserWindow): void {
  if (window.isDestroyed()) return;
  prepareCompanionWindowForHide(window);
  window.hide();
}

/**
 * Force-close a companion BrowserWindow only after its native focus state is
 * safe. `BrowserWindow.close()` runs the renderer's close/beforeunload path;
 * a companion surface has no durable desktop document to save there, and a
 * page handler can otherwise cancel or stall the close indefinitely. Hiding is
 * the normal user-facing action; this path is the explicit destruction path.
 */
export function closeCompanionWindow(window: BrowserWindow): void {
  if (window.isDestroyed()) return;
  prepareCompanionWindowForHide(window);
  window.destroy();
}

/** Destroy a companion BrowserWindow only after its native focus state is safe. */
export function destroyCompanionWindow(window: BrowserWindow): void {
  if (window.isDestroyed()) return;
  prepareCompanionWindowForHide(window);
  window.destroy();
}

/**
 * Resize or move a Windows companion surface without entering the foreground.
 * Keep the operation in Electron's logical/DIP coordinate space so Electron
 * can perform the correct per-monitor DPI conversion before reaching Win32.
 */
export function setCompanionWindowGeometry(
  window: BrowserWindow,
  bounds: { x: number; y: number; width: number; height: number },
): boolean {
  if (
    process.platform !== "win32" ||
    !nativeWindowControl ||
    window.isDestroyed() ||
    !isCompanionWindow(window)
  )
    return false;

  // BrowserWindow bounds are logical/DIP coordinates. Electron performs the
  // required per-monitor DPI conversion when it reaches Win32. Calling the
  // native SetWindowPos helper here would pass those logical values as
  // physical pixels, shrinking a 900px BTUI surface to 600px on a 150% DPI
  // display and clipping its renderer after a restart.
  const requested = {
    x: Math.round(bounds.x),
    y: Math.round(bounds.y),
    width: Math.max(1, Math.round(bounds.width)),
    height: Math.max(1, Math.round(bounds.height)),
  };
  setCompanionWindowBoundsProgrammatically(window, requested, false);
  return true;
}

function applyQueuedCompanionResize(request: PendingCompanionResize): void {
  request.scheduled = false;
  if (pendingCompanionResizes.get(request.window) !== request) return;
  if (request.window.isDestroyed()) {
    pendingCompanionResizes.delete(request.window);
    return;
  }

  const width = request.width;
  const height = request.height;
  // The next setImmediate applies only the newest dimensions that arrived
  // while the previous resize was waiting in the IPC/event loop.
  const [x, y] = request.window.getPosition();
  if (!setCompanionWindowGeometry(request.window, { x, y, width, height })) {
    setWindowSizeProgrammatically(request.window, width, height);
  }

  if (request.width !== width || request.height !== height) {
    if (!request.scheduled) {
      request.scheduled = true;
      setImmediate(() => applyQueuedCompanionResize(request));
    }
    return;
  }
  pendingCompanionResizes.delete(request.window);
}

/** Queue companion live resizes so stale IPC messages cannot build up. */
export function queueCompanionWindowSizeDuringGesture(
  window: BrowserWindow,
  width: number,
  height: number,
): boolean {
  if (!isCompanionWindow(window)) return false;

  let request = pendingCompanionResizes.get(window);
  if (!request) {
    request = { window, width, height, scheduled: true };
    pendingCompanionResizes.set(window, request);
    setImmediate(() => applyQueuedCompanionResize(request!));
  } else {
    request.width = width;
    request.height = height;
  }
  return true;
}

/** Drop any live-gesture conversion/queue before the authoritative final set. */
export function finishCompanionWindowResize(window: BrowserWindow): void {
  pendingCompanionResizes.delete(window);
}

function installCompanionInputBlurHandler(window: BrowserWindow): void {
  const windowId = window.id;
  const onFocus = () => {
    if (
      explicitInputFocusWindows.has(windowId) ||
      recoveringCompanionFocusWindows.has(windowId) ||
      window.isDestroyed()
    )
      return;

    const hwnd = nativeWindowHandle(window);
    const foreground = nativeWindowControl?.getForegroundWindow() ?? null;
    if (hwnd === null || foreground !== hwnd) return;

    const rememberedForeground =
      rememberedCompanionForegroundWindows.get(windowId);
    if (rememberedForeground !== undefined && rememberedForeground !== hwnd) {
      previousForegroundWindows.set(windowId, rememberedForeground);
    }

    // Chromium can activate a frameless Electron window after dispatching the
    // renderer mouse event even while WS_EX_NOACTIVATE is present. Recover in
    // the host focus event, but only when the renderer has not explicitly
    // entered text-input mode.
    recoveringCompanionFocusWindows.add(windowId);
    try {
      restoreCompanionMouseInput(window);
    } finally {
      recoveringCompanionFocusWindows.delete(windowId);
    }
  };
  const onBlur = () => {
    const hwnd = nativeWindowHandle(window);
    const foreground = nativeWindowControl?.getForegroundWindow() ?? null;
    if (
      hwnd !== null &&
      foreground !== null &&
      foreground !== hwnd &&
      !explicitInputFocusWindows.has(windowId)
    ) {
      rememberedCompanionForegroundWindows.set(windowId, foreground);
    }

    // Changing focusability while entering text-input mode can emit a
    // transient blur. The explicit request is still in flight, so restoring
    // no-activate mode here would immediately undo focusCompanionInput() and
    // make Windows bounce between the companion and the taskbar.
    //
    // When the renderer really leaves input mode, restoreCompanionMouseInput()
    // clears both the explicit marker and the saved foreground HWND before the
    // delayed BrowserWindow blur can arrive. Only an unpaired activation with
    // a saved foreground window needs recovery here.
    if (
      !explicitInputFocusWindows.has(windowId) &&
      previousForegroundWindows.has(windowId)
    )
      restoreCompanionMouseInput(window);
  };
  window.on("focus", onFocus);
  window.on("blur", onBlur);
  window.once("closed", () => {
    window.off("focus", onFocus);
    window.off("blur", onBlur);
    // Electron emits `closed` after the native BrowserWindow is destroyed.
    // Use the captured ID; reading window.id in this callback throws
    // "Object has been destroyed" and aborts the state-transition command.
    explicitInputFocusWindows.delete(windowId);
    previousForegroundWindows.delete(windowId);
    rememberedCompanionForegroundWindows.delete(windowId);
    recoveringCompanionFocusWindows.delete(windowId);
  });
}

function registerPermanentClickThrough(window: BrowserWindow): void {
  const windowId = window.id;
  if (!permanentClickThroughWindows.has(windowId)) {
    permanentClickThroughWindows.add(windowId);
    // The `closed` event runs after Electron destroys the native object. Do
    // not read window.id from that callback; use the live ID captured above.
    window.once("closed", () => permanentClickThroughWindows.delete(windowId));
  }
  enforcePermanentClickThrough(window);
}

function keepFloatingUiBelowCompanionWindows(
  floatingWindow: BrowserWindow,
): void {
  if (floatingWindow.isDestroyed()) return;

  setCompanionAlwaysOnTop(floatingWindow, true);
  moveCompanionTop(floatingWindow);

  // All companion windows are topmost peers on Windows. Put the passive
  // floating surface at the bottom of that peer group, leaving every visible
  // interactive companion panel above it while keeping both above DAoC.
  for (const candidate of getAllWindows()) {
    if (
      candidate === floatingWindow ||
      !candidate.isVisible() ||
      getWindowLabel(candidate) === "launcher" ||
      getWindowLabel(candidate) === "splashscreen"
    )
      continue;
    setCompanionAlwaysOnTop(candidate, true);
    moveCompanionTop(candidate);
  }
  keepTooltipOverlayOnTop();
}

/**
 * The tooltip overlay draws tooltips on behalf of the panel underneath it, so it
 * has to sit above every companion window. Ordering is reasserted here — when a
 * panel is raised — and never on hover: restacking a window under the cursor is
 * what previously made hit testing oscillate between surfaces.
 */
function keepTooltipOverlayOnTop(): void {
  const overlay = getWindow(TOOLTIP_OVERLAY_LABEL);
  if (!overlay || overlay.isDestroyed() || !overlay.isVisible()) return;
  setCompanionAlwaysOnTop(overlay, true);
  moveCompanionTop(overlay);
}

/**
 * Keep the one screen-sized tooltip surface on the display containing the
 * hovered companion panel. Electron's display rectangles and the tooltip
 * anchor are both logical desktop coordinates, so getDisplayMatching is the
 * correct conversion for mixed-DPI layouts.
 */
export function positionTooltipOverlay(anchor: unknown): void {
  if (!anchor || typeof anchor !== "object") return;
  const value = anchor as Record<string, unknown>;
  const x = value.x;
  const y = value.y;
  const width = value.width;
  const height = value.height;
  if (
    typeof x !== "number" ||
    typeof y !== "number" ||
    typeof width !== "number" ||
    typeof height !== "number" ||
    !Number.isFinite(x) ||
    !Number.isFinite(y) ||
    !Number.isFinite(width) ||
    !Number.isFinite(height)
  )
    return;

  const overlay = getWindow(TOOLTIP_OVERLAY_LABEL);
  if (!overlay || overlay.isDestroyed()) return;
  // The anchor comes from getBoundingClientRect(), so it is routinely
  // fractional. Electron's Rectangle argument converter only accepts integers
  // and throws "conversion failure" on a sub-pixel rectangle, which would
  // abort the tooltip event before it reached any window.
  const display = screen.getDisplayMatching({
    x: Math.round(x),
    y: Math.round(y),
    width: Math.max(1, Math.round(width)),
    height: Math.max(1, Math.round(height)),
  });
  const target = display.workArea;
  const current = overlay.getBounds();
  if (
    current.x === target.x &&
    current.y === target.y &&
    current.width === target.width &&
    current.height === target.height
  )
    return;
  setWindowBoundsProgrammatically(overlay, target, false);
}

function raiseCompanionWindowTopmost(window: BrowserWindow): void {
  // This is an explicit z-order request only. Normal companion opening relies
  // on the alwaysOnTop BrowserWindow option and avoids this synchronous path.
  setCompanionAlwaysOnTop(window, true);
  if (getWindowLabel(window) === "floatingui")
    keepFloatingUiBelowCompanionWindows(window);
  else moveCompanionTop(window);
  enforcePermanentClickThrough(window);
  if (getWindowLabel(window) !== TOOLTIP_OVERLAY_LABEL)
    keepTooltipOverlayOnTop();
}

/**
 * Keep a freshly revealed panel underneath the tooltip overlay.
 *
 * Showing a panel puts it at the front of the Windows topmost band, above the
 * overlay that draws that panel's own tooltips. Restacking the overlay itself
 * is what has to be avoided: it is a screen-sized layered surface over the
 * fullscreen game, and moving it forces a full-screen recomposition that can
 * block the main process for seconds. Inserting the small panel directly below
 * the overlay reaches the same order through one z-order call on an ordinary
 * window — the same operation Electron has just performed to show it.
 */
function placeCompanionBelowTooltipOverlay(window: BrowserWindow): void {
  if (getWindowLabel(window) === TOOLTIP_OVERLAY_LABEL) return;
  const overlay = getWindow(TOOLTIP_OVERLAY_LABEL);
  if (!overlay || overlay.isDestroyed() || !overlay.isVisible()) return;

  const overlayHwnd = nativeWindowHandle(overlay);
  const hwnd = nativeWindowHandle(window);
  if (overlayHwnd === null || hwnd === null) return;
  try {
    nativeWindowControl?.placeBelowNoActivate(hwnd, overlayHwnd);
  } catch (error) {
    console.warn(
      "[BTUI] Could not place a companion panel below the tooltip overlay",
      error,
    );
  }
}

export function showCompanionWindowInactive(window: BrowserWindow): void {
  // Apply the input policy before the visibility transition. Companion
  // windows are created non-focusable on Windows, so this only restores
  // hit-testing; it does not run a native focus or z-order operation.
  const hwnd = nativeWindowHandle(window);
  const foreground = nativeWindowControl?.getForegroundWindow() ?? null;
  if (hwnd !== null && foreground !== null && foreground !== hwnd) {
    rememberedCompanionForegroundWindows.set(window.id, foreground);
  }
  restoreCompanionMouseInput(window);
  if (window.isMinimized()) window.restore();
  if (process.platform === "win32" || process.platform === "linux") {
    // Reassert the Electron topmost band immediately before showing. The
    // BrowserWindow option is not reliable after a hidden window has been
    // recreated/restored, and without this the companion is visible but ends
    // up underneath the fullscreen game window. setAlwaysOnTop changes z-order
    // without activating the window, unlike the old native click-time hook.
    setCompanionAlwaysOnTop(window, true);
    // showInactive preserves the game's focus on Linux/X11 as well as
    // Windows. Electron cannot provide that operation on native Wayland, so
    // use show there and still keep the companion above the game.
    if (process.platform !== "linux" || !isLinuxWaylandSession)
      window.showInactive();
    else window.show();
    if (process.platform === "win32" && hwnd !== null) {
      nativeWindowControl?.showChildWindowsNoActivate(hwnd);
      placeCompanionBelowTooltipOverlay(window);
    }
    return;
  }
  window.show();
}

export function getVisibleCompanionWindowLabels(): string[] {
  return getRegisteredCompanionWindows()
    .filter(({ window }) => !window.isDestroyed() && window.isVisible())
    .map(({ label }) => label);
}

/**
 * End the native companion-window session at a real game-process boundary.
 *
 * Character-select transitions intentionally preserve the renderer state, but
 * a process exit must retire every native surface. Reusing a hidden frameless
 * BrowserWindow across a new game session is what allows stale no-activate /
 * mouse-hit state to survive and produce a visible, dead window. The launcher
 * renderer receives the labels before this runs and recreates them once the
 * next authoritative in-world state is reached.
 */
export function closeCompanionWindowsForGameExit(
  labels: readonly string[],
): Promise<void> {
  return queueCompanionWindowTransition(async () => {
    await flushCompanionWindowStates();

    const closingWindows: Promise<void>[] = [];
    for (const { label, window } of getRegisteredCompanionWindows()) {
      if (
        window.isDestroyed() ||
        getWindowLabel(window) === "launcher" ||
        getWindowLabel(window) === "splashscreen"
      )
        continue;

      if (label === "floatingui") pendingFloatingUiEvents.splice(0);
      sendRuntimeEvent("btui-window-hidden", { label }, label);
      closingWindows.push(waitForWindowClosed(window));
      // Destroy every companion surface here, including ones that were already
      // hidden by an earlier transition. A clean native handle is part of the
      // session reset and avoids carrying a click-through style or renderer
      // process into the next game. Only labels from the exit snapshot are
      // restored later.
      prepareCompanionWindowForHide(window);
      window.destroy();
    }
    await Promise.all(closingWindows);
  });
}

/** Notify the renderer after a companion surface has become visible. */
function notifyCompanionWindowShown(window: BrowserWindow): void {
  const label = getWindowLabel(window);
  const descriptor = Object.values(descriptors).find(
    (candidate) => candidate.label === label,
  );
  if (!descriptor) return;

  sendRuntimeEvent(
    "force_show",
    {
      url: new URL(descriptor.route, "https://launcher.invalid").pathname,
      windowName: label,
    },
    label,
  );
}

/**
 * Reveal a newly-created companion surface after both Electron and the
 * renderer agree that its first logical size is ready. The renderer owns the
 * final BTUI dimensions; waiting for that one acknowledgement prevents a
 * stale persisted/native frame from being exposed during launcher startup.
 * Companion mode does not wait for a desktop foreground probe.
 */
async function showCompanionWindowWhenReady(
  window: BrowserWindow,
): Promise<void> {
  // The queued session cleanup may destroy this BrowserWindow while the
  // reveal is waiting its turn. Capture the ID before the await; Electron
  // throws if a destroyed BrowserWindow is queried for window.id.
  const windowId = window.id;
  const state = companionStartupStates.get(windowId);
  if (
    !state ||
    state.prewarm ||
    !state.nativeReady ||
    !state.rendererReady ||
    window.isDestroyed() ||
    window.isVisible()
  )
    return;

  if (window.isDestroyed() || window.isVisible()) return;
  try {
    // Serialize the reveal with the session transition queue so a game-exit
    // cleanup cannot destroy the surface between the readiness check and
    // showInactive(). This queue never performs focus or z-order work.
    await queueCompanionWindowTransition(async () => {
      if (window.isDestroyed() || window.isVisible()) {
        return;
      }
      showCompanionWindowInactive(window);
    });
  } catch (error) {
    console.warn(
      "[BTUI] Could not reveal companion window after startup",
      error,
    );
    return;
  }
  if (state.fallbackTimer) clearTimeout(state.fallbackTimer);
  companionStartupStates.delete(windowId);
  if (!window.isDestroyed() && window.isVisible())
    notifyCompanionWindowShown(window);
}

async function markCompanionRendererReady(
  window: BrowserWindow,
): Promise<void> {
  const state = companionStartupStates.get(window.id);
  if (!state) return;
  state.rendererReady = true;
  await showCompanionWindowWhenReady(window);
}

function flushPendingFloatingUiEvents(window: BrowserWindow): void {
  if (
    window.isDestroyed() ||
    getWindowLabel(window) !== "floatingui" ||
    pendingFloatingUiEvents.length === 0
  ) {
    return;
  }

  const events = pendingFloatingUiEvents.splice(0);
  sendRuntimeEvent("floating-ui-batch", { events }, "floatingui");
}

async function openWebview(args: Args): Promise<void> {
  const dto = args.dto as Record<string, unknown> | undefined;
  const requestedName =
    typeof dto?.WindowName === "string"
      ? dto.WindowName
      : typeof dto?.windowName === "string"
        ? dto.windowName
        : "";
  if (requestedName === "None") return;
  const prewarm = args.prewarm === true;
  const descriptor = descriptorFor(requestedName);
  const extra =
    args.extraData && typeof args.extraData === "object"
      ? (args.extraData as Record<string, unknown>)
      : undefined;
  const requestedScale =
    typeof extra?.scale === "number" && extra.scale >= 50 && extra.scale <= 150
      ? extra.scale / 100
      : undefined;
  const scaleValue = requestedScale ?? 1;
  const existing = getWindow(descriptor.label);
  if (existing && prewarm) return;
  if (existing) {
    if (toggleNames.has(requestedName) && !extra && existing.isVisible()) {
      hideCompanionWindow(existing);
      sendRuntimeEvent(
        "btui-window-hidden",
        { label: descriptor.label },
        descriptor.label,
      );
      return;
    }
    if (scaleValue !== 1) {
      const [x, y] = existing.getPosition();
      const bounds = {
        x,
        y,
        width: Math.round(descriptor.width * scaleValue),
        height: Math.round(descriptor.height * scaleValue),
      };
      if (!setCompanionWindowGeometry(existing, bounds))
        setWindowBoundsProgrammatically(existing, bounds, false);
      sendRuntimeEvent("update-scale", { scale: scaleValue }, descriptor.label);
    }
    applyInteractiveTransparentShape(existing, descriptor);
    if (descriptor.clickThrough) registerPermanentClickThrough(existing);
    sendWindowData(existing, descriptor, requestedName, extra);
    const startupState = companionStartupStates.get(existing.id);
    if (startupState?.prewarm) {
      // Still loading from a prewarm: reveal as soon as it is ready.
      startupState.prewarm = false;
      void showCompanionWindowWhenReady(existing);
      return;
    }
    if (startupState) {
      // A duplicate OpenWindow can arrive before Chromium has painted. Keep
      // the single pending show attached to ready-to-show.
      void showCompanionWindowWhenReady(existing);
      return;
    }
    showCompanionWindowInactive(existing);
    sendRuntimeEvent(
      "force_show",
      {
        url: new URL(descriptor.route, "https://launcher.invalid").pathname,
        windowName: requestedName,
      },
      descriptor.label,
    );
    return;
  }

  const width = Math.round(descriptor.width * scaleValue);
  const height = Math.round(descriptor.height * scaleValue);
  const bounds = descriptor.screenSized
    ? preferredCompanionWorkArea()
    : await companionInitialBounds(descriptor.label, width, height);
  const window = createLauncherWindow({
    ...descriptor,
    route: companionWindowRoute(descriptor.route, {
      scale: requestedScale,
      clickThrough: descriptor.clickThrough,
    }),
    width: bounds.width,
    height: bounds.height,
    x: bounds.x,
    y: bounds.y,
    show: false,
    // Normal companion panels paint a complete rectangular surface. Custom HUD
    // panels opt into native transparency; click-through surfaces are
    // transparent as well.
    transparent:
      (process.platform === "win32" || process.platform === "linux") &&
      Boolean(descriptor.clickThrough || descriptor.transparentSurface),
    skipTaskbar: process.platform === "win32",
    // Electron creates the native widget as non-activating. Keep that state
    // stable for the lifetime of the reused companion renderer; text fields
    // temporarily opt into focus through set_btui_input_focus.
    focusable: false,
    alwaysOnTop: process.platform === "win32" || process.platform === "linux",
    frame:
      (process.platform === "win32" || process.platform === "linux") &&
      descriptor.clickThrough
        ? false
        : process.platform !== "win32",
    // `frame:false` alone leaves Electron's Windows thick-frame/non-client
    // style enabled by default. Windows then contributes a native caption /
    // sizing border around the renderer, which appears as pale hairlines in
    // companion panels. Companion windows draw their own BTUI chrome, so the
    // native frame must be disabled as well.
    thickFrame: process.platform === "win32" ? false : undefined,
    shadow:
      (process.platform === "win32" || process.platform === "linux") &&
      descriptor.clickThrough
        ? false
        : process.platform !== "win32",
    resizable:
      (process.platform === "win32" || process.platform === "linux") &&
      descriptor.clickThrough
        ? false
        : process.platform !== "win32",
    // Companion panels remain visible and useful while DAoC owns the
    // foreground window. Do not let Chromium classify their renderers as
    // background pages: that throttles animation frames/timers and makes
    // transformed content and hover feedback visibly lag behind the mouse.
    backgroundThrottling: descriptor.backgroundThrottling ?? false,
  });
  applyInteractiveTransparentShape(window, descriptor);
  if (descriptor.transparentSurface && !descriptor.clickThrough) {
    const refreshShape = () =>
      applyInteractiveTransparentShape(window, descriptor);
    window.on("resize", refreshShape);
    window.once("closed", () => window.off("resize", refreshShape));
  }
  registerCompanionWindow(descriptor.label, window, {
    screenSized: descriptor.screenSized,
  });
  window.on("show", publishVisibleCompanionWindows);
  window.on("hide", publishVisibleCompanionWindows);
  window.on("closed", publishVisibleCompanionWindows);
  const nativeHwnd = nativeWindowHandle(window);
  if (nativeHwnd !== null) {
    nativeWindowControl?.installNoActivateMousePolicy(nativeHwnd);
    window.once("closed", () =>
      nativeWindowControl?.removeNoActivateMousePolicy(nativeHwnd),
    );
  }
  const startupState: CompanionStartupState = {
    nativeReady: false,
    // Transparent HUD surfaces (including Buffs and Debuffs) can paint their
    // first frame without Electron emitting ready-to-show. They already have
    // their final manifest dimensions, so do not make their visibility depend
    // on the renderer acknowledgement either.
    rendererReady: descriptor.transparentSurface === true,
    prewarm,
  };
  companionStartupStates.set(window.id, startupState);
  const windowId = window.id;
  window.once("closed", () => {
    // The `closed` event runs after destruction, so do not read window.id.
    if (startupState.fallbackTimer) clearTimeout(startupState.fallbackTimer);
    companionStartupStates.delete(windowId);
  });
  if (!descriptor.clickThrough) installCompanionInputBlurHandler(window);
  if (descriptor.label === "floatingui") {
    const windowId = window.id;
    floatingUiReadyWindows.delete(windowId);
    window.webContents.on("did-start-loading", () =>
      floatingUiReadyWindows.delete(windowId),
    );
    window.once("closed", () => {
      floatingUiReadyWindows.delete(windowId);
      pendingFloatingUiEvents.splice(0);
    });
  }
  if (descriptor.clickThrough) {
    registerPermanentClickThrough(window);
  }
  // Newly-created BTUI windows remain hidden until Electron has painted them
  // once, then reveal immediately and independently of desktop focus. Keep a
  // fallback outside ready-to-show: transparent BrowserWindows are allowed to
  // skip that event, and otherwise a missed event leaves the window hidden
  // forever. This is why toggling the setting later appeared to fix Buffs and
  // Debuffs — that path reuses an already-created window and skips startup.
  if (
    (PREWARMED_COMPANION_WINDOWS as readonly string[]).includes(requestedName)
  )
    keepAliveCompanionLabels.add(descriptor.label);
  startupState.fallbackTimer = setTimeout(() => {
    if (!companionStartupStates.has(windowId)) return;
    startupState.nativeReady = true;
    startupState.rendererReady = true;
    void showCompanionWindowWhenReady(window);
  }, 2_000);
  startupState.fallbackTimer.unref();
  window.once("ready-to-show", () => {
    startupState.nativeReady = true;
    void showCompanionWindowWhenReady(window);
  });
  window.webContents.once("did-finish-load", () =>
    sendWindowData(window, descriptor, requestedName, extra),
  );
}

/** Create the heavy companion windows hidden so the first open is instant. */
export async function prewarmCompanionWindows(): Promise<void> {
  for (const name of PREWARMED_COMPANION_WINDOWS) {
    try {
      await openWebview({ dto: { WindowName: name }, prewarm: true });
    } catch (error) {
      console.warn(`[BTUI] could not prewarm ${name}`, error);
    }
  }
}

export function dispatchProgressChannel(
  channelId: string,
  payload: unknown,
): void {
  if (!/^[a-fA-F0-9-]{16,64}$/.test(channelId))
    throw new Error("Invalid progress channel id");
  sendRuntimeEvent(`runtime-channel:${channelId}`, payload);
}

export function registerCompatibilityCommands(): void {
  registerCommand("list_btui_displays", () => listBtuiDisplays());
  registerCommand("suppress_btui_window_border", (_args, context) => {
    // Legacy BTUI surfaces ask the native host to remove the OS-drawn border.
    // Companion windows already create with no frame/shadow, but registering
    // the command keeps the shared renderer contract valid in Electron too.
    const window = senderWindow(context.senderId);
    if (!window.isDestroyed()) window.setHasShadow(false);
  });
  registerCommand("window_close", (_args, context) => {
    const window = senderWindow(context.senderId);
    if (isCompanionWindow(window)) {
      const label = getWindowLabel(window);
      if (label && keepAliveCompanionLabels.has(label)) {
        hideCompanionWindow(window);
        sendRuntimeEvent("btui-window-hidden", { label }, label);
      } else closeCompanionWindow(window);
    } else window.close();
  });
  registerCommand("open_webview_window", openWebview);
  registerCommand("get_visible_btui_windows", () =>
    visibleCompanionWindowNames(),
  );
  registerCommand("prewarm_companion_windows", () => prewarmCompanionWindows());
  registerCommand("open_companion_chat_link", (args) =>
    openWebview(companionChatLinkDestination(args.link)),
  );
  // Blackthorn keybinds are evaluated by the game bridge. In Companion mode the
  // CEF overlay forwards them here; the window name toggles like a menu click.
  registerCommand("toggle_companion_window", (args) => {
    const name = companionKeybindWindowName(args.key);
    if (!name) throw new Error("Unknown companion keybind window.");
    return openWebview({ dto: { WindowName: name } });
  });
  // The floating UI's position is chosen by dragging a stand-in window around
  // the desktop, so it has to be a real launcher window. Opening it through the
  // ordinary window path made it an in-game surface whenever the game was up,
  // where there is no desktop to drag it across and nothing to read a screen
  // position back from. A command of its own is also narrow enough to hand to
  // an in-game settings window, which is where it is asked for from.
  registerCommand("open_floating_ui_position_editor", () =>
    openWebview({ dto: { WindowName: "FloatingUiPositionEditor" } }),
  );
  registerCommand("open_window", (args) => {
    const name = stringArg(args, "open");
    if (name === "None") {
      for (const window of getAllWindows())
        if (getWindowLabel(window) !== "launcher") hideCompanionWindow(window);
      return;
    }
    const descriptor = descriptorFor(name);
    const window = getWindow(descriptor.label);
    if (window?.isVisible()) hideCompanionWindow(window);
    else if (window) {
      showCompanionWindowInactive(window);
      notifyCompanionWindowShown(window);
    } else return openWebview({ dto: { WindowName: name } });
  });
  registerCommand("hide_companion_windows", () =>
    queueCompanionWindowTransition(async () => {
      // Persist the latest desktop geometry before replacing interactive
      // BrowserWindows during the region transition.
      await flushCompanionWindowStates();

      const hidden: string[] = [];
      const closingWindows: Promise<void>[] = [];
      for (const window of getAllWindows()) {
        const label = getWindowLabel(window);
        if (label === "floatingui") pendingFloatingUiEvents.splice(0);
        if (
          label === "launcher" ||
          label === "splashscreen" ||
          !window.isVisible()
        )
          continue;
        // A tooltip left on the overlay belongs to a panel that is going away
        // with this transition, so clear it before the surface is hidden.
        if (label === TOOLTIP_OVERLAY_LABEL)
          sendRuntimeEvent("bt-tooltip-hide", {}, label);
        hidden.push(label);
        sendRuntimeEvent("btui-window-hidden", { label }, label);
        // Electron 22 can leave a reused frameless BrowserWindow with a live
        // renderer but dead mouse dispatch after hide/show. Passive overlays do
        // not need DOM input, so only interactive panels are recreated later.
        prepareCompanionWindowForHide(window);
        if (permanentClickThroughWindows.has(window.id)) window.hide();
        else {
          closingWindows.push(waitForWindowClosed(window));
          window.destroy();
        }
      }
      await Promise.all(closingWindows);
      return hidden;
    }),
  );
  registerCommand("show_companion_windows", (args) =>
    queueCompanionWindowTransition(async () => {
      if (!Array.isArray(args.labels))
        throw new TypeError("labels must be an array");

      for (const value of args.labels) {
        if (typeof value !== "string")
          throw new TypeError("labels must contain only strings");
        const label = value.toLowerCase();
        const window = getWindow(label);
        if (window) {
          showCompanionWindowInactive(window);
          notifyCompanionWindowShown(window);
          continue;
        }

        // Interactive panels destroyed during the transition are recreated from
        // their descriptor. Their saved position and size are loaded by the
        // normal companion-window creation path.
        const requestedName = descriptorNameForLabel(label);
        if (!requestedName) {
          console.warn(`[BTUI] Cannot recreate companion window '${label}'`);
          continue;
        }
        await openWebview({ dto: { WindowName: requestedName } });
      }
    }),
  );
  registerCommand("hide_btui_window", (args) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label);
    // Hiding a surface is intentionally idempotent. The login transition can
    // retire a legacy window before it was ever created.
    if (!window) return false;
    if (label === "floatingui") pendingFloatingUiEvents.splice(0);
    hideCompanionWindow(window);
    sendRuntimeEvent("btui-window-hidden", { label }, label);
    return true;
  });
  // The same, for a page that knows the window by the name the server uses
  // ("Map") rather than by its companion label.
  registerCommand("hide_btui_window_by_name", (args) => {
    const descriptor = descriptors[stringArg(args, "windowName")];
    const window = descriptor ? getWindow(descriptor.label) : undefined;
    if (!descriptor || !window) return false;
    hideCompanionWindow(window);
    sendRuntimeEvent(
      "btui-window-hidden",
      { label: descriptor.label },
      descriptor.label,
    );
    return true;
  });
  registerCommand("close_btui_window", (args) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label);
    if (!window) return false;
    if (label === "floatingui") pendingFloatingUiEvents.splice(0);
    // Notify the renderer before destruction so listeners can release any
    // hidden-window state. The BrowserWindow itself is then retired instead of
    // being reused after a native focus/visibility transition.
    sendRuntimeEvent("btui-window-hidden", { label }, label);
    closeCompanionWindow(window);
    return true;
  });
  registerCommand("show_open_window", (args) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label);
    if (!window) throw new Error(`BTUI window '${label}' does not exist`);
    if (window.isMinimized()) window.restore();
    showCompanionWindowInactive(window);
    notifyCompanionWindowShown(window);
  });
  registerCommand("set_window_geometry", (args, context) => {
    const window = senderWindow(context.senderId);
    const bounds = {
      x: Math.round(finiteArg(args, "x")),
      y: Math.round(finiteArg(args, "y")),
      width: Math.max(1, Math.round(finiteArg(args, "width"))),
      height: Math.max(1, Math.round(finiteArg(args, "height"))),
    };
    if (!setCompanionWindowGeometry(window, bounds))
      setWindowBoundsProgrammatically(window, bounds, false);
  });
  registerCommand("set_current_window_position", (args, context) => {
    const window = senderWindow(context.senderId);
    const x = Math.round(finiteArg(args, "x"));
    const y = Math.round(finiteArg(args, "y"));
    const [width, height] = window.getSize();
    if (!setCompanionWindowGeometry(window, { x, y, width, height }))
      window.setPosition(x, y, false);
  });
  // A companion surface is a real window on the desktop, and a real window can
  // only be seen through natively: CSS opacity blends the page against the
  // window's own opaque plate, which reads as the window turning black. In game
  // the surface is transparent to begin with, so there this is not needed.
  //
  // The result says whether the platform actually applied it — setOpacity does
  // nothing on Linux — so the renderer can fall back to blending in CSS rather
  // than dropping the setting on the floor.
  registerCommand("set_current_window_opacity", (args, context) => {
    const requested = Math.max(0, Math.min(1, finiteArg(args, "opacity")));
    const window = senderWindow(context.senderId);
    window.setOpacity(requested);
    return Math.abs(window.getOpacity() - requested) < 0.001;
  });
  // In game the bridge centres a surface on the D3D9 viewport it measures. A
  // companion BTUI window is a real window on a real desktop, so here the
  // display it is sitting on is the thing to centre it against.
  registerCommand("center_btui_window_x", (args, context) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label) ?? senderWindow(context.senderId);
    const bounds = window.getBounds();
    const area = screen.getDisplayMatching(bounds).workArea;
    const x = Math.round(area.x + (area.width - bounds.width) / 2);
    if (
      !setCompanionWindowGeometry(window, {
        x,
        y: bounds.y,
        width: bounds.width,
        height: bounds.height,
      })
    )
      window.setPosition(x, bounds.y, false);
  });
  registerCommand("get_current_window_name", (_args, context) =>
    getWindowLabel(senderWindow(context.senderId)),
  );
  registerCommand("get_exe_path", () => process.execPath);
  registerCommand(
    "resolve_hostname_to_ipv4",
    async (args) =>
      (await lookup(stringArg(args, "host").trim(), { family: 4 })).address,
  );
  registerCommand("delete_delve_file", async () => {
    if (process.platform !== "win32")
      throw new Error("Delve file deletion is only supported on Windows");
    const target = path.join(
      app.getPath("documents"),
      "Electronic Arts",
      "Dark age of Camelot",
      "delve.txt",
    );
    return rm(target).then(
      () => "Delve file deleted successfully",
      (error: NodeJS.ErrnoException) => {
        if (error.code === "ENOENT")
          return "Delve file not found (nothing to delete)";
        throw error;
      },
    );
  });
  registerCommand("start_shift_drag", (_args, context) => {
    if (!nativeWindowControl?.isShiftPressed()) return false;
    return startTrackedWindowDrag(senderWindow(context.senderId));
  });
  registerCommand("show_queue_ready_notification", () => {
    if (!Notification.isSupported())
      throw new Error("Desktop notifications are not supported on this system");
    const notification = new Notification({
      title: "Enter the Realm",
      body: "Your queue is ready. Blackthorn is waiting for you.",
      urgency: "critical",
      timeoutType: "never",
    });
    notification.on("click", () => {
      const launcher = getWindow("launcher");
      launcher?.show();
      launcher?.focus();
    });
    notification.show();
  });
  registerCommand("get_btui_active", () =>
    getAllWindows().some(
      (window) => getWindowLabel(window) !== "launcher" && window.isFocused(),
    ),
  );
  registerCommand(
    "get_daoc_active",
    () =>
      getGameActivity() === "running" &&
      !getAllWindows().some((window) => window.isFocused()),
  );
  registerCommand("is_game_running", () => getGameActivity() === "running");
  registerCommand("set_companion_window_open", (args) => {
    const windowName = stringArg(args, "windowName");
    if (typeof args.isOpen !== "boolean")
      throw new TypeError("isOpen must be a boolean");

    const launcher = getWindow("launcher");
    if (!launcher) throw new Error("Launcher window is unavailable");

    // Keep one authoritative SignalR connection in the launcher renderer.
    // Companion renderers only announce their holder changes through this
    // targeted event; they never subscribe to the hub themselves.
    sendRuntimeEvent(
      "companion-window-open-state",
      { windowName, isOpen: args.isOpen },
      "launcher",
    );
    return true;
  });
  registerCommand("apply_btui_noactivate", (_args, context) => {
    const window = senderWindow(context.senderId);
    if (isCompanionWindow(window)) {
      restoreCompanionMouseInput(window);
      return;
    }

    window.setFocusable(false);
    enforcePermanentClickThrough(window);
    // Companion windows are revealed by the Electron ready-to-show path. Keep
    // the legacy show behavior only for non-companion native hosts.
    if (!window.webContents.getURL().includes("btuiHost=companion"))
      showCompanionWindowInactive(window);
  });
  registerCommand("companion_window_ready", (_args, context) => {
    const window = senderWindow(context.senderId);
    if (!isCompanionWindow(window))
      throw new Error("Only companion windows can become ready.");
    return markCompanionRendererReady(window);
  });
  registerCommand("set_btui_input_focus", async (args, context) => {
    const window = senderWindow(context.senderId);
    if (typeof args.focused !== "boolean")
      throw new TypeError("focused must be a boolean");
    if (permanentClickThroughWindows.has(window.id)) {
      enforcePermanentClickThrough(window);
      return;
    }
    if (isCompanionWindow(window)) {
      if (args.focused) focusCompanionInput(window);
      else restoreCompanionMouseInput(window);
      return;
    }
    window.setFocusable(args.focused);
    if (args.focused) {
      window.focus();
      return;
    }
    if (window.webContents.getURL().includes("btuiHost=companion"))
      window.showInactive();
    else showCompanionWindowInactive(window);
  });
  registerCommand(
    "set_current_window_clickthrough_title_region",
    (args, context) => {
      const window = senderWindow(context.senderId);
      const titleHeight = finiteArg(args, "titleHeight");
      const cursor = screen.getCursorScreenPoint();
      const bounds = window.getBounds();
      const within =
        cursor.x >= bounds.x &&
        cursor.x <= bounds.x + bounds.width &&
        cursor.y >= bounds.y &&
        cursor.y <= bounds.y + bounds.height;
      const ignore = within && cursor.y > bounds.y + titleHeight;
      window.setIgnoreMouseEvents(ignore, { forward: true });
      return ignore;
    },
  );
  // The rectangles (page CSS pixels) a mostly click-through window takes the
  // mouse in; everywhere else in the window passes to the game behind it.
  registerCommand(
    "set_current_window_clickthrough_hit_areas",
    (args, context) => {
      const window = senderWindow(context.senderId);
      // Companion panels own their mouse/focus state through the native
      // no-activate protocol (restoreCompanionMouseInput). Toggling
      // setIgnoreMouseEvents under it leaves the panel unclickable and
      // undraggable and breaks keybinds. The renderer's own companion check
      // misses packaged windows, whose btuiHost sits inside `redirect`.
      if (isCompanionWindow(window)) return false;
      const rects = Array.isArray(args?.rects) ? args.rects : [];
      const cursor = screen.getCursorScreenPoint();
      const bounds = window.getContentBounds();
      const zoom = window.webContents.getZoomFactor() || 1;
      const x = (cursor.x - bounds.x) / zoom;
      const y = (cursor.y - bounds.y) / zoom;
      const inside = rects.some((rect: unknown) => {
        if (!rect || typeof rect !== "object") return false;
        const r = rect as Record<string, unknown>;
        const left = Number(r.x);
        const top = Number(r.y);
        const width = Number(r.width);
        const height = Number(r.height);
        return (
          [left, top, width, height].every(Number.isFinite) &&
          x >= left &&
          x <= left + width &&
          y >= top &&
          y <= top + height
        );
      });
      window.setIgnoreMouseEvents(!inside, { forward: true });
      return !inside;
    },
  );
  registerCommand("set_mouse_enabled", (args, context) => {
    if (typeof args.enabled !== "boolean")
      throw new TypeError("enabled must be a boolean");
    const window = senderWindow(context.senderId);
    if (permanentClickThroughWindows.has(window.id)) {
      enforcePermanentClickThrough(window);
      return;
    }
    if (isCompanionWindow(window)) {
      if (args.enabled) restoreCompanionMouseInput(window);
      else {
        window.setIgnoreMouseEvents(true, { forward: true });
        const hwnd = nativeWindowHandle(window);
        if (hwnd !== null) nativeWindowControl?.applyClickThrough(hwnd);
        mouseEnabled.set(context.senderId, false);
      }
      return;
    }
    mouseEnabled.set(context.senderId, args.enabled);
    window.setIgnoreMouseEvents(!args.enabled, {
      forward: true,
    });
  });
  registerCommand(
    "get_mouse_enabled",
    (_args, context) => mouseEnabled.get(context.senderId) ?? true,
  );
  registerCommand("customize_window", (_args, context) => {
    const window = senderWindow(context.senderId);
    window.setAlwaysOnTop(true);
    window.setSkipTaskbar(true);
    window.setHasShadow(false);
  });
  registerCommand("start_window_drag", (_args, context) => {
    return startTrackedWindowDrag(senderWindow(context.senderId));
  });
  // The tracked drag completes independently after the invoke has returned.
  registerCommand("wait_for_window_drag_end", () => undefined);
  registerCommand("flush_window_state", () => flushCompanionWindowStates());
  registerCommand("raise_window_topmost", (_args, context) => {
    const window = senderWindow(context.senderId);
    raiseCompanionWindowTopmost(window);
  });
  registerCommand("floating_ui_ready", async (_args, context) => {
    const window = senderWindow(context.senderId);
    if (getWindowLabel(window) !== "floatingui")
      throw new Error("Only the FloatingUI window can become ready.");

    floatingUiReadyWindows.add(window.id);
    flushPendingFloatingUiEvents(window);
    await markCompanionRendererReady(window);
    return true;
  });
  registerCommand("send_floating_ui_batch", (args) => {
    if (!Array.isArray(args.events))
      throw new TypeError("events must be an array");

    const floatingWindow = getWindow("floatingui");
    if (!floatingWindow || floatingWindow.isDestroyed()) return false;

    if (!floatingUiReadyWindows.has(floatingWindow.id)) {
      pendingFloatingUiEvents.push(...args.events);
      if (pendingFloatingUiEvents.length > MAX_PENDING_FLOATING_UI_EVENTS) {
        pendingFloatingUiEvents.splice(
          0,
          pendingFloatingUiEvents.length - MAX_PENDING_FLOATING_UI_EVENTS,
        );
      }
      return true;
    }

    sendRuntimeEvent(
      "floating-ui-batch",
      { events: args.events },
      "floatingui",
    );
    return true;
  });
  registerCommand("get_windows_text_scale_factor", () =>
    getWindowsTextScaleFactor(),
  );
  const unsupported = (name: string, reason: string) =>
    registerCommand(name, () => {
      throw new Error(
        `${name} is unsupported by the Electron runtime: ${reason}`,
      );
    });
  unsupported(
    "move_window_native",
    "programmatic native drag is not exposed by Electron",
  );
  unsupported(
    "disable_window_animations",
    "Electron does not expose per-window DWM transition flags",
  );
}
