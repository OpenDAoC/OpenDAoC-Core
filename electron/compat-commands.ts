import { app, BrowserWindow, Notification, screen } from "electron";
import { lookup } from "node:dns/promises";
import { rm } from "node:fs/promises";
import { spawnSync } from "node:child_process";
import path from "node:path";
import { registerCommand } from "./command-registry.js";
import { getGameActivity } from "./game-activity.js";
import {
  createLauncherWindow,
  getAllWindows,
  getWindow,
  getWindowLabel,
  sendRuntimeEvent,
  setWindowBoundsProgrammatically,
  setWindowSizeProgrammatically,
} from "./window-manager.js";
import {
  createSystemProcessAdapter,
  findDaocProcess,
} from "../node-src/services/processes.ts";
import {
  createKoffiWin32Api,
  WindowsWindowControl,
} from "../node-src/native/index.ts";
import {
  companionInitialBounds,
  flushCompanionWindowStates,
  listBtuiDisplays,
  preferredCompanionWorkArea,
  registerCompanionWindow,
} from "./btui-presentation.js";

type Args = Record<string, unknown>;

interface WindowDescriptor {
  route: string;
  label: string;
  width: number;
  height: number;
  title?: string;
  screenSized?: boolean;
  clickThrough?: boolean;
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
  LootRoll: {
    route: "/btui/lootroll",
    label: "lootroll",
    width: 432,
    height: 123,
  },
  Craft: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  Enhance: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  Template: { route: "/btui/craft", label: "craft", width: 1000, height: 640 },
  LFG: { route: "/btui/lfg", label: "lfg", width: 850, height: 580 },
  Group: { route: "/btui/group", label: "group", width: 825, height: 535 },
  GuildFinder: {
    route: "/btui/guildfinder",
    label: "guildfinder",
    width: 850,
    height: 580,
  },
  Guild: { route: "/btui/guild", label: "guild", width: 943, height: 620 },
  RealmWar: {
    route: "/btui/realmwar",
    label: "realmwar",
    width: 1180,
    height: 760,
  },
  GmNpc: { route: "/btui/gmnpc", label: "gmnpc", width: 980, height: 660 },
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
    route: "/btui/keepreforge",
    label: "keepreforge",
    width: 890,
    height: 620,
  },
  Reforge: {
    route: "/btui/keepreforge",
    label: "keepreforge",
    width: 890,
    height: 620,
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
    width: 275,
    height: 310,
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
  },
  MiniMenuToggle: {
    route: "/btui/menu?variant=bt",
    label: "btmenu",
    width: 332,
    height: 76,
  },
  MiniMenu: {
    route: "/btui/minimenu",
    label: "minimenu",
    width: 320,
    height: 300,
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
  Tips: { route: "/btui/tips", label: "tips", width: 563, height: 203 },
  FloatingUI: {
    route: "/btui/floating-ui",
    label: "floatingui",
    width: 520,
    height: 256,
  },
  FloatingUi: {
    route: "/btui/floating-ui",
    label: "floatingui",
    width: 520,
    height: 256,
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
  },
  Compass: {
    route: "/btui/ezcompass",
    label: "ezcompass",
    width: 520,
    height: 59,
  },
  PatchNotes: {
    route: "/btui/patchnotes",
    label: "patchnotes",
    width: 600,
    height: 700,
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
  },
  NegativeEffects: {
    route: "/btui/negativeeffects",
    label: "negativeeffects",
    width: 542,
    height: 100,
  },
  TooltipOverlay: {
    route: "/btui/tooltip-overlay",
    label: "tooltip-overlay",
    width: 1920,
    height: 1080,
    screenSized: true,
    clickThrough: true,
  },
};

const toggleNames = new Set([
  "Map",
  "Craft",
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
  "LootRoll",
  "LFG",
  "GuildFinder",
  "Guild",
  "RealmWar",
  "GmNpc",
  "Chat",
  "InGameSettings",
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
  "Tips",
  "FloatingUI",
]);
const mouseEnabled = new Map<number, boolean>();
const permanentClickThroughWindows = new Set<number>();
let launcherAccountName = "";
const nativeWindowControl =
  process.platform === "win32"
    ? new WindowsWindowControl(createKoffiWin32Api())
    : undefined;

