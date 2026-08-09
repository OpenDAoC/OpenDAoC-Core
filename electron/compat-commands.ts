import {
  app,
  BrowserWindow,
  globalShortcut,
  Notification,
  screen,
} from "electron";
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
} from "./window-manager.js";
import {
  createSystemProcessAdapter,
  findDaocProcess,
} from "../node-src/services/processes.ts";
import {
  createKoffiWin32Api,
  WindowsWindowControl,
} from "../node-src/native/index.ts";

type Args = Record<string, unknown>;

interface WindowDescriptor {
  route: string;
  label: string;
  width: number;
  height: number;
  title?: string;
}

const descriptors: Record<string, WindowDescriptor> = {
  Items: {
    route: "/btui/itemdatabase",
    label: "items",
    width: 1568,
    height: 650,
  },
  MarketExplorer: {
    route: "/btui/auctionhouse",
    label: "marketexplorer",
    width: 948,
    height: 630,
  },
  Inventory: {
    route: "/btui/inventory",
    label: "inventory",
    width: 462,
    height: 790,
  },
  Pattern: {
    route: "/btui/patterns",
    label: "patterns",
    width: 461,
    height: 680,
  },
  Patterns: {
    route: "/btui/patterns",
    label: "patterns",
    width: 461,
    height: 680,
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
    width: 486,
    height: 560,
  },
  LootRoll: {
    route: "/btui/lootroll",
    label: "lootroll",
    width: 432,
    height: 144,
  },
  Craft: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  Enhance: { route: "/btui/craft", label: "craft", width: 840, height: 572 },
  Template: { route: "/btui/craft", label: "craft", width: 1000, height: 640 },
  LFG: { route: "/btui/lfg", label: "lfg", width: 850, height: 580 },
  Group: { route: "/btui/group", label: "group", width: 870, height: 580 },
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
    width: 850,
    height: 580,
  },
  "Command Centre": {
    route: "/btui/commandcenter",
    label: "commandcenter",
    width: 850,
    height: 580,
  },
  Commands: {
    route: "/btui/commandcenter",
    label: "commandcenter",
    width: 850,
    height: 580,
  },
  KeyBindings: {
    route: "/btui/keybindings",
    label: "keybindings",
    width: 900,
    height: 650,
  },
  Keybindings: {
    route: "/btui/keybindings",
    label: "keybindings",
    width: 900,
    height: 650,
  },
  Keys: {
    route: "/btui/keybindings",
    label: "keybindings",
    width: 900,
    height: 650,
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
    width: 520,
    height: 390,
  },
  CharacterCustomiser: {
    route: "/btui/charactercustomiser",
    label: "charactercustomiser",
    width: 520,
    height: 390,
  },
  CharacterPage: {
    route: "/btui/character",
    label: "characterpage",
    width: 760,
    height: 500,
  },
  Bug: { route: "/btui/bugs", label: "bug", width: 650, height: 785 },
  Feedback: {
    route: "/btui/feedback",
    label: "feedback",
    width: 461,
    height: 790,
  },
  Journal: { route: "/btui/map", label: "map", width: 1000, height: 657 },
  Map: { route: "/btui/map", label: "map", width: 1000, height: 657 },
  QuestLog: {
    route: "/btui/questlog",
    label: "questlog",
    width: 275,
    height: 310,
  },
  Form: { route: "/btui/form", label: "form", width: 520, height: 430 },
  BTForm: { route: "/btui/form", label: "form", width: 520, height: 430 },
  RealmWarMap: { route: "/btui/map", label: "map", width: 1000, height: 657 },
  Basic: { route: "/btui/basic", label: "basic", width: 470, height: 785 },
  Sequences: {
    route: "/btui/sequences",
    label: "sequences",
    width: 470,
    height: 785,
  },
  Menu: { route: "/btui/menu", label: "menu", width: 600, height: 118 },
  BTMenu: {
    route: "/btui/menu?variant=bt",
    label: "btmenu",
    width: 390,
    height: 77,
  },
  MiniMenuToggle: {
    route: "/btui/menu?variant=bt",
    label: "btmenu",
    width: 600,
    height: 118,
  },
  MiniMenu: {
    route: "/btui/minimenu",
    label: "minimenu",
    width: 320,
    height: 320,
  },
  RealmHonor: {
    route: "/btui/realmhonormenu",
    label: "realmhonor",
    width: 1000,
    height: 657,
  },
  Loyalty: {
    route: "/btui/loyalty",
    label: "loyalty",
    width: 720,
    height: 520,
  },
  RealmLoyalty: {
    route: "/btui/loyalty",
    label: "loyalty",
    width: 720,
    height: 520,
  },
  Tips: { route: "/btui/tips", label: "tips", width: 780, height: 300 },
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
]);
const mouseEnabled = new Map<number, boolean>();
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