function nativeWindowHandle(window: BrowserWindow): bigint {
  const bytes = window.getNativeWindowHandle();
  if (bytes.length === 8) return bytes.readBigUInt64LE();
  if (bytes.length === 4) return BigInt(bytes.readUInt32LE());
  throw new Error(`Unsupported native window handle size: ${bytes.length}.`);
}

function senderWindow(senderId: number): BrowserWindow {
  const window = getAllWindows().find(
    (candidate) => candidate.webContents.id === senderId,
  );
  if (!window) throw new Error("Sender window is unavailable");
  return window;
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
  if (!control?.isLeftButtonPressed()) return false;

  finishTrackedWindowDrag(window.id, false);
  const cursor = screen.getCursorScreenPoint();
  const [windowX, windowY] = window.getPosition();
  const offsetX = cursor.x - windowX;
  const offsetY = cursor.y - windowY;
  const onClosed = () => finishTrackedWindowDrag(window.id, false);
  const timer = setInterval(() => {
    try {
      if (window.isDestroyed() || !control.isLeftButtonPressed()) {
        finishTrackedWindowDrag(window.id);
        return;
      }
      const nextCursor = screen.getCursorScreenPoint();
      window.setPosition(nextCursor.x - offsetX, nextCursor.y - offsetY, false);
    } catch (error) {
      finishTrackedWindowDrag(window.id, false);
      console.warn("[BTUI] Window drag ended unexpectedly", error);
    }
  }, 8);
  timer.unref();
  activeWindowDrags.set(window.id, { timer, window, onClosed });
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
          : undefined;
  const script = `(() => {
    ${tab ? `localStorage.setItem("Tab", ${JSON.stringify(JSON.stringify({ tab }))}); window.dispatchEvent(new CustomEvent("btui-tab-updated", { detail: ${JSON.stringify({ tab })} }));` : ""}
    ${requestedName === "RealmWarMap" ? `localStorage.setItem("Map", ${JSON.stringify(JSON.stringify({ map: "Frontiers" }))});` : ""}
    ${payload === undefined ? `localStorage.removeItem("WindowExtraData"); window.dispatchEvent(new CustomEvent("btui-window-extra-data"));` : `localStorage.setItem("WindowExtraData", ${JSON.stringify(JSON.stringify(payload))}); window.dispatchEvent(new CustomEvent("btui-window-extra-data", { detail: ${JSON.stringify(payload)} }));`}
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

function disableCompanionWindowTransitions(window: BrowserWindow): void {
  if (!nativeWindowControl) return;
  try {
    nativeWindowControl.disableTransitions(nativeWindowHandle(window));
  } catch (error) {
    // A DWM policy or compatibility layer may reject the attribute. Showing
    // the window is still more important than removing its transition.
    console.warn("[BTUI] Could not disable window transitions", error);
  }
}

function enforcePermanentClickThrough(window: BrowserWindow): void {
  if (!permanentClickThroughWindows.has(window.id)) return;
  window.setFocusable(false);
  window.setIgnoreMouseEvents(true, { forward: true });
  mouseEnabled.set(window.webContents.id, false);
  if (!nativeWindowControl) return;
  try {
    // Electron applies WS_EX_TRANSPARENT for setIgnoreMouseEvents(), but the
    // style can be rebuilt while a transparent window is shown for the first
    // time. Set both bits natively after show so an invisible full-screen
    // tooltip surface can never intercept clicks meant for DAoC.
    nativeWindowControl.applyClickThrough(nativeWindowHandle(window));
  } catch (error) {
    console.warn("[BTUI] Could not enforce native click-through", error);
  }
}

function prepareCompanionWindowForInactiveShow(window: BrowserWindow): void {
  if (process.platform !== "win32") return;
  // Apply no-activate before the first visible frame. Applying it from React
  // after show left a short interval where Windows could treat the new HWND as
  // an activating app window and reveal/flash the taskbar over fullscreen DAoC.
  // Do not call Electron's setFocusable(false) before Chromium's first show:
  // on Windows that can leave the renderer's child HWND unable to receive
  // mouse input. The native extended style prevents activation without
  // disabling hit testing, and the existing post-show focus protocol can still
  // toggle Electron focusability when text input explicitly needs it.
  if (!nativeWindowControl) return;
  try {
    nativeWindowControl.applyNoActivate(nativeWindowHandle(window));
  } catch (error) {
    console.warn("[BTUI] Could not prepare inactive window show", error);
  }
}

function raiseCompanionWindowTopmost(window: BrowserWindow): void {
  if (nativeWindowControl) {
    try {
      nativeWindowControl.makeTopmostNoActivate(nativeWindowHandle(window));
      enforcePermanentClickThrough(window);
      return;
    } catch (error) {
      console.warn("[BTUI] Could not reassert native topmost position", error);
    }
  }
  window.setAlwaysOnTop(true);
  window.moveTop();
  enforcePermanentClickThrough(window);
}

export function showCompanionWindowInactive(window: BrowserWindow): void {
  if (process.platform === "win32") {
    // All companion surfaces are topmost peers. showInactive() makes a hidden
    // surface visible without stealing DAoC's focus, but Windows may leave it
    // underneath an older topmost BTUI window. Explicitly raise it within the
    // topmost band so a menu click cannot create a technically-visible window
    // that the player never sees.
    prepareCompanionWindowForInactiveShow(window);
    disableCompanionWindowTransitions(window);
    window.showInactive();
    raiseCompanionWindowTopmost(window);
    return;
  }
  window.show();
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
  const descriptor = descriptorFor(requestedName);
  const extra =
    args.extraData && typeof args.extraData === "object"
      ? (args.extraData as Record<string, unknown>)
      : undefined;
  const scaleValue =
    typeof extra?.scale === "number" && extra.scale >= 50 && extra.scale <= 150
      ? extra.scale / 100
      : 1;
  const existing = getWindow(descriptor.label);
  if (existing) {
    if (toggleNames.has(requestedName) && !extra && existing.isVisible()) {
      existing.hide();
      return;
    }
    if (scaleValue !== 1) {
      setWindowSizeProgrammatically(
        existing,
        Math.round(descriptor.width * scaleValue),
        Math.round(descriptor.height * scaleValue),
        false,
      );
      sendRuntimeEvent("update-scale", { scale: scaleValue }, descriptor.label);
    }
    sendWindowData(existing, descriptor, requestedName, extra);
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
    route: `${descriptor.route}${descriptor.route.includes("?") ? "&" : "?"}windowScale=${scaleValue}&btuiHost=companion`,
    width: bounds.width,
    height: bounds.height,
    x: bounds.x,
    y: bounds.y,
    show: false,
    transparent: process.platform === "win32",
    skipTaskbar: process.platform === "win32",
    alwaysOnTop: process.platform === "win32",
    frame: process.platform !== "win32",
    shadow: process.platform !== "win32",
    resizable: process.platform !== "win32",
  });
  disableCompanionWindowTransitions(window);
  registerCompanionWindow(descriptor.label, window, {
    screenSized: descriptor.screenSized,
  });
  if (descriptor.clickThrough) {
    permanentClickThroughWindows.add(window.id);
    window.once("closed", () => permanentClickThroughWindows.delete(window.id));
    enforcePermanentClickThrough(window);
  }
  // Newly-created BTUI windows start hidden so they do not flash before their
  // route is ready. Existing windows are shown above, but the first instance
  // also needs an explicit show once Electron has finished creating it.
  window.once("ready-to-show", () => showCompanionWindowInactive(window));
  window.webContents.once("did-finish-load", () =>
    sendWindowData(window, descriptor, requestedName, extra),
  );
}

export function dispatchProgressChannel(
  channelId: string,
  payload: unknown,
): void {
  if (!/^[a-fA-F0-9-]{16,64}$/.test(channelId))
    throw new Error("Invalid progress channel id");
  sendRuntimeEvent(`runtime-channel:${channelId}`, payload);
}

export function getLauncherAccountName(): string {
  return launcherAccountName;
}

export function registerCompatibilityCommands(): void {
  registerCommand("list_btui_displays", () => listBtuiDisplays());
  registerCommand("window_close", (_args, context) =>
    senderWindow(context.senderId).close(),
  );
  registerCommand("open_webview_window", openWebview);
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
        if (getWindowLabel(window) !== "launcher") window.hide();
      return;
    }
    const descriptor = descriptorFor(name);
    const window = getWindow(descriptor.label);
    if (window?.isVisible()) window.hide();
    else if (window) showCompanionWindowInactive(window);
    else return openWebview({ dto: { WindowName: name } });
  });
  registerCommand("hide_btui_window", (args) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label);
    if (!window) throw new Error(`BTUI window '${label}' does not exist`);
    window.hide();
    sendRuntimeEvent("btui-window-hidden", undefined, label);
  });
  registerCommand("show_open_window", (args) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label);
    if (!window) throw new Error(`BTUI window '${label}' does not exist`);
    if (window.isMinimized()) window.restore();
    showCompanionWindowInactive(window);
  });
  registerCommand("set_window_geometry", (args, context) =>
    setWindowBoundsProgrammatically(
      senderWindow(context.senderId),
      {
        x: Math.round(finiteArg(args, "x")),
        y: Math.round(finiteArg(args, "y")),
        width: Math.max(1, Math.round(finiteArg(args, "width"))),
        height: Math.max(1, Math.round(finiteArg(args, "height"))),
      },
      false,
    ),
  );
  registerCommand("set_current_window_position", (args, context) =>
    senderWindow(context.senderId).setPosition(
      Math.round(finiteArg(args, "x")),
      Math.round(finiteArg(args, "y")),
      false,
    ),
  );
  // In game the bridge centres a surface on the D3D9 viewport it measures. A
  // companion BTUI window is a real window on a real desktop, so here the
  // display it is sitting on is the thing to centre it against.
  registerCommand("center_btui_window_x", (args, context) => {
    const label = stringArg(args, "label").toLowerCase();
    const window = getWindow(label) ?? senderWindow(context.senderId);
    const bounds = window.getBounds();
    const area = screen.getDisplayMatching(bounds).workArea;
    window.setPosition(
      Math.round(area.x + (area.width - bounds.width) / 2),
      bounds.y,
      false,
    );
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
  registerCommand("set_launcher_account_name", (args) => {
    launcherAccountName = stringArg(args, "accountName");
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
  registerCommand(
    "is_daoc_foreground",
    () =>
      getGameActivity() === "running" &&
      !getAllWindows().some((window) => window.isFocused()),
  );
  registerCommand("apply_btui_noactivate", (_args, context) => {
    const window = senderWindow(context.senderId);
    window.setFocusable(false);
    if (nativeWindowControl)
      nativeWindowControl.applyNoActivate(nativeWindowHandle(window));
    showCompanionWindowInactive(window);
  });
  registerCommand("set_btui_input_focus", async (args, context) => {
    const window = senderWindow(context.senderId);
    if (typeof args.focused !== "boolean")
      throw new TypeError("focused must be a boolean");
    window.setFocusable(args.focused);
    if (args.focused) {
      if (nativeWindowControl)
        nativeWindowControl.enableInput(nativeWindowHandle(window));
      else window.focus();
      return;
    }
    if (nativeWindowControl) {
      nativeWindowControl.applyNoActivate(nativeWindowHandle(window));
      const game = findDaocProcess(await createSystemProcessAdapter().list());
      if (game) nativeWindowControl.focusProcess(game.pid);
    }
    showCompanionWindowInactive(window);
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
  registerCommand("set_mouse_enabled", (args, context) => {
    if (typeof args.enabled !== "boolean")
      throw new TypeError("enabled must be a boolean");
    const window = senderWindow(context.senderId);
    if (permanentClickThroughWindows.has(window.id)) {
      enforcePermanentClickThrough(window);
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
  registerCommand("get_windows_text_scale_factor", (_args, context) => {
    if (process.platform !== "win32") return 1;
    const result = spawnSync(
      "reg.exe",
      [
        "query",
        "HKCU\\Control Panel\\Desktop\\WindowMetrics",
        "/v",
        "AppliedDPI",
      ],
      { encoding: "utf8", windowsHide: true },
    );
    const match = /AppliedDPI\s+REG_DWORD\s+0x([0-9a-f]+)/i.exec(result.stdout);
    return match
      ? Number.parseInt(match[1], 16) / 96
      : screen.getDisplayMatching(senderWindow(context.senderId).getBounds())
          .scaleFactor;
  });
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