function showInactive(window: BrowserWindow): void {
  if (process.platform === "win32") window.showInactive();
  else window.show();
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
      existing.setSize(
        Math.round(descriptor.width * scaleValue),
        Math.round(descriptor.height * scaleValue),
        false,
      );
      sendRuntimeEvent("update-scale", { scale: scaleValue }, descriptor.label);
    }
    sendWindowData(existing, descriptor, requestedName, extra);
    showInactive(existing);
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

  const display = screen.getPrimaryDisplay().workArea;
  const width = Math.round(descriptor.width * scaleValue);
  const height = Math.round(descriptor.height * scaleValue);
  const window = createLauncherWindow({
    ...descriptor,
    route: `${descriptor.route}${descriptor.route.includes("?") ? "&" : "?"}windowScale=${scaleValue}`,
    width,
    height,
    x: Math.round(display.x + Math.max(0, (display.width - width) / 2)),
    y: Math.round(display.y + Math.max(0, (display.height - height) / 2)),
    show: false,
    transparent: process.platform === "win32",
    skipTaskbar: process.platform === "win32",
    alwaysOnTop: process.platform === "win32",
    frame: process.platform !== "win32",
    shadow: process.platform !== "win32",
    resizable: process.platform !== "win32",
  });
  window.webContents.once("did-finish-load", () =>
    sendWindowData(window, descriptor, requestedName, extra),
  );
}

function normalizeAccelerator(binding: string): string {
  const aliases: Record<string, string> = {
    Ctrl: "CommandOrControl",
    Control: "CommandOrControl",
    Meta: "Super",
    Esc: "Escape",
    Spacebar: "Space",
  };
  const parts = binding
    .split("+")
    .map((part) => part.trim())
    .filter(Boolean)
    .map((part) => aliases[part] ?? part);
  if (parts.length === 0 || parts.some((part) => !/^[A-Za-z0-9]+$/.test(part)))
    throw new Error(`Unsupported hotkey binding: ${binding}`);
  return parts.join("+");
}

function setRuntimeHotkeys(args: Args): void {
  const bindings = args.bindings;
  if (!bindings || typeof bindings !== "object" || Array.isArray(bindings))
    throw new TypeError("bindings must be an object");
  globalShortcut.unregisterAll();
  const registered: string[] = [];
  try {
    for (const [binding, action] of Object.entries(bindings)) {
      if (typeof action !== "string" || !/^[a-zA-Z0-9:_-]{1,80}$/.test(action))
        throw new Error(`Invalid hotkey action for ${binding}`);
      const accelerator = normalizeAccelerator(binding);
      if (
        !globalShortcut.register(accelerator, () => {
          if (
            getGameActivity() !== "running" ||
            getAllWindows().some((window) => window.isFocused())
          )
            return;
          sendRuntimeEvent("bt-runtime-hotkey", action);
        })
      )
        throw new Error(`The global shortcut '${binding}' is unavailable`);
      registered.push(accelerator);
    }
  } catch (error) {
    for (const accelerator of registered)
      globalShortcut.unregister(accelerator);
    throw error;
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

export function getLauncherAccountName(): string {
  return launcherAccountName;
}

export function registerCompatibilityCommands(): void {
  registerCommand("window_close", (_args, context) =>
    senderWindow(context.senderId).close(),
  );
  registerCommand("open_webview_window", openWebview);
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
    else if (window) showInactive(window);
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
    showInactive(window);
  });
  registerCommand("set_window_geometry", (args, context) =>
    senderWindow(context.senderId).setBounds(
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
  registerCommand("set_runtime_hotkeys", setRuntimeHotkeys);
  registerCommand("start_shift_drag", (_args, context) => {
    if (!nativeWindowControl) return false;
    return nativeWindowControl.startShiftDrag(
      nativeWindowHandle(senderWindow(context.senderId)),
    );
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
    showInactive(window);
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
    showInactive(window);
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
    mouseEnabled.set(context.senderId, args.enabled);
    senderWindow(context.senderId).setIgnoreMouseEvents(!args.enabled, {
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
  registerCommand("get_windows_text_scale_factor", () => {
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
      : screen.getPrimaryDisplay().scaleFactor;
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
